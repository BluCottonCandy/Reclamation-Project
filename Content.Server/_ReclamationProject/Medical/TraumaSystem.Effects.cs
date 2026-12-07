using System.Globalization;
using System.Linq;
using Robust.Shared.Random;
using Robust.Shared.Collections;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;

namespace Content.Server._ReclamationProject.Medical;

public sealed partial class TraumaSystem
{
    // Unusual outcomes remain possible for every damage type. Tiny ticks cannot roll trauma;
    // a 30-point hit has a 2.2% fallback chance, capped at 5% for off-type injuries.
    private static float CrossInjuryChance(float total) => Math.Clamp((total - 8f) * .001f, 0, .05f);

    public static float FractureChance(float blunt, float piercing, float slash, float other = 0)
        => Math.Max(CrossInjuryChance(blunt + piercing + slash + other),
            Math.Clamp((blunt * 1.4f + piercing * .2f + slash * .15f - 8f) * .018f, 0, .85f));

    // Lower the penetrating-wound threshold so ordinary knife cuts can roll internal bleeding.
    // Inputs remain actual post-armor part damage; trivial ticks cannot roll an injury.
    public static float BleedingChance(float blunt, float piercing, float slash, float other = 0)
        => Math.Max(CrossInjuryChance(blunt + piercing + slash + other),
            Math.Clamp((blunt * .15f + piercing + slash * .8f - 2f) * .020f, 0, .8f));

    public static float OrganChance(float blunt, float piercing, float slash, float other = 0)
        => Math.Max(CrossInjuryChance(blunt + piercing + slash + other),
            Math.Clamp((blunt * 1.4f + piercing * .6f + slash * .3f - 10f) * .015f, 0, .8f));

    private void RollInjuries(EntityUid part, DamageSpecifier damage)
    {
        if (!TryComp<BodyPartComponent>(part, out var component) || component.Body is not { } body ||
            !HasComp<TraumaBodyComponent>(body) || _mob.IsDead(body)) return;
        float Amount(string type) => damage.DamageDict.TryGetValue(type, out var value) ? Math.Max(0, value.Float()) : 0;
        var blunt = Amount("Blunt"); var piercing = Amount("Piercing"); var slash = Amount("Slash");
        var total = damage.GetTotal().Float();
        var other = Math.Max(0, total - blunt - piercing - slash);
        if (component.PartType is BodyPartType.Arm or BodyPartType.Hand or BodyPartType.Leg or BodyPartType.Foot &&
            !HasComp<FractureComponent>(part) && _random.Prob(FractureChance(blunt, piercing, slash, other)))
            Fracture(part);
        if (component.PartType == BodyPartType.Torso && _random.Prob(BleedingChance(blunt, piercing, slash, other)))
            AddInternalBleeding(body, Math.Clamp(total * .04f, .25f, 1.5f));
        var organs = _body.GetPartOrgans(part).Where(o => HasComp<TraumaOrganComponent>(o.Id)).ToArray();
        if (organs.Length > 0 && _random.Prob(OrganChance(blunt, piercing, slash, other)))
        {
            var organ = organs[_random.Next(organs.Length)].Id;
            SetOrganDamage(organ, Comp<TraumaOrganComponent>(organ).Damage + Math.Clamp(total * .75f, 5, 45));
            _popup.PopupEntity(Loc.GetString("trauma-deep-injury"), body, body);
        }
    }

