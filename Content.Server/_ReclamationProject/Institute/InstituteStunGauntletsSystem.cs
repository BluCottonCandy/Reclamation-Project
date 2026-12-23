using Content.Server.PowerCell;
using Content.Shared._Goobstation.Clothing.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Jittering;
using Content.Shared.Popups;
using Content.Shared.Speech.EntitySystems;
using Content.Shared.Stunnable;
using Content.Shared.Tag;
using Content.Shared.Timing;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;

namespace Content.Server._ReclamationProject.Institute;

/// <summary>
/// Ninja-style touch stun powered by the worn Institute MOD control's cell.
/// Sealing the gauntlets arms them; retracting or unsealing them disarms them.
/// </summary>
public sealed class InstituteStunGauntletsSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly PowerCellSystem _powerCell = default!;
    [Dependency] private readonly UseDelaySystem _useDelay = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly SharedStutteringSystem _stutter = default!;

    /// <summary>How long the target is down and shaking (user, 2026-12-23).</summary>
    public static readonly TimeSpan TazeTime = TimeSpan.FromSeconds(5);

    private const string DelayId = "institute_gauntlet_stun";
    private static readonly DamageSpecifier ShockDamage = new()
    {
        DamageDict = new() { { "Shock", 5 } }
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InventoryComponent, BeforeInteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<InventoryComponent, MeleeHitEvent>(OnPunch);
    }

    // Raised on the attacker only for bare-handed hits, so punches in combat mode taze too.
    private void OnPunch(Entity<InventoryComponent> user, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.User != user.Owner)
            return;
        foreach (var target in args.HitEntities)
        {
            if (target != user.Owner && HasComp<StaminaComponent>(target) && Taze(user, target))
                return;
        }
    }

    private void OnInteractHand(Entity<InventoryComponent> user, ref BeforeInteractHandEvent args)
    {
        if (args.Handled || args.Target == user.Owner || _combat.IsInCombatMode(user.Owner) ||
            !TryComp<HandsComponent>(user.Owner, out var hands) || hands.ActiveHandEntity != null ||
            !HasComp<StaminaComponent>(args.Target) || !_interaction.InRangeUnobstructed(user.Owner, args.Target))
            return;

        args.Handled = Taze(user, args.Target);
    }

    /// <summary>False when the user isn't wearing sealed stun gauntlets with their suit.</summary>
    private bool Taze(EntityUid user, EntityUid target)
    {
        if (!_inventory.TryGetSlotEntity(user, "gloves", out var gloves) ||
            !_tags.HasTag(gloves.Value, "InstituteStunGauntlets") ||
            !TryComp<SealableClothingComponent>(gloves.Value, out var seal) || !seal.IsSealed ||
            !_inventory.TryGetSlotEntity(user, "back", out var control) ||
            !_tags.HasTag(control.Value, "InstituteMODControl"))
            return false;

        var delay = EnsureComp<UseDelayComponent>(gloves.Value);
        if (_useDelay.IsDelayed((gloves.Value, delay), id: DelayId))
        {
            return true;
        }

        if (!_powerCell.TryUseCharge(control.Value, 36))
        {
            _popup.PopupEntity(Loc.GetString("institute-gauntlets-no-power"), user, user);
            return true;
        }

        _audio.PlayPvs(new SoundCollectionSpecifier("sparks"), target);
        _damage.TryChangeDamage(target, ShockDamage, false, true, null, origin: user);
        // Another hit starts the 5 seconds again. It doesn't add up.
        _stun.TryParalyze(target, TazeTime, refresh: true);
        _jitter.DoJitter(target, TazeTime, true);
        _stutter.DoStutter(target, TazeTime, true);
        _useDelay.SetLength((gloves.Value, delay), TimeSpan.FromSeconds(2), id: DelayId);
        _useDelay.TryResetDelay((gloves.Value, delay), id: DelayId);
        return true;
    }
}
