// #Reclamation Project - augments: install rules, capacity, overload, effects on/off.
using System.Linq;
using Content.Server.Body.Components;
using Content.Server.Popups;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Jittering;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberwareSystem : SharedCyberwareSystem
{
    [Dependency] private readonly CyberFeaturesSystem _features = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly ISerializationManager _serialization = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly CyberInfectionSystem _infection = default!;
    [Dependency] private readonly Content.Server._Misfits.Hallucinations.HallucinationsSystem _hallucinations = default!;
    [Dependency] private readonly Content.Shared.StatusEffect.StatusEffectsSystem _status = default!;

    /// <summary>How often an overloaded body twitches.</summary>
    private static readonly TimeSpan OverloadInterval = TimeSpan.FromSeconds(10);

    /// <summary>How long a twitch knocks one augment out.</summary>
    private static readonly TimeSpan OverloadKnockout = TimeSpan.FromSeconds(15);

    /// <summary>Chance per twitch that one augment shuts off for a moment.</summary>
    private const float OverloadKnockoutChance = 0.25f;

    /// <summary>Chance that an augment fitted by hand (not the Augment chamber) gets infected.</summary>
    public const float HandInstallInfectionChance = 0.35f; // #Reclamation Project - injectors: 35% (the augment table is 10%)

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CyberAugmentComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<CyberAugmentComponent, EntGotRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<CyberAugmentComponent, ComponentShutdown>(OnAugmentShutdown);
        SubscribeLocalEvent<AddImplantAttemptEvent>(OnImplantAttempt);
        SubscribeLocalEvent<CyberBodyComponent, DamageModifyEvent>(OnDamageModify);
    }

    #region Install / remove

    private void OnImplantAttempt(AddImplantAttemptEvent args)
    {
        if (args.Cancelled || !TryComp<CyberAugmentComponent>(args.Implant, out var aug))
            return;

        // #Reclamation Project - only the Institute augment chamber (the auto-doc) can fit advanced augments
        // (user, 2026-12-25). It marks what it's about to fit as clean first.
        if (aug.Tier == CyberTier.Advanced && !HasComp<CyberCleanInstallComponent>(args.Implant))
        {
            _popup.PopupEntity(Loc.GetString("cyber-fit-autodoc"), args.Target, args.User, PopupType.MediumCaution);
            args.Cancel();
            return;
        }

        if (!CanFit(args.Target, args.Implant, aug, out var reason))
        {
            _popup.PopupEntity(Loc.GetString(reason), args.Target, args.User, PopupType.MediumCaution);
            args.Cancel();
        }
    }

    /// <summary>Whether this augment fits in the body at all (hard slot limit, one-per-person augments).</summary>
    public bool CanFit(EntityUid body, EntityUid augment, CyberAugmentComponent aug, out LocId reason)
    {
        // #Reclamation Project - the Director's muscles go in any body (user, 2026-12-30).
        if (!CanHaveAugments(body) && !HasComp<CyberAnyBodyComponent>(augment))
        {
            reason = "cyber-fit-species";
            return false;
        }

        reason = "cyber-fit-slot-full";
        var proto = MetaData(augment).EntityPrototype?.ID;
        var sameSlot = 0;
        foreach (var (other, otherAug) in GetAugments(body))
        {
            if (other == augment)
                continue;

            if (SameSlot(otherAug.Slot, aug.Slot))
                sameSlot++;

            // The icon on screen can only count one set of dermal shields: normal or advanced, not both.
            if (HasComp<CyberDermalShieldComponent>(augment) && HasComp<CyberDermalShieldComponent>(other))
            {
                reason = "cyber-fit-unique";
                return false;
            }

            if (proto != null && MetaData(other).EntityPrototype?.ID == proto && HasComp<CyberUniqueComponent>(augment))
            {
                reason = "cyber-fit-unique";
                return false;
            }
        }

        return sameSlot < HardLimit(body, aug.Slot);
    }

    // #Reclamation Project - race rules (user, 2026-12-10): robots get their own augment system later, super mutants
    // and nightkin are too big. Augmented Humans, Institute Humans, Gen 3 synths and Coursers start with 12 points; Escaped Synths 8; everyone else 6.
    private static readonly HashSet<string> TwelvePointSpecies = new() { "AugmentedHuman", "Gen3Synth", "Courser", "InstituteHuman" };
    // #Reclamation Project - the Director race starts with 18 and holds 6 arm augments, not 4 (user, 2026-12-21).
    // Body Expanders: 4 doses, the same max as everyone.
    private const string DirectorSpecies = "Director";
    public const int DirectorStartingCapacity = 18;
    public const int DirectorExtraArmSlots = 2;
    // #Reclamation Project - Escaped Synth: 8, a bit more than a human (user, 2026-12-19)
    private static readonly HashSet<string> EightPointSpecies = new() { "EscapedSynth" };
    private static readonly HashSet<string> NoAugmentSpecies = new() { "SuperMutant", "Nightkin" };

    public bool CanHaveAugments(EntityUid body)
    {
        if (!TryComp<HumanoidAppearanceComponent>(body, out var humanoid))
            return true;

        var species = humanoid.Species.Id;
        return !species.StartsWith("Robot") && !NoAugmentSpecies.Contains(species);
    }

    public int StartingCapacity(EntityUid body)
    {
        if (!TryComp<HumanoidAppearanceComponent>(body, out var humanoid))
            return 6;
        if (humanoid.Species.Id == DirectorSpecies)
            return DirectorStartingCapacity;
        if (TwelvePointSpecies.Contains(humanoid.Species.Id))
            return 12;
        return EightPointSpecies.Contains(humanoid.Species.Id) ? 8 : 6;
    }

    private static bool IsArm(CyberSlot slot) => slot is CyberSlot.Arm or CyberSlot.LeftArm or CyberSlot.RightArm;

    private static bool SameSlot(CyberSlot a, CyberSlot b) => a == b || IsArm(a) && IsArm(b);

    /// <summary>Most augments a slot can physically hold. Arms: 2 arms x 2.</summary>
    public static int HardLimit(CyberSlot slot) => slot switch
    {
        CyberSlot.Spine or CyberSlot.Eyes or CyberSlot.Liver => 1,
        _ when IsArm(slot) => 4,
        _ => 2,
    };

    /// <summary>Most augments a slot can hold in this body: the Director race has one more arm slot.</summary>
    public int HardLimit(EntityUid body, CyberSlot slot)
    {
        var limit = HardLimit(slot);
        if (IsArm(slot) && TryComp<HumanoidAppearanceComponent>(body, out var humanoid) && humanoid.Species.Id == DirectorSpecies)
            limit += DirectorExtraArmSlots;
        return limit;
    }

    /// <summary>How many a slot holds without needing a Body Expander (or being an Augmented Human).</summary>
    public static int FreeLimit(CyberSlot slot) => IsArm(slot) ? 2 : 1;

    private void OnImplanted(Entity<CyberAugmentComponent> ent, ref ImplantImplantedEvent args)
    {
        if (args.Implanted is not { } body)
            return;

        ent.Comp.Body = body;
        ent.Comp.Active = false;
        Dirty(ent);
        EnsureComp<CyberBodyComponent>(body);

        // Fitted by hand: risk of infection. The Augment chamber marks its installs as clean.
        if (!RemComp<CyberCleanInstallComponent>(ent) && _random.Prob(HandInstallInfectionChance))
            _infection.Infect(body);

        Recalculate(body);
    }

    private void OnRemoved(Entity<CyberAugmentComponent> ent, ref EntGotRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ImplanterComponent.ImplantSlotId || ent.Comp.Body is not { } body)
            return;

        Deactivate(ent, body);
        ent.Comp.Body = null;
        Dirty(ent);

        if (!TerminatingOrDeleted(body))
            Recalculate(body);
    }

    private void OnAugmentShutdown(Entity<CyberAugmentComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Body is { } body && !TerminatingOrDeleted(body))
            Deactivate(ent, body);
    }

    #endregion

    #region Public API

    /// <summary>
    /// #Reclamation Project - Advanced (Institute-made) augments double as trackers: true while the body carries
    /// one whose hidden transmitter wasn't cut out and that isn't broken. Normal augments never track.
    /// </summary>
    public bool HasInstituteTracker(EntityUid body)
    {
        foreach (var (_, aug) in GetAugments(body))
        {
            if (CarriesTransmitter(aug) && !aug.BackdoorCut && !aug.Broken)
                return true;
        }

        return false;
    }

    /// <summary>
    /// #Reclamation Project - every Advanced augment carries the Institute's transmitter, whoever made it, whoever wears
    /// it and however it got in (fabricator, box, spawn menu, surgery, saved between rounds).
    /// </summary>
    public static bool CarriesTransmitter(CyberAugmentComponent aug)
    {
        return aug.InstituteMade || aug.Tier == CyberTier.Advanced;
    }

    /// <summary>Every augment in the body (working or not).</summary>
    public IEnumerable<(EntityUid Uid, CyberAugmentComponent Comp)> GetAugments(EntityUid body)
    {
        if (!TryComp<ImplantedComponent>(body, out var implanted) || implanted.ImplantContainer == null)
            yield break;

        foreach (var implant in implanted.ImplantContainer.ContainedEntities.ToArray())
        {
            if (TryComp<CyberAugmentComponent>(implant, out var aug))
                yield return (implant, aug);
        }
    }

    /// <summary>True when an augment of this prototype is in the body and working.</summary>
    public bool HasActive<T>(EntityUid body) where T : IComponent
    {
        foreach (var (uid, aug) in GetAugments(body))
        {
            if (aug.Active && HasComp<T>(uid))
                return true;
        }

        return false;
    }

    /// <summary>Switch an augment off or on (the Director's kill switch).</summary>
    public void SetShutDown(EntityUid augment, bool shutDown, CyberAugmentComponent? aug = null)
    {
        if (!Resolve(augment, ref aug) || aug.ShutDown == shutDown)
            return;

        aug.ShutDown = shutDown;
        Dirty(augment, aug);
        if (aug.Body is { } body)
            Recalculate(body);
    }

    /// <summary>Kill an augment for good.</summary>
    public void Break(EntityUid augment, CyberAugmentComponent? aug = null)
    {
        if (!Resolve(augment, ref aug))
            return;

        aug.Broken = true;
        Dirty(augment, aug);
        if (aug.Body is { } body)
            Recalculate(body);
    }

    /// <summary>Take one Body Expander dose. False when already at the max.</summary>
    public bool TryAddExpanderDose(EntityUid body)
    {
        if (!CanHaveAugments(body))
            return false;

        var comp = EnsureComp<CyberBodyComponent>(body);
        if (comp.ExpanderDoses >= CyberBodyComponent.MaxExpanderDoses)
            return false;

        comp.ExpanderDoses++;
        Dirty(body, comp);
        Recalculate(body);
        var ev = new CyberExpanderDoseAddedEvent();
        RaiseLocalEvent(body, ref ev);
        return true;
    }

    /// <summary>Normal humans need a Body Expander dose (or to be an Augmented Human) to use 2nd slots.</summary>
    public bool HasSecondSlots(EntityUid body, CyberBodyComponent? comp = null)
    {
        if (HasComp<AugmentedHumanComponent>(body))
            return true;

        return Resolve(body, ref comp, false) && comp.ExpanderDoses > 0;
    }

    /// <summary>Work out capacity, overload and which augments are on, then apply every stat.</summary>
    public void Recalculate(EntityUid body)
    {
        var comp = EnsureComp<CyberBodyComponent>(body);
        comp.BaseCapacity = StartingCapacity(body);
        var now = _timing.CurTime;
        var augments = GetAugments(body).ToList();

        // Capacity used counts every installed augment, working or not.
        comp.HasInstalledAugments = augments.Count > 0;
        comp.Used = augments.Sum(a => a.Comp.Cost);
        comp.AugmentCapacityBonus = 0;
        comp.NextAugmentRecovery = TimeSpan.MaxValue;
        foreach (var (uid, aug) in augments)
        {
            // Installation, removal and overload all recalculate this body. Keep only the
            // earliest outstanding deadline, and expire all simultaneous knockouts together.
            if (aug.OverloadOffUntil != TimeSpan.Zero && aug.OverloadOffUntil <= now)
                aug.OverloadOffUntil = TimeSpan.Zero;
            if (aug.OverloadOffUntil > now && aug.OverloadOffUntil < comp.NextAugmentRecovery)
                comp.NextAugmentRecovery = aug.OverloadOffUntil;

            if (WantsActive(uid, aug, now))
                comp.AugmentCapacityBonus += aug.CapacityBonus;
        }

        // 2nd slots without a Body Expander also put you over your limit.
        var secondSlotsWithoutExpander = false;
        if (!HasSecondSlots(body, comp))
        {
            var bySlot = augments.GroupBy(a => IsArm(a.Comp.Slot) ? CyberSlot.Arm : a.Comp.Slot);
            secondSlotsWithoutExpander = bySlot.Any(g => g.Count() > FreeLimit(g.Key));
        }

        var wasOverloaded = comp.Overloaded;
        comp.Overloaded = comp.Used > comp.Capacity || secondSlotsWithoutExpander;
        if (comp.Overloaded && !wasOverloaded)
        {
            comp.NextOverloadTick = now + OverloadInterval;
            _popup.PopupEntity(Loc.GetString("cyber-overload-start"), body, body, PopupType.LargeCaution);
        }

        // #Reclamation Project - over the limit you hear and see things; back under, it stops.
        if (comp.Overloaded != wasOverloaded)
            _hallucinations.RefreshIntensity(body);

        // Effects on/off.
        foreach (var (uid, aug) in augments)
        {
            if (WantsActive(uid, aug, now))
                Activate((uid, aug), body);
            else
                Deactivate((uid, aug), body);
        }

        // #Reclamation Project - two augments can give the same thing. When one goes, the other still gives it.
        foreach (var (uid, aug) in augments)
        {
            if (aug.Active)
                Grant(uid, body);
        }

        // Sum the stats of active augments.
        var speed = 1f;
        var melee = 1f;
        var unarmed = 1f;
        var slowdown = 1f;
        var grab = 0;
        var bleedBonus = 0f;
        var bloodRefresh = 1f;
        foreach (var (uid, aug) in augments)
        {
            if (!aug.Active)
                continue;

            if (!TryComp<CyberSpeedLegsComponent>(uid, out var legs) || legs.Enabled)
                speed *= aug.SpeedMultiplier;
            melee *= aug.MeleeMultiplier;
            unarmed *= aug.UnarmedMultiplier;
            slowdown *= aug.DamageSlowdownMultiplier;
            grab += aug.GrabStrengthBonus;
            bleedBonus += aug.BleedReductionBonus;
            bloodRefresh *= aug.BloodRefreshMultiplier;
        }

        comp.SpeedMultiplier = speed;
        comp.MeleeMultiplier = melee;
        comp.UnarmedMultiplier = unarmed;
        comp.DamageSlowdownMultiplier = slowdown;
        comp.GrabStrengthBonus = grab;
        ApplyBlood(body, comp, bleedBonus, bloodRefresh);

        Dirty(body, comp);
        Movement.RefreshMovementSpeedModifiers(body);
    }

    #endregion

    private bool WantsActive(EntityUid uid, CyberAugmentComponent aug, TimeSpan now)
    {
        return aug.Body != null && !aug.Broken && !aug.ShutDown && aug.OverloadOffUntil <= now;
    }

    private void Activate(Entity<CyberAugmentComponent> ent, EntityUid body)
    {
        if (ent.Comp.Active)
            return;

        ent.Comp.Active = true;
        if (TryComp<CyberGrantComponentsComponent>(ent, out var grant))
            grant.Added.Clear();
        Grant(ent, body);

        Dirty(ent);
        var ev = new CyberAugmentToggledEvent(body, true);
        RaiseLocalEvent(ent, ref ev);
    }

    /// <summary>Gives the body whatever this augment gives and the body doesn't have.</summary>
    private void Grant(EntityUid augment, EntityUid body)
    {
        if (!TryComp<CyberGrantComponentsComponent>(augment, out var grant))
            return;

        foreach (var (name, data) in grant.Components)
        {
            if (HasComp(body, data.Component.GetType()))
                continue;

            var comp = (Component) _serialization.CreateCopy(data.Component, notNullableOverride: true);
            comp.Owner = body;
            EntityManager.AddComponent(body, comp);
            if (!grant.Added.Contains(name))
                grant.Added.Add(name);
        }
    }

    private void Deactivate(Entity<CyberAugmentComponent> ent, EntityUid body)
    {
        if (!ent.Comp.Active)
            return;

        ent.Comp.Active = false;
        var stopping = new CyberAugmentStoppingEvent(body);
        RaiseLocalEvent(ent, ref stopping);
        if (TryComp<CyberGrantComponentsComponent>(ent, out var grant))
        {
            foreach (var name in grant.Added)
            {
                RemComp(body, _factory.GetRegistration(name).Type);
            }

            grant.Added.Clear();
        }

        if (!TerminatingOrDeleted(ent))
            Dirty(ent);

        var ev = new CyberAugmentToggledEvent(body, false);
        RaiseLocalEvent(ent, ref ev);
    }

    private void ApplyBlood(EntityUid body, CyberBodyComponent comp, float bleedBonus, float refreshMultiplier)
    {
        if (!TryComp<BloodstreamComponent>(body, out var blood))
            return;

        comp.OriginalBleedReduction ??= blood.BleedReductionAmount;
        comp.OriginalBloodRefresh ??= blood.BloodRefreshAmount.Float();

        blood.BleedReductionAmount = comp.OriginalBleedReduction.Value + bleedBonus;
        blood.BloodRefreshAmount = comp.OriginalBloodRefresh.Value * refreshMultiplier;
    }

    private void OnDamageModify(Entity<CyberBodyComponent> ent, ref DamageModifyEvent args)
    {
        foreach (var (_, aug) in GetAugments(ent))
        {
            if (!aug.Active || aug.DamageModifierSet is not { } setId)
                continue;

            if (_proto.TryIndex<DamageModifierSetPrototype>(setId, out var set))
                args.Damage = DamageSpecifier.ApplyModifierSet(args.Damage, set);
        }

        _features.HandleDamageModify(ent, ref args);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        var query = EntityQueryEnumerator<CyberBodyComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            // A restored body has no cached deadline. Check its implants once on the first tick.
            if (comp.NextAugmentRecovery == TimeSpan.Zero)
            {
                comp.NextAugmentRecovery = TimeSpan.MaxValue;
                foreach (var (_, aug) in GetAugments(uid))
                {
                    if (aug.OverloadOffUntil > TimeSpan.Zero && aug.OverloadOffUntil < comp.NextAugmentRecovery)
                        comp.NextAugmentRecovery = aug.OverloadOffUntil;
                }
            }

            if (now >= comp.NextAugmentRecovery)
                Recalculate(uid);

            if (!comp.Overloaded || now < comp.NextOverloadTick)
                continue;

            comp.NextOverloadTick = now + OverloadInterval;
            OverloadTwitch(uid, comp, now);
        }
    }

    private void OverloadTwitch(EntityUid body, CyberBodyComponent comp, TimeSpan now)
    {
        _jitter.DoJitter(body, TimeSpan.FromSeconds(3), true, 12f, 6f);
        _popup.PopupEntity(Loc.GetString("cyber-overload-twitch"), body, body, PopupType.MediumCaution);

        // #Reclamation Project - each spasm makes you trip out for a bit (the rainbow vision).
        _status.TryAddStatusEffect<Content.Shared.Drugs.SeeingRainbowsComponent>(body, "SeeingRainbows", TimeSpan.FromSeconds(6), true);

        var pain = new DamageSpecifier(_proto.Index<DamageTypePrototype>("Shock"), 2);
        _damage.TryChangeDamage(body, pain, true, false);

        if (!_random.Prob(OverloadKnockoutChance))
            return;

        var active = GetAugments(body).Where(a => a.Comp.Active).ToList();
        if (active.Count == 0)
            return;

        var (uid, aug) = _random.Pick(active);
        aug.OverloadOffUntil = now + OverloadKnockout;
        _popup.PopupEntity(Loc.GetString("cyber-overload-knockout", ("augment", Identity.Name(uid, EntityManager, body))), body, body, PopupType.MediumCaution);
        Recalculate(body);
    }
}

/// <summary>Raised on a body when it takes a Body Expander dose (the save keeps it right away).</summary>
[ByRefEvent]
public record struct CyberExpanderDoseAddedEvent;
