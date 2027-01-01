using System.Linq;
using System.Numerics;
using System.Globalization;
using YamlDotNet.RepresentationModel;
using Content.Client.Clothing;
using Content.Client.Items.Systems;
using Content.Shared.Clothing;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Client._ReclamationProject.GunPlatforms;
using Content.Shared.Hands;
using Content.Shared.Light.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Client.ResourceManagement;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Shared.Utility;
using Robust.Shared.Graphics.RSI;

namespace Content.Client._ReclamationProject.GunAttachments;

/// <summary>
/// Mounts in the gun layer's own pixel coordinates, then follows that layer's current
/// direction, pose and transform. No facing cache or independent held-item rotation.
/// </summary>
public sealed class GunAttachmentVisualSystem : EntitySystem
{
    [Dependency] private readonly ItemSystem _items = default!;
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly ClientGunPlatformSystem _platforms = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    private const string Root = "_ReclamationProject/Objects/Weapons/GunAttachments/";
    private readonly Dictionary<EntityUid, string> _signatures = new();
    private readonly Dictionary<EntityUid, HeldBinding> _held = new();
    private Dictionary<string, float[][][]> _mounts = new();
    private float _reconcileElapsed;

    private sealed record HeldBinding(EntityUid User, string[] BaseKeys, string[] AttachmentKeys,
        Dictionary<string, (Vector2 Offset, Angle Rotation, Vector2 Scale)> OriginalPoses)
    {
        public bool BipodPoseApplied;
    }

    public readonly record struct Mount(Vector2 Muzzle, Vector2 Rear, Vector2? Stock = null, Vector2? Holo = null, Vector2? Under = null)
    {
        public Vector2 Forward => Vector2.Normalize(Muzzle - Rear);
        public Vector2 Down => Forward.X >= 0 ? new(Forward.Y, -Forward.X) : new(-Forward.Y, Forward.X);
        public float Length => Vector2.Distance(Muzzle, Rear);
    }

