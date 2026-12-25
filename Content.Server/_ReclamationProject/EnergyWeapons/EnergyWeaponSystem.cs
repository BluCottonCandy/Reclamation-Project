using System.Linq;
using System.Numerics;
using Content.Server.Administration.Logs;
using Content.Server.DeltaV.Weapons.Ranged.Components;
using Content.Server.Power.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Server._Misfits.Genetics.Abilities;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Weapons.Ranged;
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
using Content.Shared._ReclamationProject.Cyberware;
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
    [Dependency] private readonly CrankChargeSystem _crank = default!;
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

    /// <summary>What the numbers of an arm laser are worked out from while that kind of cell isn't in it.</summary>
    private static readonly EntProtoId NormalLaserCell = "N14MicrofusionCell";
    private static readonly EntProtoId NormalPlasmaCell = "N14PlasmaCartridge";

    /// <summary>What an arm laser does to its owner when it overheats.</summary>
    private const float ArmBurn = 5f;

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
        if (args.Container.ID != CellSlot)
            return;

        if (ent.Comp.Dual)
            SetSide(ent, ReadCell(args.Entity) is { Plasma: true });
        if (ent.Comp.Dual || HasParts(ent.Comp))
            SetShotCost(args.Entity, CostFactor(ent));
    }

    private void OnRemoved(Entity<EnergyWeaponComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != CellSlot)
            return;

        if ((ent.Comp.Dual || HasParts(ent.Comp)) && !TerminatingOrDeleted(args.Entity))
            SetShotCost(args.Entity, 1f);
        if (!TerminatingOrDeleted(ent))
            SetSide(ent, false); // an empty arm fires its own weak beam
    }

    /// <summary>The arm laser's power dial was turned.</summary>
    public void RefreshShotCost(EntityUid gun)
    {
        if (TryComp<EnergyWeaponComponent>(gun, out var comp))
            RefreshCell((gun, comp));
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

    protected override void AfterShot(Entity<EnergyWeaponComponent> ent, EntityUid user)
    {
        if (ent.Comp.Dual && ent.Comp.Lock == EnergyLock.Overheated)
        {
            var burn = new DamageSpecifier();
            burn.DamageDict["Heat"] = ArmBurn;
            _damage.TryChangeDamage(user, burn, true, false);
        }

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
        if (TryComp<CyberLaserComponent>(ent, out var arm))
            factor *= CyberLaserSystem.CostFactor(arm.Power);
        return TryComp<GunDamageBonusComponent>(ent, out var bonus) ? factor * bonus.FireCostMultiplier : factor;
    }

    /// <summary>Always counts from the cell's own prototype, so it can't drift however often parts are swapped.</summary>
    private void SetShotCost(EntityUid cell, float factor)
    {
        if (Prototype(cell) is not { } prototype)
            return;

        BatteryAmmoProviderComponent provider;
        float normal;
        // Bolts first: a tesla cell has a beam too, but that one is switched off.
        if (TryComp<ProjectileBatteryAmmoProviderComponent>(cell, out var bolt) &&
            prototype.TryGetComponent<ProjectileBatteryAmmoProviderComponent>(out var boltDefault, EntityManager.ComponentFactory))
            (provider, normal) = (bolt, Mode(cell)?.Cost ?? boltDefault.FireCost);
        else if (TryComp<HitscanBatteryAmmoProviderComponent>(cell, out var beam) &&
                 prototype.TryGetComponent<HitscanBatteryAmmoProviderComponent>(out var beamDefault, EntityManager.ComponentFactory))
            (provider, normal) = (beam, beamDefault.FireCost);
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
    private (string Bolt, float Cost)? Mode(EntityUid gun)
    {
        if (TryComp<BatteryWeaponFireModesComponent>(gun, out var modes) && modes.FireModes.Count > modes.CurrentFireMode)
            return (modes.FireModes[modes.CurrentFireMode].Prototype, modes.FireModes[modes.CurrentFireMode].FireCost);

        return TryComp<EnergyGunComponent>(gun, out var energy) && energy.CurrentFireMode is { } mode ? (mode.Prototype, mode.FireCost) : null;
    }

    /// <summary>What a cell without anything done to it fires.</summary>
    private readonly record struct CellShot(float Damage, int Pellets, float Charge, float Cost, bool Plasma);

    private CellShot? ReadCell(EntityUid cell) => Prototype(cell) is { } prototype ? ReadCell(prototype) : null;

    private CellShot? ReadCell(EntityPrototype cell)
    {
        var factory = EntityManager.ComponentFactory;
        if (!cell.TryGetComponent<BatteryComponent>(out var battery, factory))
            return null;

        if (cell.TryGetComponent<ProjectileBatteryAmmoProviderComponent>(out var bolts, factory))
        {
            var bolt = Prototypes.Index<EntityPrototype>(bolts.Prototype);
            if (!bolt.TryGetComponent<ProjectileComponent>(out var projectile, factory))
                return null;

            var pellets = bolt.TryGetComponent<ProjectileSpreadComponent>(out var spread, factory) ? spread.Count : 1;
            return new CellShot(Total(projectile.Damage) * pellets, pellets, battery.MaxCharge, bolts.FireCost,
                projectile.Damage.DamageDict.ContainsKey("Caustic"));
        }

        if (!cell.TryGetComponent<HitscanBatteryAmmoProviderComponent>(out var beams, factory))
            return null;

        var beam = Prototypes.Index<HitscanPrototype>(beams.Prototype);
        return new CellShot(beam.Damage == null ? 0f : Total(beam.Damage) * beam.Beams, 1, battery.MaxCharge, beams.FireCost, false);
    }

    private CellShot? LoadedCell(EntityUid gun) =>
        _containers.TryGetContainer(gun, CellSlot, out var slot) && slot.ContainedEntities.Count > 0 ? ReadCell(slot.ContainedEntities[0]) : null;

    /// <summary>One side of an arm laser as if it was a gun of its own, for the numbers and places at the desk. Other guns are just themselves.</summary>
    public EnergyWeaponComponent Side(Entity<EnergyWeaponComponent> gun, bool plasma)
    {
        if (!gun.Comp.Dual)
            return gun.Comp;

        if (LoadedCell(gun) is not { } shot || shot.Plasma != plasma)
            shot = ReadCell(Prototypes.Index(plasma ? NormalPlasmaCell : NormalLaserCell))!.Value;

        return new EnergyWeaponComponent
        {
            Dual = true,
            Plasma = plasma,
            Damage = shot.Damage,
            CellCharge = shot.Charge,
            ShotCost = shot.Cost,
            Parts = PartsOf(gun.Comp, plasma),
        };
    }

    #endregion

    #region Damage

    /// <summary>Damage without what it does to walls.</summary>
    private static float Total(DamageSpecifier damage) =>
        damage.GetTotal().Float() - (damage.DamageDict.TryGetValue(Structural, out var walls) ? walls.Float() : 0f);

    /// <summary>How hard a whole shot hits without parts, for the kind of shot the gun is set to.</summary>
    private float BaseDamage(Entity<EnergyWeaponComponent> ent)
    {
        if (ent.Comp.Dual)
            return LoadedCell(ent)?.Damage ?? ent.Comp.Damage;

        if (Mode(ent) is { } mode && Prototypes.TryIndex<EntityPrototype>(mode.Bolt, out var bolt) &&
            bolt.TryGetComponent<HitscanAmmoComponent>(out var ammo, EntityManager.ComponentFactory) &&
            ammo.Proto is { } id && Prototypes.TryIndex(id, out var beam) && beam.Damage is { } damage)
            return damage.GetTotal().Float() * beam.Beams;

        return ent.Comp.Damage;
    }

    /// <summary>A nozzle shapes the plasma, but how hard it hits comes from the gun and its cartridge.</summary>
    private float NozzleFactor(Entity<EnergyWeaponComponent> ent, DamageSpecifier? shot, int pellets)
    {
        if (!ent.Comp.Plasma || !ent.Comp.Parts.ContainsKey(EnergyPartSlot.Nozzle) || shot == null || Total(shot) is not (> 0f and var each))
            return 1f;

        return BaseDamage(ent) / pellets / each;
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
        var cranked = TryComp<CrankChargeComponent>(ent, out var crank) ? _crank.GetBonusDamage(crank) : null;
        if (cranked != null)
            bonus += cranked / args.Hitscan.Beams;

        var factor = DamageFactor(ent.Comp) * NozzleFactor(ent, args.Hitscan.Damage, args.Hitscan.Beams);
        if (LensOf(ent.Comp, args.Hitscan) is not { } lens)
        {
            args.Damage = Scale(damage + bonus, factor) - bonus;
            return;
        }

        if (lens.Effect == EnergyPartEffect.Ramp)
            factor *= 1f + RampPerHit * CountHits(ent, args.Target);

        // The lens only shapes the beam: how hard it hits still comes from the gun.
        var total = (BaseDamage(ent) + (cranked?.GetTotal().Float() ?? 0f)) * factor / args.Hitscan.Beams;
        // A pulse gun stays good against machines.
        if (OwnBeam(ent) is { MachineDamageMultiplier: var machines } && HasComp<MachineTargetComponent>(args.Target))
            total *= machines;
        var specifier = new DamageSpecifier();
        specifier.DamageDict["Heat"] = FixedPoint2.New(total * (1f - lens.ConvertShare));
        if (lens.ConvertTo is { } type)
            specifier.DamageDict[type] = FixedPoint2.New(total * lens.ConvertShare);
        args.Damage = specifier - bonus;
    }

    /// <summary>The beam the gun would fire without a lens.</summary>
    private HitscanPrototype? OwnBeam(EntityUid gun)
    {
        if (!TryComp<HitscanBatteryAmmoProviderComponent>(gun, out var provider) &&
            (!_containers.TryGetContainer(gun, CellSlot, out var slot) || slot.ContainedEntities.Count == 0 ||
             !TryComp(slot.ContainedEntities[0], out provider)))
            return null;

        return Prototypes.TryIndex<HitscanPrototype>(provider.Prototype, out var beam) ? beam : null;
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
        var pellets = ent.Comp.Dual ? LoadedCell(ent)?.Pellets ?? 1 : ent.Comp.Pellets;
        foreach (var bolt in args.FiredProjectiles)
        {
            if (!TryComp<ProjectileComponent>(bolt, out var projectile))
                continue;

            var own = Prototype(bolt) is { } prototype &&
                      prototype.TryGetComponent<ProjectileComponent>(out var normal, EntityManager.ComponentFactory) ? normal.Damage : null;
            projectile.Damage = Scale(projectile.Damage, factor * NozzleFactor(ent, own, pellets));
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

    #region Saving an arm laser

    public sealed class SavedPart
    {
        public string Slot { get; set; } = string.Empty;
        public string Part { get; set; } = string.Empty;
        public bool Institute { get; set; }
        public SolderGrade Grade { get; set; } = SolderGrade.Good;
        public bool Plasma { get; set; }
    }

    /// <summary>Every part in both sides, or null if it isn't an arm laser.</summary>
    public List<SavedPart>? SaveParts(EntityUid arm)
    {
        if (!TryComp<EnergyWeaponComponent>(arm, out var comp) || !comp.Dual)
            return null;

        return new[] { false, true }.SelectMany(plasma => PartsOf(comp, plasma).Select(p => new SavedPart
        {
            Slot = p.Key.ToString(),
            Part = p.Value.Part,
            Institute = p.Value.Institute,
            Grade = p.Value.Grade,
            Plasma = plasma,
        })).ToList();
    }

    /// <summary>Puts saved parts back. Anything that no longer exists or no longer fits is left out.</summary>
    public void LoadParts(EntityUid arm, List<SavedPart> parts)
    {
        if (!TryComp<EnergyWeaponComponent>(arm, out var comp) || !comp.Dual)
            return;

        foreach (var saved in parts)
        {
            if (Prototypes.TryIndex<EnergyPartPrototype>(saved.Part, out var part) && part.Slot.ToString() == saved.Slot &&
                EnergyWeaponMath.FitsGun(part.Slot, saved.Plasma) && EnergyWeaponMath.FitsArm(part))
                SetPart((arm, comp), part.Slot, new FittedEnergyPart { Part = part.ID, Institute = saved.Institute, Grade = saved.Grade }, saved.Plasma);
        }
    }

    #endregion
}
