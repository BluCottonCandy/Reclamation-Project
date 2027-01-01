// #Reclamation Project - the HEAL YOURSELF list on the bio-monitor: everything wrong with your body, the best thing you
// carry for it, or what you still need. The button uses the same requests as dragging an item, so the same rules apply.
using System.Linq;
using Content.Server.Abilities.Chitinid;
using Content.Server.Body.Components;
using Content.Server.Medical.Components;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.Standing;

namespace Content.Server._ReclamationProject.Medical.BioMonitor;

public sealed partial class BioMonitorSystem
{
    [Dependency] private readonly StandingStateSystem _standing = default!;

    private static readonly string[] CutTypes = { "Blunt", "Slash", "Piercing" };
    private static readonly string[] BleedTypes = { "Slash", "Piercing" };
    private static readonly string[] RadiationTypes = { "Radiation" };
    private static readonly string[] PoisonTypes = { "Poison" };

    /// <summary>Less than this isn't worth a line in the list.</summary>
    public const float FixMinimum = 1f;
    /// <summary>Below this much blood (percent) you keep taking damage.</summary>
    public const float LowBlood = 90f;
    /// <summary>From this much pain on, a painkiller is suggested.</summary>
    public const float BadPain = 50f;

    /// <summary>Everything wrong with the user's own body, most urgent first. The order doesn't depend on amounts, so lines don't jump around.</summary>
    private void AddFixes(EntityUid user, BioMonitorStateMessage msg)
    {
        if (msg.Dead)
            return;

        var items = CarriedMedical(user, int.MaxValue).Select(c => (Uid: GetEntity(c.Item), Info: c)).ToList();
        var parts = new Dictionary<TargetBodyPart, EntityUid>();
        foreach (var (uid, comp) in _body.GetBodyChildren(user))
            if (_body.GetTargetBodyPart(comp) is { } target && AllParts.Contains(target))
                parts[target] = uid;

        // Fills in the best item, or what is missing.
        void Add(BioMonitorProblem problem, TargetBodyPart part, float amount, (EntityUid Uid, BioMonitorCarriedItem Info)? best, string need,
            string name = "")
        {
            var fix = new BioMonitorFix { Problem = problem, Part = (ushort) part, Amount = amount, Name = name };
            if (best is { } item && TreatKindFor(item.Uid, part) is { } kind)
            {
                fix.Kind = kind;
                fix.Item = item.Info.Item;
                fix.ItemName = item.Info.Name;
                fix.Prototype = item.Info.Prototype;
                if (NeedleBlocked(user, item.Uid))
                    fix.Need = "self-treat-cant-inject";
                else if (AlreadyInBlood(user, item.Uid))
                    fix.Need = "bio-monitor-fix-working";
            }
            else
                fix.Need = need;

            msg.Fixes.Add(fix);
        }

        // Bleeding inside.
        if (msg.InternalBleeding)
        {
            var stopper = FindBleedStopper(user);
            var info = stopper is { } s ? items.FirstOrDefault(i => i.Uid == s).Info : null;
            msg.Fixes.Add(new BioMonitorFix
            {
                Problem = BioMonitorProblem.InternalBleeding,
                Part = (ushort) TargetBodyPart.Torso,
                Amount = msg.InternalBleedRate,
                Kind = SelfTreatKind.Pack,
                Item = info?.Item,
                ItemName = info?.Name ?? string.Empty,
                Prototype = info?.Prototype,
                Need = info == null ? "bio-monitor-fix-need-internal" : string.Empty,
            });
        }

        // Bleeding outside: from the worst cut.
        if (msg.BleedRate > 0.05f && parts.Count > 0)
        {
            var part = AllParts.Where(parts.ContainsKey).OrderByDescending(p => DamageOf(parts[p], BleedTypes)).First();
            Add(BioMonitorProblem.Bleeding, part, msg.BleedRate, Best(items, item =>
                TryComp<HealingComponent>(item, out var healing) && healing.BloodlossModifier < 0 && healing.ModifyBloodLevel <= 0
                && HealsThisBody(user, healing) && (IsLimb(part) || TreatKindFor(item, part) != SelfTreatKind.Tourniquet)
                    ? -healing.BloodlossModifier : 0f), "bio-monitor-fix-need-bleeding");
        }

        // Things stuck in you. One line per kind of thing per part.
        var freeHand = _hands.TryGetEmptyHand(user, out _);
        foreach (var part in msg.Parts)
        {
            foreach (var group in part.Embedded.GroupBy(e => (e.Prototype, e.Name, e.NeedsTool)))
            {
                var first = group.First();
                msg.Fixes.Add(new BioMonitorFix
                {
                    Problem = BioMonitorProblem.Stuck,
                    Part = part.Part,
                    Amount = group.Count(),
                    Kind = SelfTreatKind.Pull,
                    Name = first.Name,
                    Prototype = first.Prototype,
                    Stuck = first.Item,
                    Seconds = first.Seconds,
                    Need = first.NeedsTool ? "bio-monitor-fix-need-hemostat"
                        : !freeHand && !HoldsHemostat(user) ? "bio-monitor-fix-need-hand" : string.Empty,
                });
            }
        }

        // Broken bones. A splinted one is healing by itself.
        foreach (var part in msg.Parts.Where(p => p.Fracture && !p.Splinted))
            Add(BioMonitorProblem.Fracture, (TargetBodyPart) part.Part, 0f,
                Best(items, item => HasComp<TraumaSplintComponent>(item) ? 1f : 0f), "bio-monitor-fix-need-fracture");

        var arm = AllParts.Where(parts.ContainsKey).OrderByDescending(p => p is TargetBodyPart.LeftArm or TargetBodyPart.RightArm)
            .ThenByDescending(IsLimb).FirstOrDefault(TargetBodyPart.Torso);

        if (msg.PoisonDamage >= FixMinimum)
            Add(BioMonitorProblem.Poison, arm, msg.PoisonDamage, Best(items, i => MedicineFor(i, PoisonTypes)), "bio-monitor-fix-need-poison");

        if (msg.Blood < LowBlood && HasComp<BloodstreamComponent>(user))
            Add(BioMonitorProblem.LowBlood, arm, msg.Blood, Best(items, item =>
                TryComp<HealingComponent>(item, out var healing) && HealsThisBody(user, healing) ? healing.ModifyBloodLevel : 0f),
                "bio-monitor-fix-need-blood");

        // Damaged organs, and a chest that is still packed. Medicine does it, surgery is the other choice.
        foreach (var part in AllParts.Where(parts.ContainsKey))
        {
            var organ = WorstOrgan(user, parts[part]);
            var broken = _body.GetPartOrgans(parts[part]).Select(o => CompOrNull<TraumaOrganComponent>(o.Id)).OfType<TraumaOrganComponent>().ToList();
            var packed = part == TargetBodyPart.Torso && msg.Packed;
            var deep = Best(items, item => DeepFor(user, item));

            // Failed once: it works, but not at full strength. Surgery can't change that.
            if (organ is not { Damage: >= FixMinimum } && broken.Where(o => o.MaximumHealth < 99.5f).MinBy(o => o.MaximumHealth) is { } scarred)
                Add(BioMonitorProblem.Scar, part, scarred.MaximumHealth, deep, "bio-monitor-fix-need-deep", scarred.Kind.ToString().ToLowerInvariant());

            if (organ is not { Damage: >= FixMinimum } && !packed)
                continue;

            var name = organ is { Damage: >= FixMinimum } ? organ.Kind.ToString().ToLowerInvariant() : string.Empty;
            Add(name == string.Empty ? BioMonitorProblem.Packed : BioMonitorProblem.Organ, part, organ?.Damage ?? 0f, deep,
                "bio-monitor-fix-need-deep-or-surgery", name);
            var fix = msg.Fixes[^1];
            if (name != string.Empty)
                fix.More = broken.Count(o => o.Damage >= FixMinimum) - 1;

            // Surgery, if they know how and have everything for it.
            if (!msg.ViewerSkilled || !HasSurgeryTools(user) || Best(items, item => IsRealScalpel(item) ? 1f : 0f) is not { } scalpel)
                continue;
            if (!LiesDown(user))
            {
                if (deep == null)
                    fix.Need = "bio-monitor-fix-need-lie-down";
            }
            else if (fix.Need == string.Empty)
                fix.Surgery = scalpel.Info.Item;
            else
            {
                fix.Need = string.Empty;
                fix.Kind = SelfTreatKind.Surgery;
                fix.Item = scalpel.Info.Item;
                fix.ItemName = scalpel.Info.Name;
                fix.Prototype = scalpel.Info.Prototype;
            }
        }

        // Burns, then cuts and bruises.
        foreach (var (problem, types, need) in new[]
                 {
                     (BioMonitorProblem.Burn, BurnTypes, "bio-monitor-fix-need-burn"),
                     (BioMonitorProblem.Wound, CutTypes, "bio-monitor-fix-need-wound"),
                 })
        {
            var hurt = AllParts.Where(parts.ContainsKey).Select(p => (Part: p, Amount: DamageOf(parts[p], types)))
                .Where(p => p.Amount >= FixMinimum).ToList();
            // Damage that isn't on any one limb still needs a bandage.
            if (hurt.Count == 0 && DamageOf(user, types) is >= FixMinimum and var rest && parts.ContainsKey(TargetBodyPart.Torso))
                hurt.Add((TargetBodyPart.Torso, rest));

            foreach (var (part, amount) in hurt)
                Add(problem, part, amount, Best(items, item => HealingFor(user, parts[part], item, types)), need);
        }

        // Limbs that broke or failed can't heal all the way. The bone comes first. A doctor's bag mends every limb at once.
        foreach (var part in AllParts.Where(p => IsLimb(p) && parts.ContainsKey(p)))
            if (TryComp<TraumaLimbComponent>(parts[part], out var limb) && limb.MaximumHealth < 99.5f && !HasComp<FractureComponent>(parts[part]))
                Add(BioMonitorProblem.WeakLimb, part, limb.MaximumHealth, Best(items, item =>
                    DeepFor(user, item) * (CompOrNull<HealingComponent>(item) is { LimbHealingFraction: > 0 } ? 10f : 1f)), "bio-monitor-fix-need-deep");

        foreach (var part in msg.Parts.Where(p => p.Infection > 0f))
            Add(BioMonitorProblem.Infection, (TargetBodyPart) part.Part, part.Infection,
                Best(items, item => HasComp<AntisepticComponent>(item) ? 1f : 0f), "bio-monitor-fix-need-infection");

        if (msg.Radiation >= FixMinimum)
            Add(BioMonitorProblem.Radiation, arm, msg.Radiation, Best(items, i => MedicineFor(i, RadiationTypes)), "bio-monitor-fix-need-radiation");

        // From hunger, thirst, or too little blood or air. Low blood has its own line and comes first.
        if (DamageOf(user, ExhaustionTypes) is >= FixMinimum and var exhausted && msg.Blood >= LowBlood && parts.ContainsKey(TargetBodyPart.Torso))
            Add(BioMonitorProblem.Exhausted, TargetBodyPart.Torso, exhausted, Best(items, item => DeepFor(user, item)), "bio-monitor-fix-need-deep");

        if (msg.Pain >= BadPain && !msg.PainDulled)
            Add(BioMonitorProblem.Pain, arm, msg.Pain, Best(items, item =>
                CompOrNull<SelfTreatItemComponent>(item) is { Look: "medx" } marker ? MedicineIn(item, marker) : 0f), "bio-monitor-fix-need-pain");

        // Missing limbs and organs: put them back. A hand waits for its arm. Nobody misses an appendix, or an organ with a cyber one in its place.
        foreach (var op in msg.Operations.Where(o => o.Kind is (SelfTreatKind.PutOn or SelfTreatKind.PutIn) && o.Organ != "appendix"
                     && !msg.Organs.Any(m => m.Key == o.Organ && m.Cyber)))
        {
            var piece = op.Needs.Contains("piece") ? null : FindPiece(user, (TargetBodyPart) op.Part, op.Organ);
            msg.Fixes.Add(new BioMonitorFix
            {
                Problem = BioMonitorProblem.Missing,
                Part = op.Part,
                Name = op.Organ,
                Kind = op.Kind,
                Item = GetNetEntity(piece),
                ItemName = piece is { } p ? Name(p) : string.Empty,
                Prototype = piece is { } q ? MetaData(q).EntityPrototype?.ID : null,
                Need = op.Needs.Count > 0 ? "bio-monitor-op-need" : string.Empty,
                Needs = op.Needs,
            });
        }

        if (!msg.Critical)
            return;
        foreach (var fix in msg.Fixes)
        {
            fix.Need = "bio-monitor-fix-need-awake";
            fix.Surgery = null;
        }
    }

