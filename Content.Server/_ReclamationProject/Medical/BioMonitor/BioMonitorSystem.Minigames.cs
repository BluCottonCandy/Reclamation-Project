// #Reclamation Project - a minigame for every treatment (2026-12-28): which item opens which game, what finishing it does,
// and the "Normal way" button. The rule: the ordinary way always works, a clean minigame heals about twice as much and also
// heals the limb itself, which ordinary bandages can't do.
using System.Linq;
using Content.Server.Abilities.Chitinid;
using Content.Server.Body.Components;
using Content.Server.Chemistry.EntitySystems;
using Content.Server.Medical.Components;
using Content.Shared._Misfits.Addictions;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Medical.BioMonitor;

public sealed partial class BioMonitorSystem
{
    [Dependency] private readonly HypospraySystem _hypospray = default!;
    [Dependency] private readonly InjectorSystem _injector = default!;
    [Dependency] private readonly WoundInfectionSystem _infection = default!;
    [Dependency] private readonly Content.Server._Shitmed.Medical.Surgery.SurgerySystem _surgery = default!;

    /// <summary>Knives and glass shards count as (bad) scalpels in surgery. The minigame wants a real one.</summary>
    public const float RealScalpelSpeed = 0.8f;
    /// <summary>Most a healing item gives back to the limb itself, before quality.</summary>
    public const float LimbHealing = 12f;
    /// <summary>Internal bleeding a clean dose of tranexamic acid takes away.</summary>
    public const float ClottingReduction = 0.5f;
    public const float SyringeStaminaRelief = 40f;
    /// <summary>What operating on yourself without a painkiller costs.</summary>
    public const float SurgeryStamina = 40f;
    private const string ClottingAgent = "TranexamicAcid";

    private static readonly string[] BurnTypes = { "Heat", "Cold", "Shock", "Caustic" };

    #region Which game

    private static bool IsLimb(TargetBodyPart part) => part is not (TargetBodyPart.Head or TargetBodyPart.Torso);

    /// <summary>Creams and salves: mostly for burns, and they don't stop bleeding.</summary>
    private static bool IsBurnItem(HealingComponent healing) =>
        healing.BloodlossModifier >= 0 && healing.ModifyBloodLevel <= 0
        && healing.Damage.DamageDict.Where(d => d.Value < 0).Sum(d => BurnTypes.Contains(d.Key) ? -d.Value.Float() : d.Value.Float()) > 0f;

    private bool IsRealScalpel(EntityUid item) => TryComp<ScalpelComponent>(item, out var scalpel) && scalpel.Speed >= RealScalpelSpeed;

    /// <summary>The minigame this item opens on this body part. Null: it can't be used there.</summary>
    public SelfTreatKind? TreatKindFor(EntityUid item, TargetBodyPart part)
    {
        if (HasComp<TraumaSplintComponent>(item))
            return SelfTreatKind.SetBone;
        if (TryComp<SelfTreatItemComponent>(item, out var marker))
            return marker.Kind;
        if (HasComp<AntisepticComponent>(item))
            return SelfTreatKind.Clean;
        if (IsRealScalpel(item))
            return SelfTreatKind.Surgery;
        if (TryComp<InjectorComponent>(item, out var injector))
            return injector.ToggleState == InjectorToggleMode.Inject ? SelfTreatKind.Syringe : null;
        if (!TryComp<HealingComponent>(item, out var healing))
            return null;
        if (healing.ModifyBloodLevel > 0)
            return SelfTreatKind.Drip;
        if (IsBurnItem(healing))
            return SelfTreatKind.Burn;
        if (!IsWrapItem(healing) && healing.LimbHealingFraction <= 0) // doctor's bags don't heal the body as a whole
            return null;
        return IsLimb(part) ? SelfTreatKind.Wrap : SelfTreatKind.BodyWrap;
    }

    /// <summary>Shows up in the bio-monitor's item bar.</summary>
    private bool IsMedicalItem(EntityUid item) =>
        HasComp<HealingComponent>(item) || HasComp<TraumaSplintComponent>(item) || HasComp<HemostatComponent>(item)
        || HasComp<AntisepticComponent>(item) || IsRealScalpel(item)
        || (HasComp<SelfTreatItemComponent>(item) || TryComp<InjectorComponent>(item, out var injector)
            && injector.ToggleState == InjectorToggleMode.Inject) && Dose(item) > 0f;