    public void Refresh(EntityUid uid, TraumaBodyComponent medical)
    {
        // Newly transplanted organs and limbs join the same injury model.
        foreach (var (part, component) in _body.GetBodyChildren(uid)) InitializeLimbHealth(part, component);
        // Local summaries keep reentrant Refresh calls independent. Count each organ once
        // instead of allocating and filtering a separate array for each of the six kinds.
        const int summarySize = (int) TraumaKind.Stomach + 1;
        Span<int> counts = stackalloc int[summarySize];
        Span<double> totals = stackalloc double[summarySize];
        counts.Clear();
        totals.Clear();
        var filters = new ValueList<Entity<TraumaOrganComponent>>();
        foreach (var (organ, component) in _body.GetBodyOrgans(uid))
        {
            if (!TryComp<TraumaOrganComponent>(organ, out var injury))
            {
                if (KindForSlot(component.SlotId) is not { } kind)
                    continue;

                injury = EnsureComp<TraumaOrganComponent>(organ);
                injury.Kind = kind;
                Dirty(organ, injury);
            }

            var index = (int) injury.Kind;
            if ((uint) index >= summarySize)
                continue;

            counts[index]++;
            // A worn heart remains weaker after repair: lost permanent capacity
            // must still lower the body's critical threshold.
            totals[index] += injury.Kind == TraumaKind.Heart
                ? 100f - injury.CurrentHealth : injury.DamagePercent;
            if (injury.Kind is TraumaKind.Liver or TraumaKind.Kidneys)
                filters.Add((organ, injury));
        }
        var lungs = OrganDamageAverage(TraumaKind.Lungs, medical, counts, totals);
        var heart = OrganDamageAverage(TraumaKind.Heart, medical, counts, totals);
        var liver = OrganDamageAverage(TraumaKind.Liver, medical, counts, totals);
        var kidneys = OrganDamageAverage(TraumaKind.Kidneys, medical, counts, totals);
        var eyes = OrganDamageAverage(TraumaKind.Eyes, medical, counts, totals);
        var stomach = OrganDamageAverage(TraumaKind.Stomach, medical, counts, totals);
        var changed = medical.LungDamage != lungs || medical.HeartDamage != heart || medical.LiverDamage != liver ||
            medical.KidneyDamage != kidneys || medical.EyeDamage != eyes || medical.StomachDamage != stomach;
        var eyeChanged = medical.EyeDamage != eyes;
        medical.LungDamage = lungs; medical.HeartDamage = heart; medical.LiverDamage = liver;
        medical.KidneyDamage = kidneys; medical.EyeDamage = eyes; medical.StomachDamage = stomach;
        if (TryComp<StaminaComponent>(uid, out var stamina))
        {
            // A nonzero numerical floor keeps other stamina systems safe at total lung failure.
            // At that point breathing fails and the remaining stamina capacity is negligible.
            var capacity = Math.Max(.0001f, 1f - lungs / 100f);
            var recovery = 1f - .5f * kidneys / 100f;
            if (capacity != medical.AppliedStamina || recovery != medical.AppliedRecovery)
            {
                stamina.CritThreshold *= capacity / medical.AppliedStamina;
                stamina.Decay *= recovery / medical.AppliedRecovery;
                medical.AppliedStamina = capacity;
                medical.AppliedRecovery = recovery;
                Dirty(uid, stamina);
            }
        }
        var heartFactor = 1f - .5f * heart / 100f;
        if (heartFactor != medical.AppliedHeart &&
            _thresholds.TryGetThresholdForState(uid, MobState.Critical, out var critical))
        {
            _thresholds.SetMobStateThreshold(uid, FixedPoint2.Max(FixedPoint2.New(1),
                critical.Value * (heartFactor / medical.AppliedHeart)), MobState.Critical);
            medical.AppliedHeart = heartFactor;
        }
        foreach (var (organ, injury) in filters)
        {
            var intervalFactor = 1f / Math.Max(.1f, 1f - .9f * injury.DamagePercent / 100f);
            if (intervalFactor == injury.AppliedMetabolism) continue;
            var metabolic = new ApplyMetabolicMultiplierEvent(organ, intervalFactor / injury.AppliedMetabolism, true);
            RaiseLocalEvent(organ, ref metabolic);
            injury.AppliedMetabolism = intervalFactor;
        }
        if (changed) Dirty(uid, medical);
        if (eyeChanged)
        {
            _blur.UpdateBlurMagnitude(uid);
            _blind.UpdateIsBlind(uid);
        }
    }

    private static float OrganDamageAverage(TraumaKind kind, TraumaBodyComponent medical,
        ReadOnlySpan<int> counts, ReadOnlySpan<double> totals)
    {
        var attached = counts[(int) kind];
        var original = medical.OriginalOrgans.GetValueOrDefault(kind, attached);
        var count = Math.Max(original, attached);
        return count == 0 ? 0 : ((float) totals[(int) kind] + Math.Max(0, original - attached) * 100f) / count;
    }

    private static string ScanHealth(float value)
        => value.ToString("0.#", CultureInfo.InvariantCulture);

