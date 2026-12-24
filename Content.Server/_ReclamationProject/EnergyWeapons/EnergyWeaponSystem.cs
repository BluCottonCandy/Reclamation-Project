using System.Linq;
using System.Numerics;
using Content.Server.Administration.Logs;
using Content.Server.Power.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Server._Misfits.Genetics.Abilities;
using Content.Shared.Damage.Components;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged;
using Content.Shared._Misfits.Weapons;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Content.Shared._ReclamationProject.Weapons.Ranged;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.EnergyWeapons;

/// <summary>
/// #Reclamation Project - how hard an energy weapon with parts hits, what its shots do when they land, and how much
/// charge they use.
/// </summary>
public sealed class EnergyWeaponSystem : SharedEnergyWeaponSystem
{
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly GunSystem _gun = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PhysicsSystem _physics = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    private const string CellSlot = "gun_magazine";
    private const string Structural = "Structural";

    private const float PierceShare = 0.6f;
    private const float ThinWallShare = 0.6f;
    private const float ArcShare = 0.4f;
    private const float ArcRange = 2.5f;
    private const float SplashShare = 0.5f;
    private const float SplashRange = 1.5f;
    private const float BurnShare = 0.4f;
    private const float BurnSeconds = 4f;
    private const float BurnCap = 40f;
    private const float RampPerHit = 0.08f;
    private const int RampHits = 5;
    private const float OverchargeDamage = 1.5f;
    private static readonly TimeSpan RampWindow = TimeSpan.FromSeconds(1.2);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<EnergyWeaponComponent, MapInitEvent>(OnMapInit);
        // After the system that makes some guns use more of their cell, or both would count.
        SubscribeLocalEvent<EnergyWeaponComponent, EntInsertedIntoContainerMessage>(OnInserted, after: [typeof(GunDamageBonusSystem)]);
        SubscribeLocalEvent<EnergyWeaponComponent, EntRemovedFromContainerMessage>(OnRemoved, after: [typeof(GunDamageBonusSystem)]);
        SubscribeLocalEvent<EnergyWeaponComponent, BatteryFireModeChangedEvent>(OnFireModeChanged);
        SubscribeLocalEvent<EnergyWeaponComponent, GunHitscanDamageEvent>(OnHitscanDamage);
        SubscribeLocalEvent<EnergyWeaponComponent, GunHitscanLandedEvent>(OnHitscanLanded);
        SubscribeLocalEvent<EnergyWeaponComponent, AmmoShotEvent>(OnBoltsFired);
        SubscribeLocalEvent<EnergyBoltComponent, ProjectileHitEvent>(OnBoltHit);
    }

    private void OnMapInit(Entity<EnergyWeaponComponent> ent, ref MapInitEvent args)
    {
        if (HasParts(ent.Comp))
            RefreshGun(ent);
    }

    #region Charge

    private void OnInserted(Entity<EnergyWeaponComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == CellSlot && HasParts(ent.Comp))
            SetShotCost(args.Entity, CostFactor(ent));
    }

    private void OnRemoved(Entity<EnergyWeaponComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == CellSlot && HasParts(ent.Comp) && !TerminatingOrDeleted(args.Entity))
            SetShotCost(args.Entity, 1f);
    }

    protected override void RefreshCell(Entity<EnergyWeaponComponent> ent)
    {
        if (HasComp<HitscanBatteryAmmoProviderComponent>(ent) || HasComp<ProjectileBatteryAmmoProviderComponent>(ent))
        {
            SetShotCost(ent, CostFactor(ent)); // it is its own cell
            return;
        }

        if (!_containers.TryGetContainer(ent, CellSlot, out var slot) || slot.ContainedEntities.Count == 0)
            return;

        SetShotCost(slot.ContainedEntities[0], CostFactor(ent));
    }

    private void OnFireModeChanged(Entity<EnergyWeaponComponent> ent, ref BatteryFireModeChangedEvent args)
    {
        if (HasParts(ent.Comp))
            RefreshCell(ent);
    }

    protected override void AfterShot(Entity<EnergyWeaponComponent> ent)
    {
        if (!ent.Comp.Overcharged)
            return;

        ent.Comp.Overcharged = false;
        RefreshCell(ent);
    }

    private float CostFactor(Entity<EnergyWeaponComponent> ent)
    {
        var factor = EnergyWeaponMath.CostMultiplier(ent.Comp, Prototypes);
        if (ent.Comp.Overcharged)
            factor *= OverchargeCost(ent.Comp);
        return TryComp<GunDamageBonusComponent>(ent, out var bonus) ? factor * bonus.FireCostMultiplier : factor;
    }

    /// <summary>Always counts from the cell's own prototype, so it can't drift however often parts are swapped.</summary>
    private void SetShotCost(EntityUid cell, float factor)
    {
        if (Prototype(cell) is not { } prototype)
            return;

        BatteryAmmoProviderComponent provider;
        float normal;
        if (TryComp<HitscanBatteryAmmoProviderComponent>(cell, out var beam) &&
            prototype.TryGetComponent<HitscanBatteryAmmoProviderComponent>(out var beamDefault, EntityManager.ComponentFactory))
            (provider, normal) = (beam, beamDefault.FireCost);
        else if (TryComp<ProjectileBatteryAmmoProviderComponent>(cell, out var bolt) &&
                 prototype.TryGetComponent<ProjectileBatteryAmmoProviderComponent>(out var boltDefault, EntityManager.ComponentFactory))
            (provider, normal) = (bolt, Mode(cell)?.FireCost ?? boltDefault.FireCost);
        else
            return;

        provider.FireCost = normal * factor;
        Dirty(cell, provider);
        if (!TryComp<BatteryComponent>(cell, out var battery))
            return;

        // Counts the shots left again.
        var ev = new ChargeChangedEvent(battery.CurrentCharge, battery.MaxCharge);
        RaiseLocalEvent(cell, ref ev);
    }

    /// <summary>What a gun with several kinds of shot is set to.</summary>
    private BatteryWeaponFireMode? Mode(EntityUid gun) =>
        TryComp<BatteryWeaponFireModesComponent>(gun, out var modes) && modes.FireModes.Count > modes.CurrentFireMode
            ? modes.FireModes[modes.CurrentFireMode]
            : null;

    #endregion

    #region Damage

    /// <summary>How hard the gun hits without parts, for the kind of shot it is set to.</summary>
    private float BaseDamage(Entity<EnergyWeaponComponent> ent)
    {
        if (Mode(ent) is { } mode && Prototypes.TryIndex<EntityPrototype>(mode.Prototype, out var bolt) &&
            bolt.TryGetComponent<HitscanAmmoComponent>(out var ammo, EntityManager.ComponentFactory) &&
            ammo.Proto is { } id && Prototypes.TryIndex(id, out var beam) && beam.Damage is { } damage)
            return damage.GetTotal().Float() * beam.Beams;

        return ent.Comp.Damage;
    }

    /// <summary>The lens in the gun, if it made this beam.</summary>
    private EnergyPartPrototype? LensOf(EnergyWeaponComponent gun, HitscanPrototype beam) =>
        gun.Parts.TryGetValue(EnergyPartSlot.Lens, out var fitted) && Prototypes.Index(fitted.Part) is { } lens && lens.Beam == beam.ID
            ? lens
            : null;

    private float DamageFactor(EnergyWeaponComponent gun) =>
        EnergyWeaponMath.Multiplier(gun, EnergyStat.Damage, Prototypes) * (gun.Overcharged ? OverchargeDamage : 1f);

    private void OnHitscanDamage(Entity<EnergyWeaponComponent> ent, ref GunHitscanDamageEvent args)
    {
        if (!HasParts(ent.Comp) || args.Damage is not { } damage)
            return;

        // Some guns add their own damage on top of the beam later on. Parts change the whole shot, so count it in here.
        var bonus = CompOrNull<GunDamageBonusComponent>(ent)?.BonusDamage is { } extra ? extra / args.Hitscan.Beams : new DamageSpecifier();
        var factor = DamageFactor(ent.Comp);
        if (LensOf(ent.Comp, args.Hitscan) is not { } lens)
        {
            args.Damage = Scale(damage + bonus, factor) - bonus;
            return;
        }

        if (lens.Effect == EnergyPartEffect.Ramp)
            factor *= 1f + RampPerHit * CountHits(ent, args.Target);

        // The lens only shapes the beam: how hard it hits still comes from the gun.
        var total = BaseDamage(ent) * factor / args.Hitscan.Beams;
        var specifier = new DamageSpecifier();
        specifier.DamageDict["Heat"] = FixedPoint2.New(total * (1f - lens.ConvertShare));
        if (lens.ConvertTo is { } type)
            specifier.DamageDict[type] = FixedPoint2.New(total * lens.ConvertShare);
        args.Damage = specifier - bonus;
    }

    /// <summary>What it does to walls doesn't change.</summary>
    private static DamageSpecifier Scale(DamageSpecifier damage, float factor)
    {
        var scaled = new DamageSpecifier(damage);
        foreach (var type in scaled.DamageDict.Keys.ToList())
        {
            if (type != Structural)
                scaled.DamageDict[type] *= factor;
        }

        return scaled;
    }

    private int CountHits(EntityUid gun, EntityUid target)
    {
        var ramp = EnsureComp<EnergyRampComponent>(gun);
        var again = ramp.Target == target && Timing.CurTime - ramp.LastHit < RampWindow;
        ramp.Hits = again ? Math.Min(RampHits, ramp.Hits + 1) : 0;
        ramp.Target = target;
        ramp.LastHit = Timing.CurTime;
        return ramp.Hits;
    }

    private void Hurt(EntityUid target, DamageSpecifier damage, EntityUid? user, EntityUid? gun, string how)
    {
        var name = ToPrettyString(target);
        if (_damage.TryChangeDamage(target, damage, origin: user) is not { } dealt || !dealt.AnyPositive())
            return;

        _log.Add(LogType.HitScanHit, $"{ToPrettyString(user):user} hit {name:target} with {how} from {ToPrettyString(gun):gun} and dealt {dealt.GetTotal():damage} damage");
    }

    #endregion

    #region Beams

    private void OnHitscanLanded(Entity<EnergyWeaponComponent> ent, ref GunHitscanLandedEvent args)
    {
        switch (LensOf(ent.Comp, args.Hitscan)?.Effect)
        {
            case EnergyPartEffect.Pierce when HasComp<MobStateComponent>(args.Hit):
                Continue(args, PierceShare, false);
                break;
            case EnergyPartEffect.ThinWalls when !HasComp<MobStateComponent>(args.Hit):
                Continue(args, ThinWallShare, true);
                break;
            case EnergyPartEffect.Arc when HasComp<MobStateComponent>(args.Hit):
                if (Nearest(args.Hit, args.User, ArcRange) is not { } next)
                    break;

                var shock = new DamageSpecifier();
                shock.DamageDict["Shock"] = args.Damage.GetTotal() * ArcShare;
                var from = _transform.GetMapCoordinates(args.Hit);
                var line = _transform.GetMapCoordinates(next).Position - from.Position;
                if (line.Length() > 0.05f)
                    args.Beams.Add(_gun.MakeBeam(from, line.Normalized(), line.Length(), args.Hit, true));
                Hurt(next, shock, args.User, ent, "an arc");
                break;
        }
    }

    /// <summary>Carries a beam on behind what it hit.</summary>
    private void Continue(GunHitscanLandedEvent args, float share, bool throughWall)
    {
        var start = args.From.Offset(args.Direction * args.Distance);
        var left = args.Hitscan.MaxLength - args.Distance;
        if (left < 0.5f)
            return;

        var ray = new CollisionRay(start.Position, args.Direction, args.Hitscan.CollisionMask);
        var hits = _physics.IntersectRayWithPredicate(start.MapId, ray, (args.Hit, args.User),
            static (uid, skip) => uid == skip.Hit || uid == skip.User, left, false);

        var end = left;
        EntityUid? target = null;
        foreach (var hit in hits)
        {
            var mob = HasComp<MobStateComponent>(hit.HitEntity);
            // Someone lying down is only hit when aimed at, like with any other shot.
            if (mob && CompOrNull<RequireProjectileTargetComponent>(hit.HitEntity)?.Active == true)
                continue;

            // More wall straight behind the first one: too thick.
            if (throughWall && !mob && hit.Distance < 1.05f)
                return;

            end = hit.Distance;
            target = hit.HitEntity;
            break;
        }

        args.Beams.Add(_gun.MakeBeam(start, args.Direction, end, args.Gun, true));
        if (target is { } next)
            Hurt(next, args.Damage * share, args.User, args.Gun, throughWall ? "a beam through a wall" : "a piercing beam");
    }

    private EntityUid? Nearest(EntityUid around, EntityUid? shooter, float range)
    {
        var center = _transform.GetMapCoordinates(around);
        EntityUid? best = null;
        var closest = float.MaxValue;
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(center, range))
        {
            if (mob.Owner == around || mob.Owner == shooter || _mobs.IsDead(mob, mob.Comp))
                continue;

            var distance = (_transform.GetWorldPosition(mob) - center.Position).LengthSquared();
            if (distance >= closest || !_interaction.InRangeUnobstructed(around, mob.Owner, range + 0.5f))
                continue;

            best = mob;
            closest = distance;
        }

        return best;
    }

    #endregion

    #region Bolts

    private void OnBoltsFired(Entity<EnergyWeaponComponent> ent, ref AmmoShotEvent args)
    {
        if (!HasParts(ent.Comp))
            return;

        var factor = DamageFactor(ent.Comp);
        var effect = Effect(ent.Comp, EnergyPartSlot.Nozzle);
        foreach (var bolt in args.FiredProjectiles)
        {
            if (!TryComp<ProjectileComponent>(bolt, out var projectile))
                continue;

            projectile.Damage = Scale(projectile.Damage, factor);
            if (TryComp<StaminaDamageOnCollideComponent>(bolt, out var stun))
                stun.Damage *= factor;
            if (TryComp<TemperatureProjectileComponent>(bolt, out var temperature))
                temperature.Heat *= factor;
            if (effect is not (EnergyPartEffect.Splash or EnergyPartEffect.Burn))
                continue;

            var comp = EnsureComp<EnergyBoltComponent>(bolt);
            comp.SplashShare = effect == EnergyPartEffect.Splash ? SplashShare : 0f;
            comp.BurnShare = effect == EnergyPartEffect.Burn ? BurnShare : 0f;
        }
    }

    private void OnBoltHit(Entity<EnergyBoltComponent> ent, ref ProjectileHitEvent args)
    {
        var damage = new DamageSpecifier(args.Damage);
        damage.DamageDict.Remove(Structural);

        if (ent.Comp.SplashShare > 0f && Nearest(args.Target, args.Shooter, SplashRange) is { } next)
            Hurt(next, damage * ent.Comp.SplashShare, args.Shooter, ent, "splashing plasma");

        if (ent.Comp.BurnShare <= 0f || !HasComp<MobStateComponent>(args.Target))
            return;

        var burn = EnsureComp<SlagBurnComponent>(args.Target);
        if (burn.Remaining <= 0f)
            burn.NextTick = Timing.CurTime + TimeSpan.FromSeconds(1);
        burn.Remaining = Math.Min(BurnCap, burn.Remaining + damage.GetTotal().Float() * ent.Comp.BurnShare);
        burn.PerSecond = burn.Remaining / BurnSeconds;
        burn.Source = args.Shooter;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<SlagBurnComponent>();
        while (query.MoveNext(out var uid, out var burn))
        {
            if (Timing.CurTime < burn.NextTick)
                continue;

            burn.NextTick += TimeSpan.FromSeconds(1);
            var amount = Math.Min(burn.PerSecond, burn.Remaining);
            burn.Remaining -= amount;
            var damage = new DamageSpecifier();
            damage.DamageDict["Caustic"] = FixedPoint2.New(amount);
            var source = Exists(burn.Source) ? burn.Source : null;
            if (burn.Remaining <= 0.05f)
                RemCompDeferred(uid, burn);
            _damage.TryChangeDamage(uid, damage, interruptsDoAfters: false, origin: source);
        }
    }

    #endregion
}
