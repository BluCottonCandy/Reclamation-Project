using System.Linq;
using Content.Server._ReclamationProject.Magic;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chemistry.TileReactions;
using Content.Server.EntityEffects.Effects;
using Content.Server.Fluids.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Interaction;
using Content.Shared.Temperature;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Fire;

/// <summary>
/// #Reclamation Project - puddles of anything flammable (welding fuel, oil, alcohol...) catch fire.
/// - Any heat on the puddle's tile lights it: a lit lighter, match, welder or cigarette dropped or used on it,
///   someone burning standing in it, a lit campfire, magic fire, or burning gas.
/// - A burning puddle keeps a fire on its tile (it sets people in it alight), heats the air, burns its fuel away,
///   and spreads to any touching fuel puddles.
/// - A can, tank, bottle or anything else holding enough flammable chemicals that sits in a fire (a burning puddle
///   or magic fire) hisses for a moment, then explodes. More fuel, bigger boom.
/// - Water (a spray bottle, an extinguisher, a bucket) puts a burning puddle out once it is less than a quarter fuel,
///   and a puddle that watered down won't light.
/// "Flammable" = a reagent that sets people alight on touch or burns when spilled on a hot tile (the game's own
/// FlammableReaction / FlammableTileReaction), so new fuels work without a list, plus a few solvents and cooking
/// oils the game forgot to mark (<see cref="ExtraFuels"/>).
/// </summary>
public sealed class PuddleFireSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly AtmosphereSystem _atmos = default!;
    [Dependency] private readonly PuddleSystem _puddle = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly MagicFloorFireSystem _floorFire = default!;
    [Dependency] private readonly Content.Server.Explosion.EntitySystems.ExplosionSystem _explosion = default!;
    [Dependency] private readonly Content.Shared.Popups.SharedPopupSystem _popup = default!;

    /// <summary>A container needs at least this much fuel to explode.</summary>
    public static readonly FixedPoint2 MinBoomFuel = FixedPoint2.New(5);
    private static readonly TimeSpan CookOffTime = TimeSpan.FromSeconds(2);

    /// <summary>Less fuel than this in a puddle won't burn.</summary>
    public static readonly FixedPoint2 MinFuel = FixedPoint2.New(1);
    /// <summary>Fuel burned per second.</summary>
    private static readonly FixedPoint2 BurnRate = FixedPoint2.New(2);
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan BurnInterval = TimeSpan.FromSeconds(1);
    /// <summary>A puddle needs to be at least this much fuel to burn (watered down, it goes out).</summary>
    private const float MinFuelShare = 0.25f;

    /// <summary>Liquids that burn but the game doesn't mark as flammable (solvents and cooking oils).</summary>
    private static readonly string[] ExtraFuels =
        { "Acetone", "Benzene", "Turpentine", "Hydrogen", "Cornoil", "OilOlive", "OilGhee" };

    private HashSet<string>? _fuels;
    private TimeSpan _nextScan;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PuddleComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BurningPuddleComponent, ComponentShutdown>(OnBurningShutdown);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<ReagentPrototype>())
            _fuels = null;
    }

    /// <summary>True for reagents that burn.</summary>
    public bool IsFuel(string reagent)
    {
        if (_fuels == null)
        {
            _fuels = new HashSet<string>();
            foreach (var proto in _proto.EnumeratePrototypes<ReagentPrototype>())
            {
                var burns = proto.TileReactions.Any(r => r is FlammableTileReaction)
                            || proto.ReactiveEffects?.Values.Any(e => e.Effects.Any(x => x is FlammableReaction)) == true;
                if (burns)
                    _fuels.Add(proto.ID);
            }
            foreach (var extra in ExtraFuels)
            {
                if (_proto.HasIndex<ReagentPrototype>(extra))
                    _fuels.Add(extra);
            }
        }
        return _fuels.Contains(reagent);
    }

    /// <summary>How much fuel a puddle holds.</summary>
    public FixedPoint2 FuelIn(EntityUid uid, PuddleComponent? puddle = null)
    {
        if (!Resolve(uid, ref puddle, false)
            || !_solution.ResolveSolution(uid, puddle.SolutionName, ref puddle.Solution, out var solution))
            return FixedPoint2.Zero;
        var total = FixedPoint2.Zero;
        foreach (var (reagent, quantity) in solution.Contents)
        {
            if (IsFuel(reagent.Prototype))
                total += quantity;
        }
        // Watered down too far: it won't burn.
        if (solution.Volume > FixedPoint2.Zero && total.Float() < solution.Volume.Float() * MinFuelShare)
            return FixedPoint2.Zero;
        return total;
    }

    // When a puddle stops burning (burnt out, watered down, mopped up), its flame goes too.
    private void OnBurningShutdown(Entity<BurningPuddleComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Flame is { } flame && !TerminatingOrDeleted(flame))
            QueueDel(flame);
    }

    /// <summary>Lights a puddle if it has enough fuel. True if it is (now) burning.</summary>
    public bool TryIgnite(EntityUid puddle)
    {
        if (HasComp<BurningPuddleComponent>(puddle))
            return true;
        if (FuelIn(puddle) < MinFuel)
            return false;
        var burning = AddComp<BurningPuddleComponent>(puddle);
        burning.NextBurn = _timing.CurTime;
        return true;
    }

    /// <summary>True if a fire started at this spot would catch: a fuel puddle, or burnable gas.</summary>
    public bool CanIgniteAt(EntityCoordinates coords)
    {
        if (!TryTile(coords, out var gridUid, out var indices, out var tileRef))
            return false;
        if (_puddle.TryGetPuddle(tileRef, out var puddle) && FuelIn(puddle) >= MinFuel)
            return true;
        var air = _atmos.GetTileMixture(gridUid, null, indices);
        return air != null && (air.GetMoles(Gas.Plasma) > 0.1f || air.GetMoles(Gas.Tritium) > 0.1f);
    }

    /// <summary>Lights the fuel puddle and the gas on a tile. True if anything caught.</summary>
    public bool TryIgniteAt(EntityCoordinates coords, EntityUid? cause)
    {
        if (!TryTile(coords, out var gridUid, out var indices, out var tileRef))
            return false;
        var lit = _puddle.TryGetPuddle(tileRef, out var puddle) && TryIgnite(puddle);
        _atmos.HotspotExpose(gridUid, indices, 700f, 50f, cause, true);
        return lit || _atmos.IsHotspotActive(gridUid, indices);
    }

    private bool TryTile(EntityCoordinates coords, out EntityUid gridUid, out Vector2i indices, out TileRef tileRef)
    {
        gridUid = default;
        indices = default;
        tileRef = default;
        if (_transform.GetGrid(coords) is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return false;
        gridUid = grid;
        indices = _maps.TileIndicesFor(grid, gridComp, coords);
        return _maps.TryGetTileRef(grid, gridComp, indices, out tileRef) && !tileRef.Tile.IsEmpty;
    }

    private bool IsHot(EntityUid uid)
    {
        var ev = new IsHotEvent();
        RaiseLocalEvent(uid, ev);
        return ev.IsHot;
    }

    // Using a lit lighter, match, welder... on a puddle lights it.
    private void OnInteractUsing(Entity<PuddleComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !IsHot(args.Used))
            return;
        if (TryIgnite(ent))
            args.Handled = true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        // Collected first: burning spreads to other puddles, which adds to this list while we go.
        var due = new List<(EntityUid, BurningPuddleComponent, PuddleComponent, TransformComponent)>();
        var burning = EntityQueryEnumerator<BurningPuddleComponent, PuddleComponent, TransformComponent>();
        while (burning.MoveNext(out var uid, out var burn, out var puddle, out var xform))
        {
            if (now >= burn.NextBurn)
                due.Add((uid, burn, puddle, xform));
        }
        foreach (var (uid, burn, puddle, xform) in due)
        {
            if (TerminatingOrDeleted(uid))
                continue;
            burn.NextBurn = now + BurnInterval;
            Burn(uid, burn, puddle, xform, now);
        }

        if (now < _nextScan)
            return;
        _nextScan = now + ScanInterval;

        // Unlit fuel puddles catch from anything hot on their tile.
        var puddles = EntityQueryEnumerator<PuddleComponent, TransformComponent>();
        var toLight = new List<EntityUid>();
        while (puddles.MoveNext(out var uid, out var puddle, out var xform))
        {
            if (HasComp<BurningPuddleComponent>(uid) || FuelIn(uid, puddle) < MinFuel)
                continue;
            if (HeatOnTile(uid, xform))
                toLight.Add(uid);
        }
        foreach (var uid in toLight)
            TryIgnite(uid);

        // Fuel containers sitting in a fire start to cook off...
        var fires = new List<EntityCoordinates>();
        var burningNow = EntityQueryEnumerator<BurningPuddleComponent, TransformComponent>();
        while (burningNow.MoveNext(out _, out _, out var xform))
            fires.Add(xform.Coordinates);
        var auras = EntityQueryEnumerator<Content.Shared._ReclamationProject.Magic.MagicAuraComponent, MetaDataComponent, TransformComponent>();
        while (auras.MoveNext(out _, out _, out var meta, out var xform))
        {
            if (meta.EntityPrototype?.ID == MagicFloorFireSystem.FloorFire)
                fires.Add(xform.Coordinates);
        }
        foreach (var spot in fires)
        {
            foreach (var other in _lookup.GetEntitiesInRange(spot, 0.5f))
                TryStartCookOff(other, now);
        }

        // ...and go off.
        var cooking = EntityQueryEnumerator<CookingOffComponent>();
        var toBlow = new List<EntityUid>();
        while (cooking.MoveNext(out var uid, out var cook))
        {
            if (now >= cook.ExplodeAt)
                toBlow.Add(uid);
        }
        foreach (var uid in toBlow)
            Explode(uid);
    }

    /// <summary>How much fuel is in all of something's solutions.</summary>
    public FixedPoint2 FuelInContainer(EntityUid uid)
    {
        if (!TryComp<SolutionContainerManagerComponent>(uid, out var manager))
            return FixedPoint2.Zero;
        var total = FixedPoint2.Zero;
        foreach (var (_, soln) in _solution.EnumerateSolutions((uid, manager)))
        {
            total += FuelVolume(soln.Comp.Solution);
        }
        return total;
    }

    public FixedPoint2 FuelVolume(Solution solution)
    {
        var total = FixedPoint2.Zero;
        foreach (var (reagent, quantity) in solution.Contents)
        {
            if (IsFuel(reagent.Prototype))
                total += quantity;
        }
        return total;
    }

    private void TryStartCookOff(EntityUid uid, TimeSpan now)
    {
        // Not people (a drunk doesn't explode), not puddles, nothing already cooking, and never weapons or their
        // ammo (flamers, incinerators and their fuel canisters are built to hold fuel safely).
        if (HasComp<ExplosionProofFuelContainerComponent>(uid)
            || HasComp<PuddleComponent>(uid) || HasComp<CookingOffComponent>(uid)
            || HasComp<Content.Shared.Mobs.Components.MobStateComponent>(uid)
            || IsWeaponOrAmmo(uid)
            || FuelInContainer(uid) < MinBoomFuel)
            return;
        AddComp<CookingOffComponent>(uid).ExplodeAt = now + CookOffTime;
        _popup.PopupEntity(Loc.GetString("puddle-fire-cook-off", ("item", uid)), uid, Content.Shared.Popups.PopupType.MediumCaution);
    }

    /// <summary>A gun, or anything that feeds one (fuel canisters, magazines...): any "...AmmoProvider" component.</summary>
    private bool IsWeaponOrAmmo(EntityUid uid)
    {
        if (HasComp<Content.Shared.Weapons.Ranged.Components.GunComponent>(uid))
            return true;
        foreach (var comp in EntityManager.GetComponents(uid))
        {
            if (comp.GetType().Name.EndsWith("AmmoProviderComponent", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>Completes a floor-fire cook-off if the container still holds enough fuel.</summary>
    public void Explode(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;
        RemComp<CookingOffComponent>(uid);
        var fuel = FuelInContainer(uid);
        if (fuel >= MinBoomFuel)
            IgniteContainer(uid, fuel);
    }

    /// <summary>Fuel volume controls blast reach. Peak intensity is capped even for a full storage tank.</summary>
    public void IgniteContainer(EntityUid uid, FixedPoint2 fuel, bool delete = true, EntityUid? cause = null)
    {
        if (fuel <= 0 || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid)
            || HasComp<ExplosionProofFuelContainerComponent>(uid))
            return;

        if (TryComp<Content.Server.Explosion.Components.ExplosiveComponent>(uid, out var explosive))
        {
            if (explosive.Exploded)
                return;
            explosive.Exploded = !explosive.Repeatable;
        }

        _explosion.QueueExplosion(uid, "ReclamationFuelIgnition", MathF.Min(fuel.Float() * 0.6f, 80f),
            slope: 2f, maxTileIntensity: 6f, user: cause);
        if (delete)
            QueueDel(uid);
    }

    private bool HeatOnTile(EntityUid puddle, TransformComponent xform)
    {
        if (xform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var gridComp)
            && _atmos.IsHotspotActive(grid, _maps.TileIndicesFor(grid, gridComp, xform.Coordinates)))
            return true;
        foreach (var other in _lookup.GetEntitiesInRange(xform.Coordinates, 0.5f))
        {
            if (other == puddle)
                continue;
            if (MetaData(other).EntityPrototype?.ID == MagicFloorFireSystem.FloorFire)
                return true;
            if (TryComp<Content.Shared._Misfits.Campfire.CampfireComponent>(other, out var campfire) && campfire.Lit)
                return true;
            if (IsHot(other))
                return true;
        }
        return false;
    }

    private void Burn(EntityUid uid, BurningPuddleComponent burn, PuddleComponent puddle, TransformComponent xform, TimeSpan now)
    {
        if (!_solution.ResolveSolution(uid, puddle.SolutionName, ref puddle.Solution, out var solution)
            || puddle.Solution is not { } soln)
        {
            RemCompDeferred<BurningPuddleComponent>(uid);
            return;
        }

        var fuel = solution.Contents.Where(r => IsFuel(r.Reagent.Prototype)).ToList();
        var total = fuel.Aggregate(FixedPoint2.Zero, (sum, r) => sum + r.Quantity);
        if (total <= FixedPoint2.Zero || total.Float() < solution.Volume.Float() * MinFuelShare)
        {
            RemCompDeferred<BurningPuddleComponent>(uid); // burnt out, or watered down enough to go out
            return;
        }

        // Flames on the tile (they set people standing in them alight) and hot air above it. The flame is kept
        // alive while the fuel burns and dies a moment after it stops.
        var spot = _transform.GetMapCoordinates(uid, xform);
        if (burn.Flame is not { } flame || TerminatingOrDeleted(flame))
            burn.Flame = flame = Spawn(MagicFloorFireSystem.FloorFire, spot);
        EnsureComp<Robust.Shared.Spawners.TimedDespawnComponent>(flame).Lifetime = 2.5f;
        _floorFire.IgniteTile(spot);
        if (xform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var gridComp))
        {
            var indices = _maps.TileIndicesFor(grid, gridComp, xform.Coordinates);
            _atmos.HotspotExpose(grid, indices, 700f, 50f, uid, true);

            // After the first second, the fire runs into any touching fuel puddles.
            if (burn.Seconds >= 1)
            {
                foreach (var dir in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
                {
                    if (_maps.TryGetTileRef(grid, gridComp, indices + dir, out var next)
                        && _puddle.TryGetPuddle(next, out var neighbour))
                        TryIgnite(neighbour);
                }
            }
        }
        burn.Seconds++;

        // Burn the fuel away, each fuel in proportion to how much there is.
        var burnNow = FixedPoint2.Min(BurnRate, total);
        foreach (var (reagent, quantity) in fuel)
            _solution.RemoveReagent(soln, reagent, quantity * burnNow / total);
        if (total - burnNow < FixedPoint2.New(0.5))
            RemCompDeferred<BurningPuddleComponent>(uid);
    }
}