    /// <summary>What's inside an injector or syringe, and how much one use gives.</summary>
    private bool TryGetDose(EntityUid item, out Solution solution, out float amount)
    {
        solution = default!;
        amount = 0f;
        string name;
        if (TryComp<HyposprayComponent>(item, out var hypo))
            (name, amount) = (hypo.SolutionName, hypo.TransferAmount.Float());
        else if (TryComp<InjectorComponent>(item, out var injector))
            (name, amount) = (injector.SolutionName, injector.TransferAmount.Float());
        else
            return false;

        if (!_solutionContainer.TryGetSolution(item, name, out _, out var found) || found.Volume <= 0)
            return false;

        solution = found;
        amount = MathF.Min(amount, found.Volume.Float());
        return true;
    }

    private float Dose(EntityUid item) => TryGetDose(item, out _, out var amount) ? amount : 0f;

    /// <summary>Is there anything here for this item to heal?</summary>
    private bool NeedsHealing(EntityUid user, EntityUid part, HealingComponent healing)
    {
        foreach (var uid in new[] { user, part })
        {
            if (TryComp<DamageableComponent>(uid, out var damageable)
                && healing.Damage.DamageDict.Any(d => d.Value < 0 && damageable.Damage.DamageDict.GetValueOrDefault(d.Key) > 0))
                return true;
        }

        if (healing.LimbHealingFraction > 0 && _trauma.HasInjuredLimbs(user, healing.LimbHealingFraction))
            return true;
        if (!TryComp<BloodstreamComponent>(user, out var blood))
            return false;
        return healing.BloodlossModifier < 0 && blood.BleedAmount > 0
               || healing.ModifyBloodLevel > 0 && (_trauma.HasInternalBleeding(user) || _bloodstream.GetBloodLevelPercentage(user, blood) < 0.995f);
    }

    private bool HealsThisBody(EntityUid user, HealingComponent healing) =>
        healing.DamageContainers == null || CompOrNull<DamageableComponent>(user)?.DamageContainerID is not { } container
        || healing.DamageContainers.Contains(container);

    /// <summary>Something (a broken filter, rage) can stop medicine from working. It tells the player itself.</summary>
    private bool TreatmentBlocked(EntityUid user)
    {
        var attempt = new MedicalTreatmentAttemptEvent();
        RaiseLocalEvent(user, ref attempt);
        return attempt.Cancelled;
    }

    /// <summary>An item was put on a body part: check it makes sense there and open the right minigame.</summary>
    public bool TryStartItemTreat(EntityUid user, TargetBodyPart part, EntityUid partUid, EntityUid item)
    {
        if (TreatKindFor(item, part) is not { } kind)
            return Refuse(user, "self-treat-need-item");

        if (TryComp<HealingComponent>(item, out var healing))
        {
            if (!HealsThisBody(user, healing))
                return Refuse(user, "self-treat-wrong-body");
            if (kind == SelfTreatKind.Tourniquet && !IsLimb(part))
                return Refuse(user, "self-treat-tourniquet-limb");
            if (kind == SelfTreatKind.Tourniquet && CompOrNull<BloodstreamComponent>(user)?.BleedAmount is not > 0f)
                return Refuse(user, "self-treat-not-bleeding");
            if (!NeedsHealing(user, partUid, healing) && !(HasComp<DeepHealingComponent>(item) && NeedsDeepHealing(user, part, partUid)))
                return Refuse(user, "self-treat-nothing-to-heal");
        }

        var look = CompOrNull<SelfTreatItemComponent>(item)?.Look ?? string.Empty;
        switch (kind)
        {
            case SelfTreatKind.SetBone:
                if (!HasComp<FractureComponent>(partUid))
                    return Refuse(user, "self-treat-no-fracture");
                break;
            case SelfTreatKind.Clean:
                if (_infection.GetInfection(user, part) <= 0f)
                    return Refuse(user, "self-treat-not-dirty");
                break;
            case SelfTreatKind.Surgery:
                if (!CanOperate(user, true))
                    return false;
                var organ = WorstOrgan(user, partUid);
                if (organ == null && !NeedsChestSurgery(user, part))
                    return Refuse(user, "self-treat-no-organ-damage");
                StartTreat(user, kind, part, item, 1, tweak: msg =>
                {
                    msg.Look = organ?.Kind.ToString().ToLowerInvariant() ?? "stomach";
                    msg.Packed = part == TargetBodyPart.Torso && HasComp<PackedWoundComponent>(user);
                    msg.NormalWay = false; // the ordinary way is ordinary surgery
                });
                return true;
            case SelfTreatKind.AutoInject:
            case SelfTreatKind.Syringe:
            case SelfTreatKind.Drip when healing == null:
                if (!TryGetDose(item, out var solution, out var dose))
                    return Refuse(user, "self-treat-empty");
                if (HasComp<BlockInjectionComponent>(user))
                    return Refuse(user, "self-treat-cant-inject");
                var max = MathF.Max(1f, solution.MaxVolume.Float());
                var full = solution.Volume.Float();
                var color = solution.GetColor(_proto);
                StartTreat(user, kind, part, item, 1, tweak: msg =>
                {
                    msg.Look = look != string.Empty ? look : "syringe";
                    msg.Liquid = color;
                    msg.LevelFrom = full / max;
                    msg.LevelTo = (full - dose) / max;
                });
                return true;
        }

        var steps = kind is SelfTreatKind.Wrap or SelfTreatKind.BodyWrap ? Math.Max(2, WrapStrips - (IsSkilled(user) ? 1 : 0)) : 1;
        StartTreat(user, kind, part, item, steps, tweak: msg => msg.Look = look);
        return true;
    }

