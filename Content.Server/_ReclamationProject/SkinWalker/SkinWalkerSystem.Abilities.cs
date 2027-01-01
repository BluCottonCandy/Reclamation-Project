using Content.Shared._Misfits.Genetics.Abilities;
using Content.Server._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared.Body.Systems;
using Content.Shared.Standing;
using Content.Shared.ActionBlocker;
using System.Linq;
using Content.Server.Polymorph.Systems;
using Content.Shared.Polymorph;
using Robust.Shared.Prototypes;
using Content.Server.Body.Components;
using Content.Server.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Server._ReclamationProject.Cryptids;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.SkinWalker;

[RegisterComponent]
public sealed partial class SkinWalkerDisguiseBagComponent : Component;

[RegisterComponent]
public sealed partial class SkinWalkerDeerFormComponent : Component
{
    public EntityUid? ReturnAction;
}

public sealed partial class SkinWalkerSystem
{
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    private TimeSpan _nextPulse;

    // Four times N14UnnaturalReg, one tick per second. PassiveDamage supplies
    // the ordinary Human recovery profile whenever the boost is suspended.
    private static readonly DamageSpecifier Enhanced = new()
    {
        DamageDict =
        {
            ["Blunt"] = -0.8f, ["Slash"] = -0.8f, ["Piercing"] = -0.8f,
            ["Heat"] = -0.8f, ["Cold"] = -0.8f, ["Shock"] = -0.8f, ["Caustic"] = -0.8f,
            ["Asphyxiation"] = -1.4f, ["Bloodloss"] = -0.4f, ["Poison"] = -0.4f, ["Radiation"] = -0.4f,
        }
    };