    /// <summary>The carried item with the highest score. Null if none scores above zero.</summary>
    private static (EntityUid Uid, BioMonitorCarriedItem Info)? Best(List<(EntityUid Uid, BioMonitorCarriedItem Info)> items, Func<EntityUid, float> score)
    {
        (EntityUid, BioMonitorCarriedItem)? best = null;
        var top = 0f;
        foreach (var item in items)
        {
            var points = score(item.Uid);
            if (points <= top)
                continue;
            top = points;
            best = item;
        }

        return best;
    }

    private float DamageOf(EntityUid uid, string[] types) =>
        TryComp<DamageableComponent>(uid, out var damage) ? types.Sum(t => damage.Damage.DamageDict.GetValueOrDefault(t).Float()) : 0f;

    /// <summary>How much this heals of the damage that is really there. Bandages and creams always come before Stimpaks.</summary>
    private float HealingFor(EntityUid user, EntityUid part, EntityUid item, string[] types)
    {
        if (TryComp<HealingComponent>(item, out var healing))
        {
            if (healing.ModifyBloodLevel > 0 || HasComp<SelfTreatItemComponent>(item) && Comp<SelfTreatItemComponent>(item).Kind == SelfTreatKind.Tourniquet
                || !HealsThisBody(user, healing))
                return 0f;
            var heals = types.Where(t => DamageOf(user, new[] { t }) > 0f || DamageOf(part, new[] { t }) > 0f)
                .Sum(t => MathF.Max(0f, -healing.Damage.DamageDict.GetValueOrDefault(t).Float()));
            return heals > 0f ? 100f + heals : 0f;
        }

        return MedicineFor(item, types);
    }

