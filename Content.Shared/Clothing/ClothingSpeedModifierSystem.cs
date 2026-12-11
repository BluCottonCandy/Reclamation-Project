using Content.Shared._Misfits.PowerArmor; // #Reclamation Project
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.PowerArmor; // #Reclamation Project
using Content.Shared._Misfits.Special.Components;
using Content.Shared._Misfits.SpecialStats;
using Content.Shared._Misfits.SpecialStats.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.Examine;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.PowerCell;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
using Robust.Shared.Utility;

namespace Content.Shared.Clothing;

public sealed class ClothingSpeedModifierSystem : EntitySystem
{
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly ClothingSpeedModifierSystem _clothingSpeedModifier = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;
    [Dependency] private readonly SharedPowerCellSystem _powerCell = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ClothingSpeedModifierComponent, ComponentGetState>(OnGetState);
        SubscribeLocalEvent<ClothingSpeedModifierComponent, ComponentHandleState>(OnHandleState);
        SubscribeLocalEvent<ClothingSpeedModifierComponent, InventoryRelayedEvent<RefreshMovementSpeedModifiersEvent>>(OnRefreshMoveSpeed);
        SubscribeLocalEvent<ClothingSpeedModifierComponent, GetVerbsEvent<ExamineVerb>>(OnClothingVerbExamine);
        SubscribeLocalEvent<ClothingSpeedModifierComponent, ItemToggledEvent>(OnToggled);
    }

    private void OnGetState(EntityUid uid, ClothingSpeedModifierComponent component, ref ComponentGetState args)
    {
        args.State = new ClothingSpeedModifierComponentState(component.WalkModifier, component.SprintModifier);
    }

    private void OnHandleState(EntityUid uid, ClothingSpeedModifierComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not ClothingSpeedModifierComponentState state)
            return;

        var diff = !MathHelper.CloseTo(component.SprintModifier, state.SprintModifier) ||
                   !MathHelper.CloseTo(component.WalkModifier, state.WalkModifier);

        component.WalkModifier = state.WalkModifier;
        component.SprintModifier = state.SprintModifier;

        // Avoid raising the event for the container if nothing changed.
        // We'll still set the values in case they're slightly different but within tolerance.
        if (diff && _container.TryGetContainingContainer((uid, null, null), out var container))
        {
            _movementSpeed.RefreshMovementSpeedModifiers(container.Owner);
        }
    }

    private void OnRefreshMoveSpeed(EntityUid uid, ClothingSpeedModifierComponent component, InventoryRelayedEvent<RefreshMovementSpeedModifiersEvent> args)
    {
        // The servo system applies the worn frame and power pack as a single piece of equipment.
        if (HasComp<ModularPowerArmorComponent>(uid) || HasComp<FusionCorePoweredComponent>(uid))
            return;

        // #Reclamation Project - non-powered power armour (salvaged suits, furnace armour, Legion suits) goes by
        // Strength only: 55% at 1-7, 60% at 8-9, 65% at 10. Training doesn't matter, and no perk lightens it.
        // Suits with no integrity pool and no chance to bounce rounds (e.g. Forged furnace armour) skip the rule
        // and use their own speed modifier.
        if (TryComp<N14PowerArmorComponent>(uid, out var powerArmor) && !powerArmor.HasServoFrame
            && !HasComp<PowerArmorKeepsOwnSpeedComponent>(uid)
            && IsHeavyUnpoweredArmor(uid))
        {
            var speed = UnpoweredPowerArmorSpeed(uid);
            args.Args.ModifySpeed(speed, speed);
            return;
        }

        if (_toggle.IsActivated(uid))
        {
            var walkModifier = component.WalkModifier;
            var sprintModifier = component.SprintModifier;

            // #Misfits Add - strong wearers can keep configurable partial slowdown on heavy bags.
            ApplyStrengthSlowdown(uid, ref walkModifier, ref sprintModifier);

            args.Args.ModifySpeed(walkModifier, sprintModifier);
        }
    }

    /// <summary>
    /// #Reclamation Project - only unpowered power armour with an integrity pool or a chance to bounce rounds
    /// is held to the Strength speed rule.
    /// </summary>
    private bool IsHeavyUnpoweredArmor(EntityUid suit)
    {
        if (HasComp<PowerArmorIntegrityComponent>(suit))
            return true;

        if (!TryComp<Content.Shared.Weapons.Reflect.ReflectComponent>(suit, out var reflect)
            || reflect.Reflects == Content.Shared.Weapons.Reflect.ReflectType.None)
            return false;

        if (reflect.ReflectProb > 0)
            return true;

        foreach (var chance in reflect.ReflectProbByType.Values)
        {
            if (chance > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// #Reclamation Project - speed in non-powered power armour, by the wearer's Strength.
    /// </summary>
    public float UnpoweredPowerArmorSpeed(EntityUid suit)
    {
        var strength = 0;
        if (_container.TryGetContainingContainer((suit, null, null), out var container)
            && TryComp<SpecialComponent>(container.Owner, out var special))
            strength = _special.GetEffective(container.Owner, SpecialStat.Strength, special);
        return strength >= 10 ? 0.65f : strength >= 8 ? 0.60f : 0.55f;
    }

    /// <summary>
    /// #Misfits Add - Applies Strength-gated slowdown relief for worn clothing.
    /// </summary>
    private void ApplyStrengthSlowdown(EntityUid clothing, ref float walkModifier, ref float sprintModifier)
    {
        if (!_container.TryGetContainingContainer((clothing, null, null), out var container))
        {
            return;
        }

        var wearer = container.Owner;

        // #Reclamation Project - power armour weight is carried by its servos, not the wearer's muscles.
        // Strength never cancels the suit's or the power systems' speed modifiers.
        if (HasComp<N14PowerArmorComponent>(clothing) || HasComp<FusionCorePoweredComponent>(clothing))
            return;

        if (_special.HasRequirement(wearer, SpecialStat.Strength, 10))
        {
            walkModifier = MathF.Max(1f, walkModifier);
            sprintModifier = MathF.Max(1f, sprintModifier);
            return;
        }

        if (!TryComp<StrengthIgnoreClothingSlowdownComponent>(clothing, out var ignore))
            return;

        if (!TryComp<SpecialComponent>(wearer, out var special))
            return;

        if (_special.GetEffective(wearer, SpecialStat.Strength, special) < ignore.MinimumStrength)
            return;

        walkModifier = ignore.ApplyStrengthModifier(walkModifier, sprint: false);
        sprintModifier = ignore.ApplyStrengthModifier(sprintModifier, sprint: true);
    }

    private void OnClothingVerbExamine(EntityUid uid, ClothingSpeedModifierComponent component, GetVerbsEvent<ExamineVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess)
            return;

        var walkModifierPercentage = MathF.Round((1.0f - component.WalkModifier) * 100f, 1);
        var sprintModifierPercentage = MathF.Round((1.0f - component.SprintModifier) * 100f, 1);

        if (walkModifierPercentage == 0.0f && sprintModifierPercentage == 0.0f)
            return;

        var msg = new FormattedMessage();

        if (walkModifierPercentage == sprintModifierPercentage)
        {
            if (walkModifierPercentage < 0.0f)
                msg.AddMarkup(Loc.GetString("clothing-speed-increase-equal-examine", ("walkSpeed", MathF.Abs(walkModifierPercentage)), ("runSpeed", MathF.Abs(sprintModifierPercentage))));
            else
                msg.AddMarkup(Loc.GetString("clothing-speed-decrease-equal-examine", ("walkSpeed", walkModifierPercentage), ("runSpeed", sprintModifierPercentage)));
        }
        else
        {
            if (sprintModifierPercentage < 0.0f)
            {
                msg.AddMarkup(Loc.GetString("clothing-speed-increase-run-examine", ("runSpeed", MathF.Abs(sprintModifierPercentage))));
            }
            else if (sprintModifierPercentage > 0.0f)
            {
                msg.AddMarkup(Loc.GetString("clothing-speed-decrease-run-examine", ("runSpeed", sprintModifierPercentage)));
            }
            if (walkModifierPercentage != 0.0f && sprintModifierPercentage != 0.0f)
            {
                msg.PushNewline();
            }
            if (walkModifierPercentage < 0.0f)
            {
                msg.AddMarkup(Loc.GetString("clothing-speed-increase-walk-examine", ("walkSpeed", MathF.Abs(walkModifierPercentage))));
            }
            else if (walkModifierPercentage > 0.0f)
            {
                msg.AddMarkup(Loc.GetString("clothing-speed-decrease-walk-examine", ("walkSpeed", walkModifierPercentage)));
            }
        }

        _examine.AddDetailedExamineVerb(args, component, msg, Loc.GetString("clothing-speed-examinable-verb-text"), "/Textures/Interface/VerbIcons/outfit.svg.192dpi.png", Loc.GetString("clothing-speed-examinable-verb-message"));
    }

    private void OnToggled(Entity<ClothingSpeedModifierComponent> ent, ref ItemToggledEvent args)
    {
        // make sentient boots slow or fast too
        _movementSpeed.RefreshMovementSpeedModifiers(ent);

        if (_container.TryGetContainingContainer((ent.Owner, null, null), out var container))
        {
            // inventory system will automatically hook into the event raised by this and update accordingly
            _movementSpeed.RefreshMovementSpeedModifiers(container.Owner);
        }
    }
}