    public override void Initialize()
    {
        // JSON is a YAML subset. Use the same sandbox-approved reader as action
        // assignments rather than System.Text.Json, which client content cannot call.
        using var reader = _resources.ContentFileReadText(new ResPath("/GunAttachmentMounts.json"));
        var yaml = new YamlStream();
        yaml.Load(reader);
        var root = (YamlMappingNode) yaml.Documents[0].RootNode;
        foreach (var (key, value) in root)
        {
            var path = ((YamlScalarNode) key).Value!;
            _mounts[path] = ((YamlSequenceNode) value).Children.Cast<YamlSequenceNode>()
                .Select(direction => direction.Children.Select(frame =>
                    frame is YamlSequenceNode coordinates
                        ? coordinates.Children.Cast<YamlScalarNode>()
                            .Select(number => float.Parse(number.Value!, CultureInfo.InvariantCulture)).ToArray()
                        : Array.Empty<float>()).ToArray()).ToArray();
        }
        SubscribeLocalEvent<GunAttachmentsComponent, GetInhandVisualsEvent>(OnInhand,
            after: new[] { typeof(ItemSystem) });
        SubscribeLocalEvent<GunAttachmentsComponent, HeldVisualsUpdatedEvent>(OnHeldUpdated);
        SubscribeLocalEvent<GunAttachmentsComponent, GetEquipmentVisualsEvent>(OnWorn,
            after: new[] { typeof(ClientClothingSystem) });
        SubscribeLocalEvent<GunAttachmentsComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(EntityUid uid, GunAttachmentsComponent component, ComponentShutdown args)
    {
        RestoreHeld(uid);
        _signatures.Remove(uid);
    }

    public override void FrameUpdate(float frameTime)
    {
        _reconcileElapsed += frameTime;
        if (_reconcileElapsed >= .1f)
        {
            _reconcileElapsed = 0;
            var query = EntityQueryEnumerator<GunAttachmentsComponent, SpriteComponent>();
            while (query.MoveNext(out var uid, out var gun, out var sprite))
            {
                var signature = $"{gun.MuzzleSlot.Item}/{gun.GripSlot.Item}/{gun.LightSlot.Item}/{gun.StockSlot.Item}/{gun.LaserSlot.Item}/{gun.HoloSlot.Item}/{gun.UnderSlot.Item}/{gun.StockFolded}/{gun.BipodDeployed}/{LightOn(gun)}";
                var platform = CompOrNull<GunPlatformComponent>(uid);
                if (platform != null)
                    signature += $"/{string.Join('+', platform.Fitted.Values.Select(fitted => fitted.Part.Id))}";
                if (!_signatures.TryGetValue(uid, out var old) || old != signature)
                {
                    _signatures[uid] = signature;
                    if (platform != null)
                        _platforms.ShowCovers((uid, platform, sprite), gun.StockSlot.HasItem);
                    _items.VisualsChanged(uid);
                }
                var gunLayer = sprite.AllLayers.OfType<SpriteComponent.Layer>()
                    .FirstOrDefault(layer => layer.Visible && HasMount(layer));
                if (gunLayer != null) UpdateLayers(gun, sprite, gunLayer, Angle.Zero, null);
            }
        }
        // Only the equipped weapons require frame-by-frame tracking. World/inventory
        // items reconcile less often and never rebuild a player's hands just for turning.
        foreach (var (uid, binding) in _held)
            if (TryComp<GunAttachmentsComponent>(uid, out var gun)) UpdateHeld(uid, gun);
    }

    /// <summary>How far back from the muzzle a side-mounted laser sits, as a part of the gun's length.</summary>
    public const float LaserSetBack = .13f;

    private bool HasMount(SpriteComponent.Layer layer) => layer.ActualRsi is { } rsi &&
        _mounts.ContainsKey(ProfileKey(rsi, layer.State.ToString() ?? ""));

    private static string ProfileKey(RSI rsi, string state)
    {
        var path = rsi.Path.ToString().TrimStart('/');
        if (path.StartsWith("Textures/")) path = path["Textures/".Length..];
        return path + "/" + state;
    }

    public bool TryGetMount(SpriteComponent.Layer layer, Angle rotation, out Mount mount, Direction? directionOverride = null)
    {
        mount = default;
        if (layer.ActualRsi is not { } rsi || layer.ActualState is not { } state ||
            !_mounts.TryGetValue(ProfileKey(rsi, layer.State.ToString() ?? ""), out var directions)) return false;
        var direction = SpriteComponent.Layer.GetDirection(state.RsiDirections, rotation.Reduced().FlipPositive());
        if (directionOverride != null) direction = directionOverride.Value.Convert(state.RsiDirections);
        direction = direction.OffsetRsiDir(layer.DirOffset);
        var frames = directions[Math.Min((int) direction, directions.Length - 1)];
        var data = frames[Math.Min(layer.AnimationFrame, frames.Length - 1)];
        if (data == null || data.Length is not (4 or 8 or 10)) return false;
        mount = new Mount(new Vector2(data[0], data[1]) / 32f, new Vector2(data[2], data[3]) / 32f,
            data.Length >= 8 ? new Vector2(data[4], data[5]) / 32f : null,
            data.Length >= 8 ? new Vector2(data[6], data[7]) / 32f : null,
            data.Length == 10 ? new Vector2(data[8], data[9]) / 32f : null);
        return mount.Length > 0.03f;
    }

    private bool LightOn(GunAttachmentsComponent gun) => gun.LightSlot.Item is { } light &&
        TryComp<UnpoweredFlashlightComponent>(light, out var flashlight) && flashlight.LightOn;
    public static string Key(int slot) => $"gun-attachment-visual-{slot}";

    private void OnWorn(EntityUid uid, GunAttachmentsComponent gun, GetEquipmentVisualsEvent args)
    {
        AddCovers(uid, gun, args.Layers, new[] { "-equipped-" }, args.Slot);
        SwapStock(gun, args.Layers, new[] { "-equipped-" }, args.Slot);
    }

    /// <summary>The fitted parts of a rebuilt gun, on top of the gun's own picture.</summary>
    private void AddCovers(EntityUid uid, GunAttachmentsComponent gun, List<(string, PrototypeLayerData)> layers, string[] poses, string place)
    {
        if (!TryComp<GunPlatformComponent>(uid, out var platform))
            return;
        foreach (var (_, data) in layers)
        {
            if (data.State is not { } state || data.RsiPath is not { } path || poses.FirstOrDefault(state.Contains) is not { } pose)
                continue;
            var rsi = _resources.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / path).RSI;
            layers.AddRange(_platforms.Covers(platform, rsi, gun.StockSlot.HasItem, state[state.IndexOf(pose, StringComparison.Ordinal)..])
                .Select(cover => ($"gun-cover-{cover.Slot}-{place}", new PrototypeLayerData { RsiPath = path, State = cover.State })).ToList());
            return;
        }
    }