    private bool Refuse(EntityUid user, string key)
    {
        _popup.PopupEntity(Loc.GetString(key), user, user, PopupType.SmallCaution);
        return false;
    }

    #endregion

    #region Surgery

    /// <summary>The same rules as ordinary surgery on yourself: know how, lie down, and have the tools on you.</summary>
    private bool CanOperate(EntityUid user, bool tell)
    {
        if (!IsSkilled(user))
            return tell && Refuse(user, "self-treat-surgery-skill");
        if (!_surgery.IsLyingDown(user, user))
            return false; // it tells the player itself
        if (!CarriesAny(user, HasComp<HemostatComponent>) || !CarriesAny(user, HasComp<RetractorComponent>) || !CarriesAny(user, HasComp<CauteryComponent>))
            return tell && Refuse(user, "self-treat-surgery-tools");
        return true;
    }

    private bool CarriesAny(EntityUid user, Func<EntityUid, bool> wanted)
    {
        bool Inside(EntityUid holder, int depth) =>
            depth <= 3 && TryComp<ContainerManagerComponent>(holder, out var manager)
            && manager.Containers.Values.Any(c => c.ContainedEntities.Any(e => wanted(e) || Inside(e, depth + 1)));

        return _inventory.GetHandOrInventoryEntities(user).Any(item => wanted(item) || Inside(item, 0));
    }

    /// <summary>The most damaged organ in this part.</summary>
    private TraumaOrganComponent? WorstOrgan(EntityUid user, EntityUid part)
    {
        TraumaOrganComponent? worst = null;
        foreach (var (organ, _) in _body.GetPartOrgans(part))
        {
            if (TryComp<TraumaOrganComponent>(organ, out var injury) && injury.Damage > 0f && (worst == null || injury.Damage > worst.Damage))
                worst = injury;
        }

        return worst;
    }

    /// <param name="surgeon">Whoever did it, if it was someone else.</param>
    private void FinishSurgery(EntityUid user, TargetBodyPart part, EntityUid? surgeon = null)
    {
        if (FindPart(user, part) is not { } partUid)
            return;

        var kind = WorstOrgan(user, partUid)?.Kind;
        var chest = NeedsChestSurgery(user, part);
        if (kind == null && !chest)
            return;

        if (kind is { } organ)
            _trauma.Repair(user, partUid, organ, surgical: true);
        if (chest)
            _trauma.Repair(user, partUid, TraumaKind.InternalBleeding, surgical: true);

        OperationPain(user);

        if (surgeon is { } doctor && doctor != user)
        {
            _popup.PopupEntity(Loc.GetString("self-treat-surgery-done-other"), user, doctor, PopupType.Medium);
            return;
        }

        _popup.PopupEntity(kind == null
                ? Loc.GetString("self-treat-surgery-done-chest")
                : Loc.GetString("self-treat-surgery-done", ("organ", Loc.GetString($"self-treat-organ-{kind.Value.ToString().ToLowerInvariant()}"))),
            user, user, PopupType.Medium);
    }

