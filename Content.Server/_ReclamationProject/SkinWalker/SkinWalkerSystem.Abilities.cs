using System.Linq;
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

public sealed partial class SkinWalkerSystem
{
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    private TimeSpan _nextPulse;

    // Mirrors twice N14UnnaturalReg, one tick per second. PassiveDamage supplies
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
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyChameleonEvent>(OnBuyChameleon);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyStingEvent>(OnBuySting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerStingEvent>(OnSting);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyRegrowEvent>(OnBuyRegrow);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerRegrowEvent>(OnRegrow);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerRegrowCompleteEvent>(OnRegrowComplete);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyBladeEvent>(OnBlade);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyArmorEvent>(OnArmor);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyRegenerationEvent>(OnRegeneration);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyHybernateEvent>(OnHybernate);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerWakeEvent>(OnWake);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, MobStateChangedEvent>(OnMobState);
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
        comp.Armored = true;
    }

    private void OnRegeneration(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyRegenerationEvent args)
    {
        comp.Regeneration = true;
        SetRecovery(uid, comp.SuppressedUntil <= _timing.CurTime);
    }

    private void OnHybernate(EntityUid uid, SkinWalkerPredatorComponent comp, SkinWalkerBuyHybernateEvent args)
    {
        _actions.AddAction(uid, ref comp.WakeAction, "ActionSkinWalkerWake");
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

    private void OnSting(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerStingEvent args)
    {
        var user = ent.Owner;
        var target = args.Target;
        if (args.Handled || args.Performer != user || ent.Comp.StingAction == null ||
            user == target || !_mobs.IsAlive(user) || !HasComp<BloodstreamComponent>(target) ||
            _mobs.IsDead(target) || !_interaction.InRangeUnobstructed(user, target, 1.5f))
            return;

        // Reject partial doses before invoking the same instant transfer as a hypopen.
        if (!EntityManager.System<SharedSolutionContainerSystem>().TryGetInjectableSolution(target, out _, out var solution) ||
            solution.AvailableVolume < 30)
        {
            _popup.PopupEntity(Loc.GetString("hypospray-component-transfer-already-full-message", ("owner", target)), target, user);
            return;
        }

        var dose = Spawn("SkinWalkerStingDose", Transform(user).Coordinates);
        try
        {
            args.Handled = EntityManager.System<HypospraySystem>()
                .TryDoInject((dose, Comp<HyposprayComponent>(dose)), target, user, privateFeedback: true);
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
        var uid = ent.Owner;
        if (args.Handled || args.Performer != uid || ent.Comp.RegrowAction == null || !_mobs.IsAlive(uid))
            return;

        args.Handled = true;
        _doAfter.TryStartDoAfter(new Content.Shared.DoAfter.DoAfterArgs(EntityManager, uid,
            TimeSpan.FromSeconds(10), new SkinWalkerRegrowCompleteEvent(), uid)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = true,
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
        var count = EntityManager.System<Content.Server._ReclamationProject.Medical.RejuvenateRegrowSystem>()
            .Regrow((uid, body), limbsOnly: true);
        _popup.PopupEntity(Loc.GetString(count > 0 ? "skin-walker-regrown" : "skin-walker-no-limbs"), uid, uid);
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

    private void OnDamage(EntityUid uid, SkinWalkerPredatorComponent comp, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || !args.Damage.AnyPositive())
            return;

        // The arm blade's origin is the wielder, who carries CryptidQuarry.
        // Apply hide after quarry weapon bonuses. Never reduce healing or the feeding penalty.
        if (comp.Armored && !HasComp<SkinWalkerOrganComponent>(args.DamageSource))
            ApplyArmor(ref args);

        if (args.DamageSource is not { } source || TerminatingOrDeleted(source))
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
        ent.Comp.Sleeping = args.NewMobState == MobState.Dead && ent.Comp.WakeAction != null && !ent.Comp.ElixirDeath;
        if (ent.Comp.Sleeping)
            _popup.PopupEntity(Loc.GetString("skin-walker-sleep"), ent.Owner, ent.Owner);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextPulse)
            return;
        _nextPulse = now + TimeSpan.FromSeconds(1);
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

            if (!comp.Sleeping || !_mobs.IsDead(uid) || damage.TotalDamage <= 0)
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
        if (!ent.Comp.Sleeping || !_mobs.IsDead(uid))
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-awake"), uid, uid);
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