    /// <summary>Injector or drip with real medicine in it that helps against this kind of damage.</summary>
    private float MedicineFor(EntityUid item, string[] types)
    {
        if (!TryComp<SelfTreatItemComponent>(item, out var marker) || HasComp<HealingComponent>(item))
            return 0f;
        var heals = types.Sum(t => -marker.BodyBonus.DamageDict.GetValueOrDefault(t).Float() - marker.LimbBonus.DamageDict.GetValueOrDefault(t).Float());
        return heals > 0f && MedicineIn(item, marker) > 0f ? heals : 0f;
    }

    /// <summary>How well this heals organs, packed chests and weak limbs. Medicine that is still working in the blood comes last.</summary>
    private float DeepFor(EntityUid user, EntityUid item)
    {
        if (!TryComp<DeepHealingComponent>(item, out var deep))
            return 0f;
        if (TryComp<HealingComponent>(item, out var healing))
            return HealsThisBody(user, healing) ? deep.Points : 0f;
        if (!TryComp<SelfTreatItemComponent>(item, out var marker) || MedicineIn(item, marker) <= 0f)
            return 0f;
        return AlreadyInBlood(user, item) ? deep.Points * 0.01f : deep.Points;
    }

    private float MedicineIn(EntityUid item, SelfTreatItemComponent marker) =>
        TryGetDose(item, out var solution, out _) ? marker.Reagents.Sum(r => solution.GetTotalPrototypeQuantity(r).Float()) : 0f;

