// #Reclamation Project - the player's own half of the rebuilt guns.
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Content.Client.Items.Systems;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared.Clothing.EntitySystems;
using Robust.Client.ResourceManagement;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using System.Linq;

namespace Content.Client._ReclamationProject.GunPlatforms;

/// <summary>
/// Without this only the server knew which picture and which shot a rebuilt gun has. The player's game guesses ahead of the
/// server, so on wielding it asked for a picture that is not there and drew loose parts and no gun until the server answered.
/// </summary>
public sealed class ClientGunPlatformSystem : SharedGunPlatformSystem
{
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly ItemSystem _items = default!;
    [Dependency] private readonly ClothingSystem _clothes = default!;
    [Dependency] private readonly SpriteSystem _sprites = default!;
    [Dependency] private readonly IResourceCache _resources = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunPlatformComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<GunPlatformComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite) && Dress((ent, ent, sprite)))
            _items.VisualsChanged(ent);
    }

    /// <summary>The pictures the gun uses as it is built.</summary>
    public RSI Pack(GunPlatformComponent platform) => _resources.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / $"{PicturePath(platform)}.rsi").RSI;

    /// <summary>Some builds have pictures of their own. This swaps the whole set: on the floor, in the hands and on the back.</summary>
    private bool Dress(Entity<GunPlatformComponent, SpriteComponent> gun)
    {
        var path = PicturePath(gun.Comp1);
        if (gun.Comp1.Dressed == path)
            return false;
        gun.Comp1.Dressed = path;

        var look = GunPlatformMath.Resolve(gun.Comp1);
        var pack = Pack(gun.Comp1);
        var old = gun.Comp2.BaseRSI;
        if (old != pack)
        {
            // The old pictures are not in the new set, so each layer gets one that is. What it really shows is set right after.
            var layers = gun.Comp2.AllLayers.OfType<SpriteComponent.Layer>().ToArray();
            for (var i = 0; i < layers.Length; i++)
            {
                if (layers[i].State.IsValid && (layers[i].RSI == null || layers[i].RSI == old))
                    _sprites.LayerSetRsi((gun, gun.Comp2), i, pack, look.State);
            }
            _sprites.SetBaseRsi((gun, gun.Comp2), pack);
        }
        _items.SetHeldSprite(gun, $"{path}_held.rsi");
        _clothes.SetSprite(gun, $"{path}_equipped.rsi");
        if (TryComp<GunAttachmentsComponent>(gun, out var attachments) && Prototype(gun) is { } prototype &&
            prototype.TryGetComponent<GunAttachmentsComponent>(out var own, EntityManager.ComponentFactory))
            attachments.HeldScale = look.HeldScale ?? own.HeldScale;
        return true;
    }

    /// <summary>
    /// The pictures of the fitted parts, for the gun as it lies there (no pose) or as it is held and worn. The gun's own
    /// shape is tried first, and a gun with another stock on it has no wood drawn where its butt was.
    /// </summary>
    public IEnumerable<(BallisticPartSlot Slot, string State)> Covers(GunPlatformComponent platform, RSI rsi, bool stocked, string pose = "")
    {
        var look = GunPlatformMath.Resolve(platform);
        foreach (var slot in Enum.GetValues<BallisticPartSlot>())
        {
            if (Part(platform, slot) is not { Picture: { } picture } part || look.Needs.Contains(part.ID))
                continue;
            var own = $"cover-{picture}-{look.State}";
            foreach (var name in new[] { own + (stocked ? "-cut" : ""), own, $"cover-{picture}" + (stocked ? "-cut" : ""), $"cover-{picture}" })
            {
                if (!rsi.TryGetState(name + pose, out _))
                    continue;
                yield return (slot, name + pose);
                break;
            }
        }
    }

    /// <summary>Puts those pictures on the gun itself.</summary>
    public void ShowCovers(Entity<GunPlatformComponent, SpriteComponent> gun, bool stocked)
    {
        Dress(gun);
        if (gun.Comp2.BaseRSI is not { } rsi)
            return;
        var covers = Covers(gun.Comp1, rsi, stocked).ToDictionary(c => c.Slot, c => c.State);
        foreach (var slot in Enum.GetValues<BallisticPartSlot>())
        {
            if (!gun.Comp2.LayerMapTryGet($"cover{slot}", out var layer))
                continue;
            if (covers.TryGetValue(slot, out var state))
                gun.Comp2.LayerSetState(layer, state);
            gun.Comp2.LayerSetVisible(layer, state != null);
        }
    }

    protected override void RefreshGun(EntityUid uid, GunComponent gun) => _gun.RefreshModifiers((uid, gun));
}
