using Content.Client.Items;
using Content.Client.Weapons.Ranged.Components;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Serialization.TypeSerializers.Implementations;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>#Reclamation Project - draws the fitted parts on energy weapons.</summary>
public sealed class EnergyWeaponSystem : SharedEnergyWeaponSystem
{
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    /// <summary>This one replaces the gun's picture, because it makes it shorter.</summary>
    private const string CutDown = "CutDownBarrel";
    private const string TipSuffix = "-tip";

    public override void Initialize()
    {
        base.Initialize();
        Subs.ItemStatus<EnergyWeaponComponent>(ent => new EnergyHeatStatus(ent, this, _audio));
        SubscribeLocalEvent<EnergyWeaponComponent, ComponentStartup>((uid, comp, _) => UpdateSprite((uid, comp)));
        SubscribeLocalEvent<EnergyWeaponComponent, AfterAutoHandleStateEvent>((uid, comp, _) => UpdateSprite((uid, comp)));
    }

    private void UpdateSprite(Entity<EnergyWeaponComponent> ent)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        Entity<SpriteComponent?> target = (ent, sprite);
        foreach (var slot in Enum.GetValues<EnergyPartSlot>())
        {
            _sprite.RemoveLayer(target, Key(slot), false);
        }

        _sprite.RemoveLayer(target, Key(EnergyPartSlot.Muzzle) + TipSuffix, false);
        var shown = Shown(ent.Comp);
        var cut = shown.TryGetValue(EnergyPartSlot.Muzzle, out var muzzle) && muzzle.Part == CutDown;
        if (_sprite.LayerMapTryGet(target, GunVisualLayers.Base, out var baseLayer, false))
            _sprite.LayerSetVisible(target, baseLayer, !cut);

        if (shown.Count == 0 ||
            !_resources.TryGetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / ent.Comp.PartsSprite, out var resource))
            return;

        // The shortened gun goes where the normal one is, under the charge lights.
        if (cut)
            Add(CutDown, Key(EnergyPartSlot.Muzzle), baseLayer);

        foreach (var (slot, fitted) in shown)
        {
            if (slot == EnergyPartSlot.Muzzle && cut)
                continue;

            var index = Add(fitted.Part, Key(slot));
            if (index >= 0 && slot is EnergyPartSlot.Lens or EnergyPartSlot.Nozzle or EnergyPartSlot.Chip)
                sprite.LayerSetShader(index, "unshaded");
        }

        if (muzzle == null)
            return;

        var color = Prototypes.Index(muzzle.Part).Color;
        if (shown.TryGetValue(ent.Comp.Plasma ? EnergyPartSlot.Nozzle : EnergyPartSlot.Lens, out var front))
            color = Prototypes.Index(front.Part).Color;
        if (color is not { } glow)
            return;

        var tip = Add(muzzle.Part + TipSuffix, Key(EnergyPartSlot.Muzzle) + TipSuffix);
        if (tip < 0)
            return;
        _sprite.LayerSetColor(target, tip, glow);
        sprite.LayerSetShader(tip, "unshaded");

        int Add(string state, string key, int? at = null)
        {
            if (!resource.RSI.TryGetState(state, out _))
                return -1;
            var index = _sprite.AddRsiLayer(target, state, resource.RSI, at);
            _sprite.LayerMapSet(target, key, index);
            return index;
        }
    }

    /// <summary>Both sides of an arm laser. Where two parts want the same spot you see the one in use.</summary>
    private static Dictionary<EnergyPartSlot, FittedEnergyPart> Shown(EnergyWeaponComponent gun)
    {
        if (gun.OtherParts.Count == 0)
            return gun.Parts;

        var shown = new Dictionary<EnergyPartSlot, FittedEnergyPart>(gun.Parts);
        foreach (var (slot, part) in gun.OtherParts)
        {
            var twin = slot switch
            {
                EnergyPartSlot.Lens => EnergyPartSlot.Nozzle,
                EnergyPartSlot.Nozzle => EnergyPartSlot.Lens,
                EnergyPartSlot.Emitter => EnergyPartSlot.Chamber,
                EnergyPartSlot.Chamber => EnergyPartSlot.Emitter,
                _ => slot,
            };
            if (!gun.Parts.ContainsKey(twin))
                shown[slot] = part;
        }

        return shown;
    }

    private static string Key(EnergyPartSlot slot) => $"energy-part-{slot}";
}
