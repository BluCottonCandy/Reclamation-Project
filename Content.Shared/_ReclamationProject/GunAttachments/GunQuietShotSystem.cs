// #Reclamation Project - what a gun sounds like through a suppressor.
using System.Linq;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.GunAttachments;

/// <summary>
/// A suppressed shot is its own sound, picked by what the gun fires. Only turning the gun's own bang down left nothing to hear.
/// </summary>
public sealed class GunQuietShotSystem : EntitySystem
{
    [Dependency] private readonly GunAttachmentsSystem _attachments = default!;
    [Dependency] private readonly IPrototypeManager _protos = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;

    /// <summary>How far off a suppressed shot can be heard. An open one carries 15 tiles.</summary>
    public const float Reach = 8f;

    /// <summary>Null for energy weapons, which keep their own sound.</summary>
    public SoundSpecifier? Get(EntityUid gun)
    {
        if (!_attachments.FiresCartridges(gun))
            return null;

        var round = Round(gun);
        var sound = round switch
        {
            _ when round.Contains("Shotgun") => "RPSuppressedShotgunGunshot",
            _ when round.Contains("308") || round.Contains("Cartridge50") || round.Contains("45-70") => "RPSuppressedBigGunshot",
            _ when round.Contains("762") || round.Contains("556") => "RPSuppressedRifleGunshot",
            _ when round.Contains("Pistol") || round.Contains("Magnum") || round.Contains("Glock") => "RPSuppressedPistolGunshot",
            _ => "RPSuppressedRifleGunshot",
        };
        return new SoundCollectionSpecifier(sound, AudioParams.Default.WithMaxDistance(Reach).WithVariation(.04f));
    }

    /// <summary>The name of the round the gun takes, or nothing.</summary>
    private string Round(EntityUid gun)
    {
        // A rebuilt AK goes by the chamber that is in it now.
        if (TryComp<GunPlatformComponent>(gun, out var platform))
        {
            foreach (var fitted in platform.Fitted.Values)
            {
                if (_protos.TryIndex(fitted.Part, out var part) && part.Slot == BallisticPartSlot.Chamber && part.Cartridge is { } cartridge)
                    return cartridge;
            }
        }
        if (_slots.TryGetSlot(gun, "gun_chamber", out var chamber) &&
            chamber.Whitelist?.Tags?.FirstOrDefault() is { Id: { } tag })
            return tag;
        return CompOrNull<BallisticAmmoProviderComponent>(gun)?.Whitelist?.Tags?.FirstOrDefault().Id ?? string.Empty;
    }
}