    /// <summary>Bleeding inside, or old packing to take out.</summary>
    private bool NeedsChestSurgery(EntityUid user, TargetBodyPart part) =>
        part == TargetBodyPart.Torso && (_trauma.HasInternalBleeding(user) || HasComp<PackedWoundComponent>(user));

    #endregion

    #region Healing

    /// <summary>Damage to the whole body that bandages don't help with.</summary>
    private static readonly string[] ExhaustionTypes = { "Asphyxiation", "Bloodloss", "Cellular", "Starvation", "Dehydration" };

    /// <summary>Something in this part that only deep healing or surgery can fix.</summary>
    private bool NeedsDeepHealing(EntityUid user, TargetBodyPart part, EntityUid partUid) =>
        part == TargetBodyPart.Torso && HasComp<PackedWoundComponent>(user)
        || TryComp<TraumaLimbComponent>(partUid, out var limb) && limb.MaximumHealth < 100f
        || _body.GetPartOrgans(partUid).Any(o => TryComp<TraumaOrganComponent>(o.Id, out var organ) && (organ.Damage > 0f || organ.MaximumHealth < 100f))
        || DamageOf(user, ExhaustionTypes) > 0f;

    /// <summary>The way to get completely healthy without surgery. Needs no medical skill. Strength 0..1.</summary>
    private void FinishDeepHealing(EntityUid user, TargetBodyPart part, EntityUid item, float strength)
    {
        if (strength <= 0f || !TryComp<DeepHealingComponent>(item, out var deep) || FindPart(user, part) is not { } partUid)
            return;

        var points = deep.Points * strength;
        // A doctor's bag already mends every limb by itself.
        _trauma.HealDeep(user, partUid, points, CompOrNull<HealingComponent>(item) is not { LimbHealingFraction: > 0 });

        var exhausted = DamageOf(user, ExhaustionTypes);
        if (exhausted > 0f)
        {
            var share = MathF.Min(1f, points / exhausted);
            var heal = new DamageSpecifier();
            foreach (var type in ExhaustionTypes)
                if (DamageOf(user, new[] { type }) is > 0f and var amount)
                    heal.DamageDict[type] = -FixedPoint2.New(amount * share);
            _damageable.TryChangeDamage(user, heal, true, origin: user, canSever: false);
        }

        // Once the organs behind it are fine, the gauze can come out.
        if (part == TargetBodyPart.Torso && HasComp<PackedWoundComponent>(user) && !_trauma.HasInternalBleeding(user)
            && WorstOrgan(user, partUid) is not { Damage: >= FixMinimum })
        {
            RemComp<PackedWoundComponent>(user);
            _popup.PopupEntity(Loc.GetString("self-treat-deep-unpacked"), user, user, PopupType.Medium);
        }
    }

    private static DamageSpecifier HealingOnly(DamageSpecifier damage)
    {
        var heal = new DamageSpecifier();
        foreach (var (type, amount) in damage.DamageDict)
            if (amount < 0)
                heal.DamageDict[type] = amount;
        return heal;
    }

    /// <summary>Heals the limb itself. Ordinary bandages only heal the body as a whole.</summary>
    private void HealLimb(EntityUid user, TargetBodyPart part, DamageSpecifier heal)
    {
        if (!heal.Empty && FindPart(user, part) is { } partUid)
            _trauma.HealPart(partUid, heal);
    }