    private bool NeedleBlocked(EntityUid user, EntityUid item) =>
        HasComp<BlockInjectionComponent>(user) && !HasComp<HealingComponent>(item) && TryGetDose(item, out _, out _);

    /// <summary>The same medicine is still in the blood. Another dose now would be a waste, or an overdose.</summary>
    private bool AlreadyInBlood(EntityUid user, EntityUid item) =>
        TryComp<SelfTreatItemComponent>(item, out var marker) && marker.Reagents.Count > 0
        && TryComp<BloodstreamComponent>(user, out var blood)
        && _solutionContainer.ResolveSolution(user, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var chems)
        && marker.Reagents.Any(r => chems.GetTotalPrototypeQuantity(r) > 0);

    private bool HasSurgeryTools(EntityUid user) =>
        CarriesAny(user, HasComp<HemostatComponent>) && CarriesAny(user, HasComp<RetractorComponent>) && CarriesAny(user, HasComp<CauteryComponent>);

    /// <summary>The same rule as surgery, without its popup.</summary>
    private bool LiesDown(EntityUid user)
    {
        if (_standing.IsDown(user))
            return true;
        if (!TryComp<BuckleComponent>(user, out var buckle) || !TryComp<StrapComponent>(buckle.BuckledTo, out var strap))
            return false;
        var rotation = strap.Rotation;
        return rotation.GetCardinalDir() is Direction.West or Direction.East;
    }

    /// <summary>A hemostat somewhere on them, and a free hand to take it in.</summary>
    private bool CanGrabHemostat(EntityUid user) => _hands.TryGetEmptyHand(user, out _) && CarriesAny(user, HasComp<HemostatComponent>);

    /// <summary>Takes a hemostat out of a bag or pocket, if they don't hold one yet.</summary>
    private void GrabHemostat(EntityUid user)
    {
        if (HoldsHemostat(user) || !_hands.TryGetEmptyHand(user, out _))
            return;
        foreach (var carried in CarriedMedical(user, int.MaxValue))
            if (GetEntity(carried.Item) is var item && IsHemostat(item) && TakeInHand(user, item))
                return;
    }
}
