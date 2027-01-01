using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server._ReclamationProject.Medical;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Server.Medical.Components;
using Content.Server.Popups;
using Content.Server.Stack;
using Content.Shared._Misfits.C27;
using Content.Shared._Misfits.Special;
using Content.Shared.Audio;
using Content.Shared.Chemistry;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Medical;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Stacks;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;

namespace Content.Server.Medical;

public sealed class HealingSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IAdminLogManager _adminLogger = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly BloodstreamSystem _bloodstreamSystem = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private readonly MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private readonly PopupSystem _popupSystem = default!;
    [Dependency] private readonly SolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly TraumaSystem _trauma = default!;
    [Dependency] private readonly WoundInfectionSystem _infection = default!; // #Reclamation Project

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HealingComponent, UseInHandEvent>(OnHealingUse);
        SubscribeLocalEvent<HealingComponent, AfterInteractEvent>(OnHealingAfterInteract);
        SubscribeLocalEvent<DamageableComponent, HealingDoAfterEvent>(OnDoAfter);
    }

    private void OnDoAfter(Entity<DamageableComponent> entity, ref HealingDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Used is not { } item ||
            EntityManager.IsQueuedForDeletion(item) || !TryComp<HealingComponent>(item, out var healing))
            return;

        var treatment = new MedicalTreatmentAttemptEvent();
        RaiseLocalEvent(entity.Owner, ref treatment);
        if (treatment.Cancelled)
            return;

        var dontRepeat = false;

        if (healing.DamageContainers is not null &&
            entity.Comp.DamageContainerID is not null &&
            !healing.DamageContainers.Contains(entity.Comp.DamageContainerID))
        {
            return;
        }

        TryComp<StackComponent>(item, out var stackComp);
        if (stackComp is { Count: < 1 } || !CanTreat(entity, healing))
            return;

        var intelMultiplier = _special.GetIntelligenceTopicalHealingMultiplier(args.User);
        var treatedBlood = false;

        // Heal some bloodloss damage.
        if (healing.BloodlossModifier != 0)
        {
            if (!TryComp<BloodstreamComponent>(entity, out var bloodstream))
                return;
            var previousBleed = bloodstream.BleedAmount;
            _bloodstreamSystem.TryModifyBleedAmount(entity.Owner, healing.BloodlossModifier * intelMultiplier, bloodstream);
            treatedBlood = bloodstream.BleedAmount < previousBleed;
            if (treatedBlood && bloodstream.BleedAmount == 0)
            {
                dontRepeat = true;
                _popupSystem.PopupEntity(Loc.GetString("medical-item-stop-bleeding"), entity, args.User);
            }
        }

        // Restores missing blood
        if (healing.ModifyBloodLevel != 0 && TryComp<BloodstreamComponent>(entity, out var blood) &&
            _solutionContainerSystem.ResolveSolution(entity.Owner, blood.BloodSolutionName, ref blood.BloodSolution, out var solution))
        {
            var previousVolume = solution.Volume;
            _bloodstreamSystem.TryModifyBloodLevel(entity.Owner, healing.ModifyBloodLevel * intelMultiplier, blood);
            treatedBlood |= solution.Volume > previousVolume;
        }

        // #Reclamation Project - blood packs also slow internal bleeding, so a medic can keep someone alive until surgery.
        if (healing.ModifyBloodLevel > 0 && _trauma.HasInternalBleeding(entity.Owner))
        {
            treatedBlood = true;
            if (_trauma.ReduceInternalBleeding(entity.Owner,
                    TraumaSystem.BloodPackInternalBleedReduction * intelMultiplier))
                _popupSystem.PopupEntity(Loc.GetString("trauma-blood-pack-stopped-internal"), entity, args.User);
        }

        var healed = healing.Damage.Empty ? null :
            _damageable.TryChangeDamage(entity.Owner, healing.Damage * intelMultiplier, true, origin: args.User, canSever: false);
        var limbHealing = healing.LimbHealingFraction > 0
            ? _trauma.HealInjuredLimbs(entity.Owner, healing.LimbHealingFraction)
            : FixedPoint2.Zero;

        if (!treatedBlood && limbHealing == 0 && healed?.DamageDict.Values.Any(change => change < 0) != true)
            return;

        var total = (healed?.GetTotal() ?? FixedPoint2.Zero) - limbHealing;
        _infection.OnHealed(item, entity.Owner); // #Reclamation Project - dirty gauze can infect a wound

        if (stackComp != null)
        {
            _stacks.Use(item, 1, stackComp);

            if (stackComp.Count == 0)
                dontRepeat = true;
        }
        else
        {
            QueueDel(item);
        }

        if (entity.Owner != args.User)
        {
            _adminLogger.Add(LogType.Healed,
                $"{EntityManager.ToPrettyString(args.User):user} healed {EntityManager.ToPrettyString(entity.Owner):target} for {total:damage} damage");
        }
        else
        {
            _adminLogger.Add(LogType.Healed,
                $"{EntityManager.ToPrettyString(args.User):user} healed themselves for {total:damage} damage");
        }

        _audio.PlayPvs(healing.HealingEndSound, entity.Owner, AudioHelpers.WithVariation(0.125f, _random).WithVolume(-5f));

        // Logic to determine whether or not to repeat the healing action
        args.Repeat = stackComp != null && !dontRepeat && HasTreatableDamage(entity.Comp, healing);
        if (!args.Repeat && !dontRepeat)
            _popupSystem.PopupEntity(Loc.GetString("medical-item-finished-using", ("item", args.Used)), entity.Owner, args.User);
        args.Handled = true;
    }

    private static bool HasTreatableDamage(DamageableComponent component, HealingComponent healing)
    {
        foreach (var (type, amount) in healing.Damage.DamageDict)
        {
            if (amount < 0 && component.Damage.DamageDict.TryGetValue(type, out var damage) && damage > 0)
                return true;
        }

        return false;
    }

    private bool CanTreat(Entity<DamageableComponent> target, HealingComponent healing)
    {
        if (HasTreatableDamage(target.Comp, healing))
            return true;

        if (healing.LimbHealingFraction > 0 && _trauma.HasInjuredLimbs(target.Owner, healing.LimbHealingFraction))
            return true;

        if (healing.ModifyBloodLevel > 0 && _trauma.HasInternalBleeding(target.Owner))
            return true;

        if (!TryComp<BloodstreamComponent>(target, out var blood))
            return false;

        return healing.BloodlossModifier < 0 && blood.BleedAmount > 0 ||
               healing.ModifyBloodLevel > 0 &&
               _solutionContainerSystem.ResolveSolution(target.Owner, blood.BloodSolutionName, ref blood.BloodSolution, out var solution) &&
               solution.AvailableVolume > 0;
    }

    private void OnHealingUse(Entity<HealingComponent> entity, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        if (TryHeal(entity, args.User, args.User, entity.Comp))
            args.Handled = true;
    }

    private void OnHealingAfterInteract(Entity<HealingComponent> entity, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target == null)
            return;

        if (TryHeal(entity, args.User, args.Target.Value, entity.Comp))
            args.Handled = true;
    }

    private bool TryHeal(EntityUid uid, EntityUid user, EntityUid target, HealingComponent component)
    {
        var treatment = new MedicalTreatmentAttemptEvent();
        RaiseLocalEvent(target, ref treatment);
        if (treatment.Cancelled)
            return false;

        if (!TryComp<DamageableComponent>(target, out var targetDamage))
            return false;

        if (component.DamageContainers is not null &&
            targetDamage.DamageContainerID is not null &&
            !component.DamageContainers.Contains(targetDamage.DamageContainerID))
        {
            return false;
        }

        if (user != target && !_interactionSystem.InRangeUnobstructed(user, target, popup: true))
            return false;

        if (TryComp<StackComponent>(uid, out var stack) && stack.Count < 1)
            return false;

        if (!CanTreat((target, targetDamage), component))
        {
            _popupSystem.PopupEntity(Loc.GetString("medical-item-cant-use", ("item", uid)), uid, user);
            return false;
        }

        _audio.PlayPvs(component.HealingBeginSound, uid,
                AudioHelpers.WithVariation(0.125f, _random).WithVolume(1f));

        var duration = TimeSpan.FromSeconds(component.Delay);
        if (!component.FixedDelay)
        {
            var delay = user == target ? component.Delay * GetScaledHealingPenalty(user, component) : component.Delay;
            if (TryComp<MisfitsC27Component>(target, out var c27))
                delay *= c27.SiliconRepairDelayMultiplier;
            duration = _special.GetIntelligenceMedicalActionDelay(user, TimeSpan.FromSeconds(delay));
        }

        var doAfterEventArgs =
            new DoAfterArgs(EntityManager, user, duration, new HealingDoAfterEvent(), target, target: target, used: uid)
            {
                MultiplyDelay = !component.FixedDelay,
                //Raise the event on the target if it's not self, otherwise raise it on self.
                BreakOnMove = true,
                // Didn't break on damage as they may be trying to prevent it and
                // not being able to heal your own ticking damage would be frustrating.
                NeedHand = true,
                BreakOnWeightlessMove = false,
            };

        _doAfter.TryStartDoAfter(doAfterEventArgs);
        return true;
    }

    /// <summary>
    /// Scales the self-heal penalty based on the amount of damage taken
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="component"></param>
    /// <returns></returns>
    public float GetScaledHealingPenalty(EntityUid uid, HealingComponent component)
    {
        var output = component.Delay;
        if (!TryComp<MobThresholdsComponent>(uid, out var mobThreshold) ||
            !TryComp<DamageableComponent>(uid, out var damageable))
            return output;
        if (!_mobThresholdSystem.TryGetThresholdForState(uid, MobState.Critical, out var amount, mobThreshold))
            return 1;

        var percentDamage = (float) (damageable.TotalDamage / amount);
        //basically make it scale from 1 to the multiplier.
        var modifier = percentDamage * (component.SelfHealPenaltyMultiplier - 1) + 1;
        return Math.Max(modifier, 1);
    }
}