    /// <summary>Bandage, stitches, burn cream, tourniquet or blood pack put on with a minigame. The item's side damage is skipped.</summary>
    private void FinishHealing(EntityUid user, SelfTreatKind kind, TargetBodyPart part, EntityUid item, int mistakes)
    {
        if (!TryComp<HealingComponent>(item, out var healing) || !HealsThisBody(user, healing) || TreatmentBlocked(user))
            return;

        var power = WrapQuality(mistakes) * _special.GetIntelligenceTopicalHealingMultiplier(user);
        if (TryComp<BloodstreamComponent>(user, out var blood))
        {
            if (healing.BloodlossModifier < 0)
            {
                _bloodstream.TryModifyBleedAmount(user, healing.BloodlossModifier * power, blood);
                var closed = kind is SelfTreatKind.Stitch or SelfTreatKind.Tourniquet || blood.BleedAmount < 1f;
                if (mistakes == 0 && closed && blood.BleedAmount > 0)
                    _bloodstream.TryModifyBleedAmount(user, -blood.BleedAmount, blood);
            }

            if (healing.ModifyBloodLevel > 0)
                _bloodstream.TryModifyBloodLevel(user, healing.ModifyBloodLevel * power, blood);
        }

        if (healing.ModifyBloodLevel > 0 && _trauma.HasInternalBleeding(user)
            && _trauma.ReduceInternalBleeding(user, TraumaSystem.BloodPackInternalBleedReduction * power))
            _popup.PopupEntity(Loc.GetString("trauma-blood-pack-stopped-internal"), user, user);

        var heal = HealingOnly(healing.Damage);
        if (!heal.Empty)
        {
            _damageable.TryChangeDamage(user, heal * power, true, origin: user, canSever: false);
            if (kind != SelfTreatKind.Drip)
                HealLimb(user, part, heal * (MathF.Min(1f, LimbHealing / -heal.GetTotal().Float()) * power));
        }

        if (healing.LimbHealingFraction > 0)
            _trauma.HealInjuredLimbs(user, healing.LimbHealingFraction * WrapQuality(mistakes));
        FinishDeepHealing(user, part, item, WrapQuality(mistakes) / 2f);

        _infection.OnHealed(item, user, part);
        UseOne(item);

        var key = kind switch
        {
            SelfTreatKind.Stitch => "self-treat-stitch",
            SelfTreatKind.Burn => "self-treat-burn",
            SelfTreatKind.Tourniquet => "self-treat-tourniquet",
            SelfTreatKind.Drip => "self-treat-drip",
            _ => "self-treat-wrap",
        };
        _popup.PopupEntity(Loc.GetString($"{key}-{(mistakes == 0 ? "good" : "loose")}"), user, user);
    }

    /// <summary>The real dose goes in the same way as always, plus a bonus for doing it properly.</summary>
    private void FinishInjection(EntityUid user, SelfTreatKind kind, TargetBodyPart part, EntityUid item, int mistakes)
    {
        if (TreatmentBlocked(user) || !TryGetDose(item, out var solution, out var dose))
            return;

        // How much of a full use was real medicine for this item.
        var marker = CompOrNull<SelfTreatItemComponent>(item);
        var total = solution.Volume.Float();
        var share = dose / total;
        var medicine = marker?.Reagents.Sum(r => solution.GetTotalPrototypeQuantity(r).Float()) * share ?? 0f;
        var clotting = solution.GetTotalPrototypeQuantity(ClottingAgent).Float() * share;

        bool injected;
        float normal;
        if (TryComp<HyposprayComponent>(item, out var hypo))
        {
            normal = hypo.TransferAmount.Float();
            injected = _hypospray.TryDoInject((item, hypo), user, user);
        }
        else if (TryComp<InjectorComponent>(item, out var injector))
        {
            normal = injector.TransferAmount.Float();
            injected = _injector.InjectNow((item, injector), user, user);
        }
        else
            return;

        // The body was full, or something stopped it.
        if (!injected || solution.Volume.Float() >= total)
            return;

        if (marker != null)
            FinishDeepHealing(user, part, item, WrapQuality(mistakes) / 2f * Math.Clamp(medicine / MathF.Max(1f, normal), 0f, 1f));

        var bonus = WrapQuality(mistakes) - 1f;
        var strength = bonus * Math.Clamp(medicine / MathF.Max(1f, normal), 0f, 1f);
        if (marker != null && strength > 0f)
        {
            if (!marker.BodyBonus.Empty)
                _damageable.TryChangeDamage(user, marker.BodyBonus * strength, true, origin: user, canSever: false);
            HealLimb(user, part, marker.LimbBonus * strength);
            if (kind == SelfTreatKind.Syringe)
                _stamina.TakeStaminaDamage(user, -SyringeStaminaRelief * strength, visual: false);
        }

        if (clotting > 0f && _trauma.HasInternalBleeding(user))
            _trauma.ReduceInternalBleeding(user, ClottingReduction * bonus * Math.Clamp(clotting / 5f, 0f, 1f));

        _popup.PopupEntity(Loc.GetString(mistakes == 0 ? "self-treat-inject-good" : "self-treat-inject-loose"), user, user);
    }