    public (float Current, float Maximum) GetScannedLimbHealth(EntityUid part, TraumaLimbComponent health)
    {
        // Nanite-rebuilt scars remain visible on both medical readouts.
        var maximum = health.MaximumHealth + health.TemporaryHealth;
        var shownMaximum = Math.Max(0f, maximum - health.HiddenScarLoss);
        return (maximum > 0f ? GetLimbHealth(part, health) * shownMaximum / maximum : 0f, shownMaximum);
    }

    public string GetReport(EntityUid uid)
    {
        if (!TryComp<TraumaBodyComponent>(uid, out var medical)) return string.Empty;
        Refresh(uid, medical);
        var lines = new List<string> { Loc.GetString("trauma-report-heading") };
        var filters = GetFailedFilterCount(uid);
        if (filters > 0)
            lines.Add(Loc.GetString("trauma-filter-failure", ("rate", filters)));
        foreach (var (part, component) in _body.GetBodyChildren(uid))
        {
            if (!IsLimb(component) || !TryComp<TraumaLimbComponent>(part, out var health)) continue;
            var (shownHealth, shownMaximum) = GetScannedLimbHealth(part, health);
            if (health.MaximumHealth - health.HiddenScarLoss >= 100f && shownHealth >= health.MaximumHealth &&
                component.Enabled && !HasComp<FractureComponent>(part)) continue;
            var status = health.MaximumHealth - health.HiddenScarLoss <= 0f ? "trauma-replacement-required" :
                !component.Enabled ? "trauma-limb-disabled" : "trauma-limb-functional";
            var summary = Loc.GetString(status);
            if (health.MaximumHealth > 0f && TryComp<FractureComponent>(part, out var fracture))
                summary = Loc.GetString(fracture.Splinted ? "trauma-scan-splinted" : "trauma-scan-fractured",
                    ("healing", (int) MathF.Round(fracture.HealingProgress)));
            lines.Add(Loc.GetString("trauma-report-limb", ("part", Name(part)),
                ("health", ScanHealth(shownHealth)),
                ("maximum", ScanHealth(shownMaximum)),
                ("status", summary)));
        }
        if (medical.InternalBleeding > 0)
            lines.Add(Loc.GetString("trauma-report-bleeding", ("rate", Math.Max(1, (int) MathF.Round(medical.InternalBleeding)))));
        AppendOrganFindings(uid, medical, lines);
        if (lines.Count == 1) lines.Add(Loc.GetString("trauma-report-healthy"));
        return string.Join("\n", lines);
    }

    public void AppendOrganFindings(EntityUid uid, TraumaBodyComponent medical, List<string> lines)
    {
        var attached = new Dictionary<TraumaKind, int>();
        foreach (var (organ, component) in _body.GetBodyOrgans(uid))
        {
            if (!TryComp<TraumaOrganComponent>(organ, out var health))
                continue;

            attached[health.Kind] = attached.GetValueOrDefault(health.Kind) + 1;
            // #Reclamation Project - nanite-rebuilt scars still show, scaled down like a human's.
            var shownMaximum = Math.Max(0f, health.MaximumHealth - health.HiddenScarLoss);
            var shownHealth = health.MaximumHealth > 0f ? health.CurrentHealth * shownMaximum / health.MaximumHealth : 0f;
            if (shownMaximum >= 100f && health.CurrentHealth >= health.MaximumHealth &&
                component.Enabled) continue;
            var status = shownMaximum <= 0f ? "trauma-replacement-required" :
                !component.Enabled || health.CurrentHealth <= 0f ? "trauma-organ-disabled" : "trauma-limb-functional";
            lines.Add(Loc.GetString("trauma-report-organ", ("organ", Name(organ)),
                ("health", ScanHealth(shownHealth)), ("maximum", ScanHealth(shownMaximum)),
                ("status", Loc.GetString(status))));
        }
        foreach (var (kind, count) in medical.OriginalOrgans)
        {
            var missing = count - attached.GetValueOrDefault(kind);
            if (missing > 0)
                lines.Add(Loc.GetString("trauma-organ-missing", ("organ", Loc.GetString("trauma-organ-" + kind.ToString().ToLowerInvariant())), ("count", missing)));
        }
    }
}
