using Content.Shared._Misfits.Special;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Interaction.Events;

namespace Content.Shared.Item.ItemToggle;
// TODO: rework
/// Credit to BurgerMoth for original code
/// it has been heavily revised to get around issue that the toggle blocked gun racking
/// Suprisingly more complicated than I originally thought, but it did show me how messy interaction code is
/// gave me more ideas on how I should refactor guns in future.
/// Also please dont add more until I can refactor things to work neatly and be way less hardcoded
/// I already overthink alot when needing to make new additions that needs to somehow work with older content
/// and still be scalable and easy to add onto for the future

/// <summary>
/// This handles toggling guns on and off for the purposes of changing their stats during different active states
/// </summary>
public sealed partial class MinigunToggleSystem : EntitySystem
{
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private MovementSpeedModifierSystem _move = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;

    public override void Initialize()
    {

        SubscribeLocalEvent<MinigunToggleComponent, UseInHandEvent>(OnUseTryActivate, before: [typeof(SharedGunSystem)]);
        SubscribeLocalEvent<MinigunToggleComponent, ItemToggleActivateAttemptEvent>(OnAttemptSpinUp);
        SubscribeLocalEvent<MinigunToggleComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<MinigunToggleComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<MinigunToggleComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MinigunToggleComponent, GunRefreshModifiersEvent>(ActiveFireRate);
        SubscribeLocalEvent<MinigunToggleComponent, HeldRelayedEvent<RefreshMovementSpeedModifiersEvent>>(ActiveSpeedModifier);
    }


    private void OnUseTryActBallistic(EntityUid uid, ChamberMagazineAmmoProviderComponent compBallistic, UseInHandEvent args)
    {

        var closedBolt = compBallistic.BoltClosed;
        if (closedBolt != true || _gun.GetChamberEntity(uid) is null)
        {
            _toggle.TryDeactivate(uid);
        }
        else
        {
            _toggle.Toggle(uid, args.User);
            args.Handled = true;
        }
    }

    // I want this to be handled in a generic way inside gunsystem. I dont like hardcoding interactions like this
    public void OnUseTryActivate(EntityUid uid, MinigunToggleComponent comp, UseInHandEvent args)
    {

        if (TryComp<ChamberMagazineAmmoProviderComponent>(uid, out var compBallistic))
        {
            OnUseTryActBallistic(uid, compBallistic, args);
        }
        else
        {
            _toggle.Toggle(uid, args.User);
            args.Handled = true;
        }
    }

    private void OnToggled(Entity<MinigunToggleComponent> ent, ref ItemToggledEvent args)
    {
        _gun.RefreshModifiers(ent.Owner);
        var holder = Transform(ent).ParentUid;
        if (HasComp<HandsComponent>(holder))
            _move.RefreshMovementSpeedModifiers(holder);
    }

    private string? StrengthFailure(Entity<MinigunToggleComponent> ent, EntityUid? user)
    {
        if (ent.Comp.MinimumStrength is not { } minimum ||
            user is { } wielder && _special.HasRequirement(wielder, SpecialStat.Strength, minimum))
            return null;

        return Loc.GetString("minigun-strength-blocked", ("strength", minimum));
    }

    private void OnAttemptSpinUp(Entity<MinigunToggleComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        if (args.Cancelled || StrengthFailure(ent, args.User) is not { } message)
            return;

        args.Cancelled = true;
        args.Popup = message;
    }

    private void OnAttemptShoot(Entity<MinigunToggleComponent> ent, ref AttemptShootEvent args)
    {
        if (args.Cancelled || StrengthFailure(ent, args.User) is not { } message)
            return;

        args.Cancelled = true;
        args.Message = message;
    }

    private void OnExamined(Entity<MinigunToggleComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.MinimumStrength is { } minimum)
            args.PushMarkup(Loc.GetString("minigun-strength-examine", ("strength", minimum)));
    }

    public bool ReplacesHeldSlowdown(EntityUid uid)
    {
        return TryComp<MinigunToggleComponent>(uid, out var gun) && gun.ReplaceHeldSlowdown && _toggle.IsActivated(uid);
    }

    // TODO: should be affected by Special
    /// <summary>
    /// Handles changing the fire rate when the gun is active and inactive
    /// </summary>
    public void ActiveFireRate(Entity<MinigunToggleComponent> ent, ref GunRefreshModifiersEvent args)
    {
        var comp = Comp<ItemToggleComponent>(ent.Owner);
        args.FireRate = comp.Activated ? ent.Comp.ActivatedFireRate : ent.Comp.InactiveWeaponFireRate;

    }

    /// <summary>Applies the spool penalty to holders below 10 effective Strength.</summary>
    public void ActiveSpeedModifier(EntityUid uid, MinigunToggleComponent comp, ref HeldRelayedEvent<RefreshMovementSpeedModifiersEvent> args)
    {
        if (!_toggle.IsActivated(uid) || _special.GetEffective(args.Holder, SpecialStat.Strength) >= 10)
            return;

        if (comp.ReplaceHeldSlowdown)
        {
            args.Args.FinalMultiplier *= comp.ActivatedSpeedModifier;
            return;
        }

        args.Args.ModifySpeed(comp.ActivatedSpeedModifier, comp.ActivatedSpeedModifier, true);
    }
}