    private void FinishClean(EntityUid user, TargetBodyPart part, EntityUid item, int mistakes)
    {
        if (!HasComp<AntisepticComponent>(item) || _infection.GetInfection(user, part) <= 0f)
            return;

        // Clean = gone. Every bit of dirt that fell back in leaves some, but it always beats the ordinary way.
        _infection.Clean(user, part, mistakes == 0 ? 100f : MathF.Max(60f, 100f - 10f * mistakes));
        _infection.UseAntiseptic(item);
        _popup.PopupEntity(Loc.GetString(_infection.GetInfection(user, part) > 0f ? "self-treat-clean-loose" : "self-treat-clean-good"), user, user);
    }

    #endregion

    #region The normal way

    private void OnTreatNormal(SelfTreatNormalMessage msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !_treating.TryGetValue(user, out var session)
            || session.Id != msg.Id)
            return;

        _treating.Remove(user);
        if (TreatStillValid(user, session) && _blocker.CanInteract(user, null))
            StartNormalWay(user, session.Kind, session.Item!.Value);
    }

    /// <summary>Skip the minigame: use the item the way it has always worked. Public so tests can run it without a client.</summary>
    public bool StartNormalWay(EntityUid user, SelfTreatKind kind, EntityUid item)
    {
        switch (kind)
        {
            case SelfTreatKind.Surgery:
                return false;
            case SelfTreatKind.Pull:
                return IsStuckIn(item, user, out var deep, out var baseTime) && StartRemoval(user, user, item, deep, baseTime);
            case SelfTreatKind.Pack:
                return StartStopBleedDoAfter(user, user, item);
        }

        if (!TakeInHand(user, item))
        {
            _popup.PopupEntity(Loc.GetString("self-treat-need-free-hand"), user, user, PopupType.SmallCaution);
            return false;
        }

        if (HasComp<TraumaSplintComponent>(item) || HasComp<InjectorComponent>(item))
            _interaction.InteractDoAfter(user, item, user, Transform(user).Coordinates, true);
        else
            _interaction.UseInHandInteraction(user, item);
        return true;
    }

    /// <summary>Makes it the item in the active hand, taking it out of a bag or pocket if needed.</summary>
    private bool TakeInHand(EntityUid user, EntityUid item)
    {
        if (!_hands.IsHolding(user, item, out var hand))
        {
            if (!_hands.TryPickupAnyHand(user, item) || !_hands.IsHolding(user, item, out hand))
                return false;
        }

        _hands.SetActiveHand(user, hand);
        return true;
    }

    #endregion

    #region Extra stats

    /// <summary>The body part with the most damage, for things that don't say where they were used.</summary>
    public TargetBodyPart WorstPart(EntityUid body)
    {
        var worst = TargetBodyPart.Torso;
        var most = FixedPoint2.Zero;
        foreach (var (uid, part) in _body.GetBodyChildren(body))
        {
            if (_body.GetTargetBodyPart(part) is not { } target || !AllParts.Contains(target)
                || !TryComp<DamageableComponent>(uid, out var damage) || damage.TotalDamage <= most)
                continue;
            most = damage.TotalDamage;
            worst = target;
        }

        return worst;
    }

    private void AddMinigameStats(EntityUid target, BioMonitorStateMessage msg)
    {
        foreach (var part in msg.Parts)
            part.Infection = _infection.GetInfection(target, (TargetBodyPart) part.Part);

        msg.InternalBleedRate = CompOrNull<TraumaBodyComponent>(target)?.InternalBleeding ?? 0f;

        if (TryComp<AddictedComponent>(target, out var addicted))
        {
            msg.Addiction = addicted.DrugName == string.Empty ? Loc.GetString("bio-monitor-addiction-unknown") : addicted.DrugName;
            msg.Withdrawal = !addicted.Suppressed;
        }

        if (msg.Dead)
            return;

        msg.PainDulled = OnPainkiller(target);
        msg.Pain = PainOf(msg) * (msg.PainDulled ? 0.25f : 1f);
    }

    /// <summary>0..100, added up from everything that hurts.</summary>
    public static float PainOf(BioMonitorStateMessage msg)
    {
        var pain = (100f - msg.Overall) * 0.4f + (msg.InternalBleeding ? 15f : 0f);
        foreach (var part in msg.Parts)
        {
            if (part.Missing)
                continue;
            pain += (100f - part.Health) * 0.1f + part.Embedded.Count * 6f + part.Infection * 0.15f;
            if (part.Fracture)
                pain += part.Splinted ? 6f : 15f;
        }

        return Math.Clamp(pain, 0f, 100f);
    }

    #endregion
}