    private void InitializeAbilities()
    {
        InitializeDecay();
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyDeerEvent>(OnBuyDeer);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerDeerEvent>(OnEnterDeer);
        SubscribeLocalEvent<SkinWalkerDeerFormComponent, SkinWalkerDeerEvent>(OnLeaveDeer);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyChameleonEvent>(OnBuyChameleon);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyBlindingStingEvent>(OnBuyBlindingSting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBlindingStingEvent>(OnBlindingSting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyPoisonStingEvent>(OnBuyPoisonSting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerPoisonStingEvent>(OnPoisonSting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyStingEvent>(OnBuySting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerStingEvent>(OnSting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyRegrowEvent>(OnBuyRegrow);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerRegrowEvent>(OnRegrow);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerRegrowCompleteEvent>(OnRegrowComplete);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyBladeEvent>(OnBlade);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyArmorEvent>(OnArmor);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyRegenerationEvent>(OnRegeneration);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerWakeEvent>(OnWake);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, DamageChangedEvent>(OnCloakedHit);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, BeforeDamageChangedEvent>(OnDamage,
            after: new[] { typeof(HunterEquipmentSystem) });
        SubscribeLocalEvent<SkinWalkerDisguiseBagComponent, MapInitEvent>(OnBag);
    }

    private void OnBlade(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyBladeEvent args)
    {
        _implants.AddImplant(uid, "SkinWalkerBladeImplant");
    }

    private void OnArmor(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyArmorEvent args)
    {
        if (comp.Armored)
            return;

        comp.Armored = true;
        // Move the highest threshold first so a large bonus cannot overwrite another state.
        foreach (var state in new[] { MobState.Dead, MobState.Critical, MobState.SoftCritical })
        {
            if (_thresholds.TryGetThresholdForState(uid, state, out var current))
                _thresholds.SetMobStateThreshold(uid, current.Value + 200, state);
        }
    }

    private void OnRegeneration(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyRegenerationEvent args)
    {
        if (comp.Evolved)
            return; // they already heal faster than this
        comp.Regeneration = true;
        SetRecovery(uid, comp.SuppressedUntil <= _timing.CurTime);
    }

    /// <summary>The parts of Evolution that live in this system. The rest is in ChangelingCellsSystem.Evolution.</summary>
    internal void BecomeEvolved(EntityUid uid, SkinWalkerPredatorComponent comp)
    {
        comp.Evolved = true;
        if (comp.WakeAction is { } wake)
            _metadata.SetEntityDescription(wake, Loc.GetString("skin-walker-hybernate-evolved-desc"));
        comp.SuppressedUntil = TimeSpan.Zero;
        _hunger.ScaleHungerDecay(uid, 0.5f); // back to a normal appetite
        if (!comp.Regeneration)
            return;
        comp.Regeneration = false; // replaced by the faster healing
        SetRecovery(uid, false);
    }

    private void OnBuyDeer(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyDeerEvent args)
    {
        if (comp.DeerAction == null)
            _actions.AddAction(uid, ref comp.DeerAction, "ActionSkinWalkerDeer");
    }

    private string? _deerPrototype;

    private void OnEnterDeer(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerDeerEvent args)
    {
        var uid = ent.Owner;
        if (args.Handled || args.Performer != uid || ent.Comp.DeerAction == null || HasComp<CentaurTransitionComponent>(uid) ||
            ent.Comp.Sleeping || !_mobs.IsAlive(uid))
            return;

        // Prefer the ordinary deer over a wasteland radstag. Never select a spawner or corpse.
        _deerPrototype ??= _prototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => !p.Abstract && p.Components.ContainsKey("MobState") &&
                        p.Components.ContainsKey("MovementSpeedModifier") &&
                        p.Components.ContainsKey("Damageable") &&
                        !p.ID.Contains("Dead", StringComparison.OrdinalIgnoreCase) &&
                        !p.ID.Contains("Corpse", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.ID)
            .Where(id => id.Contains("Deer", StringComparison.OrdinalIgnoreCase) ||
                         id.Contains("Radstag", StringComparison.OrdinalIgnoreCase))
            .OrderBy(id => id.EndsWith("MobDeer", StringComparison.OrdinalIgnoreCase) ? 0 :
                id.EndsWith("Radstag", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(id => id.Length)
            .ThenBy(id => id, StringComparer.Ordinal)
            .FirstOrDefault();

        var morph = EntityManager.System<PolymorphSystem>();
        if (_deerPrototype == null || morph.PolymorphEntity(uid, new PolymorphConfiguration
            {
                Entity = new EntProtoId(_deerPrototype),
                Forced = true, // Supply our own Shapeshift button instead of the generic revert action.
                TransferDamage = true,
                Inventory = PolymorphInventoryChange.None,
                RevertOnCrit = true,
                RevertOnDeath = true,
            }) is not { } deer)
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-deer-failed"), uid, uid);
            return;
        }

        var form = EnsureComp<SkinWalkerDeerFormComponent>(deer);
        if (!_actions.AddAction(deer, ref form.ReturnAction, "ActionSkinWalkerDeer"))
        {
            morph.Revert((deer, null));
            return;
        }
        Cells.FinishForm(uid, deer);
        args.Handled = true;
    }

    private void OnLeaveDeer(Entity<SkinWalkerDeerFormComponent> ent, ref SkinWalkerDeerEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || ent.Comp.ReturnAction == null)
            return;
        args.Handled = EntityManager.System<PolymorphSystem>().Revert((ent.Owner, null)) != null;
    }

    private void OnBuyChameleon(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyChameleonEvent args)
    {
        if (comp.ChameleonAction == null)
            _actions.AddAction(uid, ref comp.ChameleonAction, "ActionSkinWalkerChameleon");
    }

    private void OnBuySting(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyStingEvent args)
    {
        if (comp.StingAction == null)
            _actions.AddAction(uid, ref comp.StingAction, "ActionSkinWalkerSting");
    }

    private void OnBuyBlindingSting(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyBlindingStingEvent args)
    {
        if (comp.BlindingStingAction == null)
            _actions.AddAction(uid, ref comp.BlindingStingAction, "ActionSkinWalkerBlindingSting");
    }

    private void OnBuyPoisonSting(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyPoisonStingEvent args)
    {
        if (comp.PoisonStingAction == null)
            _actions.AddAction(uid, ref comp.PoisonStingAction, "ActionSkinWalkerPoisonSting");
    }

    private void OnSting(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerStingEvent args)
    {
        TrySting(ent.Owner, ent.Comp.StingAction, args, "SkinWalkerStingDose");
    }

    private void OnPoisonSting(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerPoisonStingEvent args)
    {
        TrySting(ent.Owner, ent.Comp.PoisonStingAction, args, "SkinWalkerPoisonStingDose");
    }

    private void OnBlindingSting(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerBlindingStingEvent args)
    {
        BlindTarget(ent.Owner, ent.Comp.BlindingStingAction, args);
    }

    internal void BlindTarget(EntityUid uid, EntityUid? action, SkinWalkerBlindingStingEvent args)
    {
        if (TrySting(uid, action, args, "SkinWalkerBlindingStingDose") is { } recipient &&
            !HasComp<SkinWalkerPredatorComponent>(recipient) &&
            !HasComp<SkinWalkerDeerFormComponent>(recipient) &&
            !HasComp<SkinWalkerCentaurComponent>(recipient))
            EntityManager.System<Content.Shared.StatusEffect.StatusEffectsSystem>()
                .TryAddStatusEffect<StingBlindnessComponent>(recipient, "StingBlindness", TimeSpan.FromSeconds(20) *
                    EntityManager.System<Content.Server._ReclamationProject.Institute.Director.DrugResistanceSystem>().StingMultiplier(recipient), true);
    }

    internal EntityUid? TrySting(EntityUid user, EntityUid? action, Content.Shared.Actions.EntityTargetActionEvent args, string prototype)
    {
        var target = args.Target;
        if (args.Handled || args.Performer != user || action == null ||
            user == target || !_mobs.IsAlive(user) || !HasComp<BloodstreamComponent>(target) ||
            _mobs.IsDead(target) || !_interaction.InRangeUnobstructed(user, target, 1.5f))
            return null;

        var dose = Spawn(prototype, Transform(user).Coordinates);
        try
        {
            EntityManager.System<HypospraySystem>().TryDoInject(
                (dose, Comp<HyposprayComponent>(dose)), target, user, true, out var recipient);
            args.Handled = recipient != null;
            return recipient;
        }
        finally
        {
            QueueDel(dose);
        }
    }

    private void OnBuyRegrow(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyRegrowEvent args)
    {
        if (comp.RegrowAction == null)
            _actions.AddAction(uid, ref comp.RegrowAction, "ActionSkinWalkerRegrow");
    }

    private void OnRegrow(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerRegrowEvent args)
    {
        BeginRegrow(ent.Owner, ent.Comp.RegrowAction, args);
    }

    private void BeginRegrow(EntityUid uid, EntityUid? action, SkinWalkerRegrowEvent args)
    {
        if (args.Handled || args.Performer != uid || action == null || !_mobs.IsAlive(uid))
            return;

        args.Handled = true;
        _doAfter.TryStartDoAfter(new Content.Shared.DoAfter.DoAfterArgs(EntityManager, uid,
            TimeSpan.FromSeconds(10), new SkinWalkerRegrowCompleteEvent(), uid)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = !Cells.IsAdvanced(uid),
            BlockDuplicate = true,
            CancelDuplicate = false,
        });
    }

    private void OnRegrowComplete(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerRegrowCompleteEvent args)
    {
        if (args.Cancelled || args.Handled || args.Args.User != uid || comp.RegrowAction == null ||
            !_mobs.IsAlive(uid) || !TryComp<Content.Shared.Body.Components.BodyComponent>(uid, out var body))
            return;

        args.Handled = true;
        EntityManager.System<RejuvenateRegrowSystem>().Regrow((uid, body));
        HealRegrownBody(uid);
        _popup.PopupEntity(Loc.GetString("skin-walker-regrown"), uid, uid);
    }

    internal void HealRegrownBody(EntityUid uid)
    {
        var kept = KeptDecay(uid);
        var trauma = EntityManager.System<TraumaSystem>();
        var parts = EntityManager.System<SharedBodySystem>();
        foreach (var (part, limb) in parts.GetBodyChildren(uid).ToArray())
        {
            if (HasComp<FractureComponent>(part))
                trauma.Repair(uid, part, TraumaKind.Fracture, surgical: true);
            trauma.RestoreLostCapacity(part, 100f);
            if (TryComp<DamageableComponent>(part, out var wounds))
            {
                _damage.SetAllDamage(part, wounds, FixedPoint2.Zero);
                parts.CheckBodyPart((part, limb), parts.GetTargetBodyPart(limb), false, wounds);
            }
        }
        trauma.RepairInjuredOrgans(uid, 200f);
        trauma.ReduceInternalBleeding(uid, float.MaxValue);
        if (TryComp<BloodstreamComponent>(uid, out var blood))
        {
            var stream = EntityManager.System<Content.Server.Body.Systems.BloodstreamSystem>();
            stream.TryModifyBleedAmount(uid, -blood.BleedAmount, blood);
            if (blood.BloodSolution is { } solution)
                stream.TryModifyBloodLevel(uid, solution.Comp.Solution.AvailableVolume, blood);
        }
        if (TryComp<DamageableComponent>(uid, out var damage))
            _damage.SetAllDamage(uid, damage, FixedPoint2.Zero);
        if (kept > 0)
            SetCellular(uid, kept);
    }

    private void SetRecovery(EntityUid uid, bool enhanced)
    {
        var passive = EnsureComp<PassiveDamageComponent>(uid);
        passive.Interval = 1f;
        passive.DamageCap = enhanced ? 300 : 20;
        passive.AllowedStates = new() { MobState.Alive };
        if (enhanced)
            passive.AllowedStates.Add(MobState.Critical);
        passive.Damage = enhanced ? new DamageSpecifier(Enhanced)
            : new DamageSpecifier(_prototypes.Index<Content.Shared.Damage.Prototypes.DamageGroupPrototype>("Brute"), -0.07f)
              + new DamageSpecifier { DamageDict = { ["Heat"] = -0.07f } };
        Dirty(uid, passive);
    }

    private bool IsHunterWeapon(EntityUid source)
    {
        if (TerminatingOrDeleted(source))
            return false;
        return HasComp<HunterSilverComponent>(source) || HasComp<HunterBladeComponent>(source) ||
               HasComp<HunterRifleComponent>(source) || HasComp<HunterUndertakerRoundComponent>(source) ||
               HasComp<HunterDeputyWeaponComponent>(source) ||
               MetaData(source).EntityPrototype?.ID is "CryptidHarpoon" or "CryptidHarpoonHook" or
                    "CryptidSilverCrucifix" or "CryptidHunterSequoia" or "CryptidHunterWhisper" or "CryptidSilverShotgun" or
                    "CryptidUndertaker" or "CryptidBullet";
    }

    public static bool Suppress(SkinWalkerPredatorComponent comp, TimeSpan now)
    {
        if (now < comp.SuppressedUntil)
            return false;
        comp.SuppressedUntil = now + TimeSpan.FromMinutes(1);
        return true;
    }

    private void OnCloakedHit(Entity<SkinWalkerPredatorComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == ent.Owner ||
            !TryComp<ChameleonInvisibilityActionComponent>(ent.Comp.ChameleonAction, out var cloak) ||
            !cloak.Active || cloak.Effortless || cloak.Target != ent.Owner ||
            !TryComp<BloodstreamComponent>(ent.Owner, out var blood))
            return;

        EntityManager.System<Content.Server.Body.Systems.BloodstreamSystem>()
            .TryModifyBleedAmount(ent.Owner, blood.MaxBleedAmount - blood.BleedAmount, blood);
    }

    private void OnDamage(EntityUid uid, SkinWalkerPredatorComponent comp, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || _dealingDecay || !args.Damage.AnyPositive())
            return;

        // The cloak's cellular cost bypasses evolved hide.
        if (comp.ChameleonAction is { } cloak && args.DamageSource == cloak)
            return;

        // The arm blade's origin is the wielder, who carries CryptidQuarry.
        // Apply hide after quarry weapon bonuses. Never reduce healing or the feeding penalty.
        if (comp.Armored && !HasComp<SkinWalkerOrganComponent>(args.DamageSource))
            ApplyArmor(ref args);

        // Hunter weapons don't stop an evolved one's healing.
        if (comp.Evolved || args.DamageSource is not { } source || TerminatingOrDeleted(source))
            return;
        if (_timing.CurTime < comp.SuppressedUntil)
            return;
        if (!IsHunterWeapon(source) && !(TryComp<ProjectileComponent>(source, out var shot) &&
            shot.Weapon is { } weapon && IsHunterWeapon(weapon)))
            return;
        if (!Suppress(comp, _timing.CurTime))
            return;
        if (comp.Regeneration)
            SetRecovery(uid, false);
        if (comp.Regeneration || comp.WakeAction != null)
            _popup.PopupEntity(Loc.GetString("skin-walker-suppressed"), uid, uid);
    }

    private static void ApplyArmor(ref BeforeDamageChangedEvent args)
    {
        var adjusted = new DamageSpecifier(args.Damage);
        foreach (var (kind, amount) in args.Damage.DamageDict)
        {
            if (amount > 0)
                adjusted.DamageDict[kind] = amount * 0.8f;
        }
        args.Damage = adjusted;
    }

    private void OnMobState(Entity<SkinWalkerPredatorComponent> ent, ref MobStateChangedEvent args)
    {
        RemComp<SkinWalkerFeigningComponent>(ent.Owner);
        ent.Comp.Sleeping = args.NewMobState == MobState.Dead && ent.Comp.WakeAction != null && !ent.Comp.ElixirDeath;
        if (ent.Comp.Sleeping)
            _popup.PopupEntity(Loc.GetString("skin-walker-sleep"), ent.Owner, ent.Owner);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        UpdateCentaur(now);
        if (now < _nextPulse)
            return;
        _nextPulse = now + TimeSpan.FromSeconds(1);
        UpdateDecay(now);
        var query = EntityQueryEnumerator<SkinWalkerPredatorComponent, DamageableComponent>();
        while (query.MoveNext(out var uid, out var comp, out var damage))
        {
            if (comp.SuppressedUntil > now)
                continue;
            if (comp.SuppressedUntil != TimeSpan.Zero)
            {
                comp.SuppressedUntil = TimeSpan.Zero;
                if (comp.Regeneration)
                    SetRecovery(uid, true);
            }

            if (!comp.Sleeping || damage.TotalDamage <= 0)
                continue;
            var healing = new DamageSpecifier();
            foreach (var (kind, amount) in damage.Damage.DamageDict)
            {
                if (amount > 0)
                    healing.DamageDict[kind] = amount > 10 ? -10 : -amount;
            }
            _damage.TryChangeDamage(uid, healing, ignoreResistances: true, interruptsDoAfters: false,
                canSever: false, doPartDamage: false);
        }
    }

    private void OnWake(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerWakeEvent args)
    {
        var uid = ent.Owner;
        if (args.Handled || args.Performer != uid || ent.Comp.WakeAction == null)
            return;
        args.Handled = true;
        if (HasComp<SkinWalkerFeigningComponent>(uid))
        {
            RemComp<SkinWalkerFeigningComponent>(uid);
            ent.Comp.Sleeping = false;
            _thresholds.VerifyThresholds(uid);
            EntityManager.System<SharedAppearanceSystem>().SetData(uid, MobStateVisuals.State,
                Comp<MobStateComponent>(uid).CurrentState);
            EntityManager.System<ActionBlockerSystem>().UpdateCanMove(uid);
            if (_mobs.IsAlive(uid))
                EntityManager.System<StandingStateSystem>().Stand(uid);
            return;
        }
        // An advanced one can do it any time they have genetic damage, because nothing else heals that (user, 2026-12-30).
        if (_mobs.IsCritical(uid) || ent.Comp.Evolved && _mobs.IsAlive(uid) && Cellular(uid) > 0)
        {
            EnsureComp<SkinWalkerFeigningComponent>(uid);
            ent.Comp.Sleeping = true;
            EntityManager.System<StandingStateSystem>().Down(uid);
            EntityManager.System<ActionBlockerSystem>().UpdateCanMove(uid);
            EntityManager.System<SharedAppearanceSystem>().SetData(uid, MobStateVisuals.State, MobState.Dead);
            _popup.PopupEntity(Loc.GetString("skin-walker-sleep"), uid, uid);
            return;
        }
        if (!ent.Comp.Sleeping || !_mobs.IsDead(uid))
        {
            _popup.PopupEntity(Loc.GetString(ent.Comp.Evolved ? "skin-walker-awake-evolved" : "skin-walker-awake"), uid, uid);
            return;
        }
        if (!_thresholds.TryGetDeadThreshold(uid, out var lethal) ||
            Comp<DamageableComponent>(uid).TotalDamage >= lethal.Value)
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-wait"), uid, uid);
            return;
        }

        // Re-evaluate the current damage. Do not reset damage or grant a full heal.
        var thresholds = Comp<MobThresholdsComponent>(uid);
        var previous = thresholds.AllowRevives;
        _thresholds.SetAllowRevives(uid, true, thresholds);
        _thresholds.SetAllowRevives(uid, previous, thresholds);
        ent.Comp.Sleeping = _mobs.IsDead(uid);
        if (_mobs.IsAlive(uid))
            EntityManager.System<StandingStateSystem>().Stand(uid);
    }

    // Eligible items from shared_clothing.yml and Nuclear14 Loadouts/outerClothing.yml.
    private static readonly string[][] Outfits =
    {
        new[] { "ClothingUniformJumpsuitCasualBlue", "ClothingUniformJumpsuitCasualRed",
            "ClothingUniformJumpsuitFlannel", "ClothingUniformJumpsuitCowboyBrown" },
        new[] { "ClothingShoesBootsCowboyBlack", "ClothingShoesBootsCowboyBrown", "ClothingShoesBootsCombat" },
        new[] { "ClothingHeadHatBeanie", "ClothingHeadHatFedoraBrown", "ClothingHeadHatFedoraGrey" },
        new[] { "N14ClothingOuterLeatherArmor", "N14ClothingOuterMetalArmor" }
    };

    private void OnBag(Entity<SkinWalkerDisguiseBagComponent> bag, ref MapInitEvent args)
    {
        var coordinates = Transform(bag.Owner).Coordinates;
        foreach (var options in Outfits)
        {
            var item = Spawn(_random.Pick(options), coordinates);
            _storage.Insert(bag.Owner, item, out _, playSound: false);
        }
    }
}