    /// <summary>
    /// Shows the stock that is really fitted, open or folded. The gun's picture is swapped for the one with no butt
    /// ("akms-cut-...") and the stock's own picture ("stock-wood_a-...") goes on top. Guns without those are left alone.
    /// </summary>
    private void SwapStock(GunAttachmentsComponent gun, List<(string, PrototypeLayerData)> layers, string[] poses, string place)
    {
        if (gun.HeldScale == null || !TryComp<GunAttachmentVisualComponent>(gun.StockSlot.Item, out var profile))
            return;

        var stock = gun.StockFolded && profile.FoldedState != null ? profile.FoldedState : profile.State;
        foreach (var (_, data) in layers)
        {
            if (data.State is not { } state || data.RsiPath is not { } path || poses.FirstOrDefault(state.Contains) is not { } pose)
                continue;

            var at = state.IndexOf(pose, StringComparison.Ordinal);
            var rsi = _resources.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / path).RSI;
            var cut = state[..at] + "-cut" + state[at..];
            var fitted = $"stock-{stock}{state[at..]}";
            var from = path;
            if (!rsi.TryGetState(fitted, out _) && profile.HeldRsi != null)
            {
                from = profile.HeldRsi;
                rsi = _resources.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / from).RSI;
            }
            if (!_resources.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / path).RSI.TryGetState(cut, out _) || !rsi.TryGetState(fitted, out _))
                continue;

            data.State = cut;
            layers.Add(($"gun-stock-{place}", new PrototypeLayerData { RsiPath = from, State = fitted }));
            return;
        }
    }

    private void OnInhand(EntityUid uid, GunAttachmentsComponent gun, GetInhandVisualsEvent args)
    {
        if (!gun.BipodDeployed)
        {
            AddCovers(uid, gun, args.Layers, new[] { "-wielded-inhand-", "-inhand-" }, args.Location.ToString());
            SwapStock(gun, args.Layers, new[] { "-wielded-inhand-", "-inhand-" }, args.Location.ToString());
        }

        if (gun.BipodDeployed && TryComp<SpriteComponent>(uid, out var weaponSprite))
        {
            var body = weaponSprite.AllLayers.OfType<SpriteComponent.Layer>()
                .FirstOrDefault(layer => layer.Visible && HasMount(layer));
            if (body?.ActualRsi is { } rsi)
            {
                // Held sprites can contain deliberate gaps where the hands/body hide
                // the weapon. A supported gun lying beside the player needs its full
                // body instead, including the magazine layers from the world sprite.
                args.Layers.Clear();
                var index = 0;
                foreach (var layer in weaponSprite.AllLayers.OfType<SpriteComponent.Layer>())
                {
                    if (!layer.Visible || layer.ActualRsi != rsi) continue;
                    var data = layer.ToPrototypeData();
                    data.RsiPath = rsi.Path.ToString();
                    data.MapKeys = null;
                    data.Offset = layer.Offset * .75f;
                    data.Scale = layer.Scale * .75f;
                    args.Layers.Add(($"bipod-weapon-body-{args.Location}-{index++}", data));
                }
            }
        }
        for (var i = 0; i < 7; i++)
        {
            if (Visual(gun, i, new Mount(new Vector2(.3f), new Vector2(-.3f))) is not { } data) continue;
            // This is only a made-up spot. The part shows once it has been put on the gun, never on its own.
            data.Visible = false;
            args.Layers.Add(($"{Key(i)}-{args.Location}", data));
        }
    }

    private void OnHeldUpdated(EntityUid uid, GunAttachmentsComponent gun, HeldVisualsUpdatedEvent args)
    {
        _held.Remove(uid);
        if (!TryComp<SpriteComponent>(args.User, out var sprite)) return;
        var bases = args.RevealedLayers.Where(key => !key.StartsWith("gun-attachment-visual-")).ToArray();
        var attachments = args.RevealedLayers.Where(key => key.StartsWith("gun-attachment-visual-")).ToArray();
        if (bases.Length == 0) return;
        var poses = new Dictionary<string, (Vector2 Offset, Angle Rotation, Vector2 Scale)>();
        foreach (var key in bases)
            if (sprite.LayerMapTryGet(key, out var index) && sprite[index] is SpriteComponent.Layer layer)
                poses[key] = (layer.Offset, layer.Rotation, layer.Scale);
        _held[uid] = new HeldBinding(args.User, bases, attachments, poses);
        UpdateHeld(uid, gun);
    }

    private void RestoreHeld(EntityUid uid)
    {
        if (!_held.Remove(uid, out var binding) || !binding.BipodPoseApplied || !TryComp<SpriteComponent>(binding.User, out var sprite)) return;
        foreach (var (key, pose) in binding.OriginalPoses)
        {
            if (!sprite.LayerMapTryGet(key, out var index)) continue;
            sprite.LayerSetOffset(index, pose.Offset);
            sprite.LayerSetRotation(index, pose.Rotation);
            sprite.LayerSetScale(index, pose.Scale);
        }
    }

    private void UpdateHeld(EntityUid uid, GunAttachmentsComponent gun)
    {
        if (!_held.TryGetValue(uid, out var binding) || !TryComp<SpriteComponent>(binding.User, out var sprite)) return;
        SpriteComponent.Layer? main = null;
        foreach (var key in binding.BaseKeys)
        {
            if (!sprite.LayerMapTryGet(key, out var index) || sprite[index] is not SpriteComponent.Layer layer) continue;
            if (binding.BipodPoseApplied && binding.OriginalPoses.TryGetValue(key, out var original))
            {
                sprite.LayerSetOffset(index, original.Offset);
                sprite.LayerSetRotation(index, original.Rotation);
                sprite.LayerSetScale(index, original.Scale);
            }
            if (layer.Visible && HasMount(layer)) main ??= layer;
        }
        if (main == null) return;
        var rotation = _transform.GetWorldRotation(binding.User) + _eye.CurrentEye.Rotation;
        binding.BipodPoseApplied = false;
        // Normal hand layers belong to ItemSystem. Only attachments follow their
        // existing frame and transform; mounting geometry must never flip the gun.
        if (gun.BipodDeployed)
            ApplyBipodPose(binding, sprite, main, rotation);
        UpdateLayers(gun, sprite, main, rotation, binding.AttachmentKeys);
    }

    private void ApplyBipodPose(HeldBinding binding, SpriteComponent sprite, SpriteComponent.Layer main, Angle rotation)
    {
        if (TryGetMount(main, rotation, out var mount,
                sprite.EnableDirectionOverride ? sprite.DirectionOverride : null))
        {
            binding.BipodPoseApplied = true;
            var direction = SpriteComponent.Layer.GetDirection(main.ActualState!.RsiDirections, rotation.Reduced().FlipPositive());
            main.GetLayerDrawMatrix(direction, out var matrix);
            var rear = Vector2.Transform(mount.Rear, matrix);
            var forward = Vector2.TransformNormal(mount.Forward, matrix);
            var mirror = sprite.Rotation.RotateVec(Vector2.UnitY).X < 0;
            if (mirror)
            {
                rear.Y = -rear.Y;
                forward.Y = -forward.Y;
            }
            // The prone body's local +Y is its head direction. Aim the rifle along
            // that axis so the body's sideways rotation puts it horizontally beside
            // the player, with its muzzle ahead of their head.
            var turn = Angle.FromDegrees(90) - new Angle(Math.Atan2(forward.Y, forward.X));
            // Keep the rifle below the body on screen on either prone facing.
            var shoulder = new Vector2(mirror ? -.2f : .2f, 0);
            foreach (var key in binding.BaseKeys)
            {
                if (!sprite.LayerMapTryGet(key, out var index) || sprite[index] is not SpriteComponent.Layer layer) continue;
                var offset = layer.Offset;
                if (mirror) offset.Y = -offset.Y;
                sprite.LayerSetOffset(index, shoulder + turn.RotateVec(offset - rear));
                sprite.LayerSetRotation(index, (mirror ? -layer.Rotation : layer.Rotation) + turn);
                if (mirror) sprite.LayerSetScale(index, layer.Scale * new Vector2(1, -1));
            }
        }
    }

    private void UpdateLayers(GunAttachmentsComponent gun, SpriteComponent sprite, SpriteComponent.Layer main,
        Angle rotation, string[]? heldKeys)
    {
        if (!TryGetMount(main, rotation, out var mount, sprite.EnableDirectionOverride ? sprite.DirectionOverride : null))
        {
            if (heldKeys != null)
                foreach (var key in heldKeys)
                    if (sprite.LayerMapTryGet(key, out var hidden)) sprite.LayerSetVisible(hidden, false);
            return;
        }
        // Match RenderLayer exactly: the draw matrix uses the unmodified direction,
        // while the selected frame also accounts for direction override/offset.
        var direction = SpriteComponent.Layer.GetDirection(main.ActualState!.RsiDirections, rotation.Reduced().FlipPositive());
        main.GetLayerDrawMatrix(direction, out var matrix);
        for (var i = 0; i < 7; i++)
        {
            var key = heldKeys == null ? Key(i) : heldKeys.FirstOrDefault(k => k.StartsWith(Key(i) + "-"));
            if (key == null) continue;
            var index = sprite.LayerMapReserveBlank(key);
            // Lying on its bipod the gun is drawn from the item picture, so its parts are full size again.
            var data = Visual(gun, i, mount, heldKeys != null && !gun.BipodDeployed);
            sprite.LayerSetVisible(index, data != null && main.Visible);
            if (data == null) continue;
            // Transform the full basis once; applying a signed scale again would
            // reverse mirrored attachments twice.
            var axis = Vector2.TransformNormal(data.Rotation!.Value.RotateVec(Vector2.UnitX) * data.Scale!.Value.X, matrix);
            var up = Vector2.TransformNormal(data.Rotation.Value.RotateVec(Vector2.UnitY) * data.Scale.Value.Y, matrix);
            var length = axis.Length();
            data.Rotation = new Angle(Math.Atan2(axis.Y, axis.X));
            data.Offset = Vector2.Transform(data.Offset!.Value, matrix);
            data.Scale = new Vector2(length, (axis.X * up.Y - axis.Y * up.X) / length);
            data.RenderingStrategy = main.RenderingStrategy;
            sprite.LayerSetData(index, data);
        }
    }

    /// <summary>Source pivots are measured on the unchanged mounted attachment art, including its transparent padding.</summary>
    /// <summary>Which slot item, if any, fills visual layer <paramref name="slot"/>.</summary>
    private EntityUid? SlotItem(GunAttachmentsComponent gun, int slot) => slot switch
    {
        0 => gun.MuzzleSlot.Item,
        1 => gun.GripSlot.Item,
        2 => gun.LightSlot.Item,
        3 => gun.StockSlot.Item,
        4 => gun.LaserSlot.Item,
        5 => gun.HoloSlot.Item,
        _ => gun.UnderSlot.Item,
    };

    private PrototypeLayerData? Visual(GunAttachmentsComponent gun, int slot, Mount mount, bool held = false)
    {
        var item = SlotItem(gun, slot);
        if (item == null || held && slot == 3 && gun.HeldScale != null)
            return null;

        var small = held ? gun.HeldScale ?? 1f : 1f;
        var scale = Math.Clamp(mount.Length / .85f, .45f, 1f) * small;
        var flip = mount.Forward.X < 0 ? -1f : 1f;
        var angle = new Angle(Math.Atan2(mount.Forward.Y, mount.Forward.X));

        string path, state;
        Vector2 pivot, target;

        // A part that carries its own profile places itself. Everything else falls back
        // to the original hardcoded placement, so the parts shipped earlier are untouched.
        if (TryComp<GunAttachmentVisualComponent>(item.Value, out var profile))
        {
            path = profile.Rsi;
            var folded = gun.StockFolded && profile.FoldedState != null;
            state = folded ? profile.FoldedState! : profile.State;
            pivot = folded ? profile.FoldedPivot : profile.Pivot;
            scale *= profile.Scale;
            angle -= Angle.FromDegrees(profile.Angle * flip);
            target = profile.Mount switch
            {
                GunAttachmentMount.Muzzle => mount.Muzzle,
                GunAttachmentMount.Under => mount.Under ?? mount.Muzzle - mount.Forward * (mount.Length * .25f) + mount.Down * small / 32f,
                GunAttachmentMount.Over => mount.Holo ?? mount.Rear + mount.Forward * (mount.Length * .45f) - mount.Down * (2f / 32f),
                GunAttachmentMount.Rear => mount.Stock ?? mount.Rear + mount.Forward * Math.Max(2f / 32f, mount.Length * .2f),
                _ => Vector2.Zero,
            };
            if (profile.Mount == GunAttachmentMount.Hidden)
                return null;
            target += (mount.Forward * profile.Nudge.X + mount.Down * profile.Nudge.Y) * small / 32f;
        }
        else
        {
            switch (slot)
            {
                case 0:
                    if (HasComp<GunSuppressorComponent>(item.Value))
                    {
                        path = Root + "suppressor.rsi"; state = "suppressor_a";
                        pivot = new Vector2(5, 16); target = mount.Muzzle;
                    }
                    else
                    {
                        path = "_Nuclear14/Objects/Weapons/Melee/combat_knife.rsi"; state = "icon";
                        pivot = new Vector2(11, 22); scale *= .55f;
                        target = mount.Muzzle - mount.Forward * small / 32f - mount.Down * (2f * small / 32f);
                        angle -= Angle.FromDegrees(45 * flip);
                    }
                    break;
                case 1:
                    var bipod = HasComp<GunBipodComponent>(item.Value);
                    path = Root + (bipod ? "bipod.rsi" : "grip.rsi");
                    state = bipod ? (gun.BipodDeployed ? "bipod_a-on" : "bipod_a") : "verticalgrip_a";
                    pivot = bipod ? new Vector2(gun.BipodDeployed ? 16 : 15, 8) : new Vector2(12, 8);
                    // A gun with a measured underside takes the grip there. Its bipod legs start inside the barrel, not below it.
                    target = bipod || mount.Under == null
                        ? mount.Muzzle - mount.Forward * (bipod ? 2f * small / 32f : mount.Length * .25f) + mount.Down * (mount.Under == null ? 1f : .5f) * small / 32f
                        : mount.Under.Value;
                    break;
                case 2:
                    path = Root + "light.rsi"; state = LightOn(gun) ? "flashlight_a-on" : "flashlight_a";
                    pivot = new Vector2(21, 14); target = mount.Muzzle + mount.Down * (.5f * small / 32f);
                    break;
                case 3:
                    path = Root + "stock.rsi"; state = "smgstock_a";
                    // Seat the compact stock into the rear receiver instead of extending
                    // a full-size stock from the last outline pixel.
                    scale *= .7f;
                    pivot = new Vector2(28, 15); target = mount.Stock ?? mount.Rear + mount.Forward * Math.Max(2f / 32f, mount.Length * .2f);
                    break;
                case 4:
                    path = Root + "laser.rsi"; state = "lasersight_a";
                    // Bolted to the side of the handguard, so it is drawn over the gun and behind the muzzle.
                    pivot = new Vector2(17, 9);
                    target = mount.Muzzle - mount.Forward * (mount.Length * LaserSetBack) + mount.Down * (.5f * small / 32f);
                    break;
                case 5:
                    path = Root + "holo.rsi"; state = "reflex_a";
                    pivot = new Vector2(16, 16);
                    target = mount.Holo ?? mount.Rear + mount.Forward * (mount.Length * .45f) - mount.Down * (2f / 32f);
                    break;
                default:
                    return null;
            }
        }

        var origin = new Vector2(pivot.X - 16, (16 - pivot.Y) * flip) / 32f;
        return new PrototypeLayerData { RsiPath = path, State = state, Offset = target - angle.RotateVec(origin * scale),
            Rotation = angle, Scale = new Vector2(scale, scale * flip), Visible = true };
    }
}
