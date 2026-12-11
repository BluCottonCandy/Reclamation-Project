using System.Linq;
using Content.Server.Bed.Components;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.Body.Part;
using Content.Shared.FixedPoint;

namespace Content.Server._ReclamationProject.Medical;

public sealed partial class TraumaSystem
{
    private readonly HashSet<EntityUid> _authorizedStructuralHealingParts = new();

    private void OnStructuralHealing(EntityUid uid, TraumaLimbComponent comp, ref BeforeDamageChangedEvent args)
    {
        // #Reclamation Project - a packed torso can't heal past the cap (70%) until surgery takes the packing out.
        CapPackedTorsoHealing(uid, ref args);
        if (args.Cancelled)
            return;

        if (_rejuvenating || _authorizedStructuralHealingParts.Contains(uid) ||
            !TryComp<BodyPartComponent>(uid, out var part) ||
            (part.Body is { } body && !HasComp<TraumaBodyComponent>(body)) || !args.Damage.DamageDict.Values.Any(value => value < 0))
            return;

        // Do not mutate reagent prototypes or the body's ordinary health healing specifier.
        var injuryDamage = new DamageSpecifier(args.Damage);
        foreach (var type in injuryDamage.DamageDict.Where(entry => entry.Value < 0).Select(entry => entry.Key).ToArray())
            injuryDamage.DamageDict.Remove(type);
        args.Damage = injuryDamage;
        if (injuryDamage.Empty) args.Cancelled = true;
    }

    // #Reclamation Project - lets other repair (Institute nanites) heal limb damage the same way natural recovery does
    public DamageSpecifier? HealPart(EntityUid part, DamageSpecifier heal)
    {
        _authorizedStructuralHealingParts.Add(part);
        try
        {
            return _damage.TryChangeDamage(part, heal, ignoreResistances: true, interruptsDoAfters: false, canSever: false);
        }
        finally
        {
            _authorizedStructuralHealingParts.Remove(part);
        }
    }

    private IEnumerable<(EntityUid Part, DamageableComponent Damage, FixedPoint2 Budget)> InjuredLimbs(EntityUid patient, float fraction)
    {
        foreach (var (part, limb) in _body.GetBodyChildren(patient))
        {
            if (!IsLimb(limb) || !TryComp<DamageableComponent>(part, out var damage) || damage.TotalDamage <= 0 ||
                !limb.IntegrityThresholds.TryGetValue(TargetIntegrity.CriticallyWounded, out var maximum))
                continue;

            var budget = FixedPoint2.Min(damage.TotalDamage, FixedPoint2.New(maximum * fraction));
            if (budget > 0)
                yield return (part, damage, budget);
        }
    }

    public bool HasInjuredLimbs(EntityUid patient, float fraction) => InjuredLimbs(patient, fraction).Any();

    public FixedPoint2 HealInjuredLimbs(EntityUid patient, float fraction)
    {
        var restored = FixedPoint2.Zero;
        foreach (var (part, damage, budget) in InjuredLimbs(patient, fraction))
        {
            var heal = new DamageSpecifier();
            var remainingBudget = budget;
            var remainingDamage = damage.TotalDamage;
            // Split one budget across the limb's wounds. The last wound gets any rounding remainder.
            foreach (var (type, amount) in damage.Damage.DamageDict)
            {
                if (amount <= 0)
                    continue;
                var share = FixedPoint2.FromCents((int) ((long) remainingBudget.Value * amount.Value / remainingDamage.Value));
                heal.DamageDict[type] = -share;
                remainingBudget -= share;
                remainingDamage -= amount;
            }
            restored -= HealPart(part, heal)?.GetTotal() ?? FixedPoint2.Zero;
        }
        return restored;
    }

    public float RecoveryPerMinute(EntityUid uid)
    {
        var rate = HasComp<TraumaRegenerationComponent>(uid) ? 3f : 1f;
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo is { } bed && HasComp<HealOnBuckleComponent>(bed) && HasComp<SleepingComponent>(uid))
            rate = 5f;
        return rate;
    }

    public void HealNaturally(EntityUid uid, TraumaBodyComponent medical, float seconds)
    {
        if (_mob.IsDead(uid) || seconds <= 0) return;
        var points = RecoveryPerMinute(uid) * seconds / 60f;
        foreach (var (organ, _) in _body.GetBodyOrgans(uid).ToArray())
            if (TryComp<TraumaOrganComponent>(organ, out var injury) && injury.Damage > 0)
                SetOrganDamage(organ, Math.Max(0, injury.Damage - points));
        if (medical.InternalBleeding > 0)
        {
            medical.InternalBleeding = Math.Max(0, medical.InternalBleeding - 4f * points / 100f);
            Dirty(uid, medical);
        }
        foreach (var (part, component) in _body.GetBodyChildren(uid).ToArray())
        {
            if (TryComp<FractureComponent>(part, out var fracture))
            {
                fracture.HealingProgress = Math.Min(100, fracture.HealingProgress + points);
                Dirty(part, fracture);
                if (fracture.HealingProgress >= 100) Repair(uid, part, TraumaKind.Fracture);
            }
            if (!TryComp<DamageableComponent>(part, out var damage) || damage.TotalDamage <= 0) continue;
            // Use the ordinary damage/healing pipeline, distributing one percentage point of
            // the limb's failure threshold across its existing damage rather than each type.
            var budget = component.IntegrityThresholds[TargetIntegrity.CriticallyWounded] * points / 100f;
            var total = damage.TotalDamage.Float();
            var heal = new DamageSpecifier();
            foreach (var (type, amount) in damage.Damage.DamageDict)
                if (amount > 0) heal.DamageDict[type] = -FixedPoint2.New(Math.Min(amount.Float(), budget * amount.Float() / total));
            _authorizedStructuralHealingParts.Add(part);
            try
            {
                _damage.TryChangeDamage(part, heal, ignoreResistances: true, interruptsDoAfters: false, canSever: false);
            }
            finally
            {
                _authorizedStructuralHealingParts.Remove(part);
            }
        }
        Refresh(uid, medical);
    }

    // #Reclamation Project - packed internal bleeding: torso healing stops at the cap.
    private void CapPackedTorsoHealing(EntityUid uid, ref BeforeDamageChangedEvent args)
    {
        if (_rejuvenating || !TryComp<BodyPartComponent>(uid, out var part) || part.PartType != BodyPartType.Torso ||
            part.Body is not { } body ||
            !TryComp<Content.Shared._ReclamationProject.Medical.BioMonitor.PackedWoundComponent>(body, out var packed) ||
            !TryComp<DamageableComponent>(uid, out var damageable))
            return;

        var heal = FixedPoint2.Zero;
        foreach (var value in args.Damage.DamageDict.Values)
            if (value < 0)
                heal -= value;
        if (heal <= 0)
            return;

        var maximum = part.IntegrityThresholds.GetValueOrDefault(TargetIntegrity.CriticallyWounded, 100f);
        if (maximum <= 0f)
            maximum = 100f;
        var floor = FixedPoint2.New(maximum * (1f - packed.HealCap));
        var allowed = FixedPoint2.Max(FixedPoint2.Zero, damageable.TotalDamage - floor);
        if (allowed >= heal)
            return;

        var scale = allowed.Float() / heal.Float();
        var capped = new DamageSpecifier(args.Damage);
        foreach (var type in capped.DamageDict.Keys.ToArray())
        {
            var value = capped.DamageDict[type];
            if (value < 0)
            {
                if (scale <= 0f)
                    capped.DamageDict.Remove(type);
                else
                    capped.DamageDict[type] = value * scale;
            }
        }

        args.Damage = capped;
        if (capped.Empty)
            args.Cancelled = true;
    }
}
