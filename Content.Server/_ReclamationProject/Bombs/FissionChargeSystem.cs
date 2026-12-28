// #Reclamation Project - the fission charge (user, 2026-12-27): four legs drill into the floor when it's armed, and a
// payload canister decides what it does - plain blast, fire, gas or radiation.
using System.Numerics;
using Content.Server.Defusable.Components;
using Content.Server.Explosion.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared.Administration.Logs;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Explosion.Components;
using Content.Shared.Explosion.Components.OnTrigger;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Bombs;

public sealed class FissionChargeSystem : EntitySystem
{
    /// <summary>Institute dispersal gas: it creeps under doors (user, 2026-12-27).</summary>
    public const string InstituteGas = "ReclamationInstituteSmoke";

    public const int GasSpread = 120;
    public const float GasDuration = 45f;
    public static readonly EntProtoId FalloutPatch = "ReclamationFissionFallout";

    /// <summary>How far apart the fallout patches are laid, in tiles, and the most a single charge will lay.</summary>
    public const float FalloutStep = 9f;
    public const int FalloutLimit = 60;

    /// <summary>The burning-hot ground a fallout charge leaves for its first minute (user, 2026-12-27).</summary>
    public static readonly EntProtoId HotGround = "ReclamationFissionHotGround";

    /// <summary>
    /// The fire payload sets the place alight, not just the people in it (user, 2026-12-27): every few tiles across
    /// the blast is lit, and atmos spreads the fire from there into everything that will burn.
    /// </summary>
    public const int FireStep = 3;
    public const float FireTemperature = 1500f;
    public const float FireVolume = 500f;

    /// <summary>The burning the fire payload leaves, and the flames you can see while it burns.</summary>
    public static readonly EntProtoId FireField = "ReclamationFissionFireField";
    public static readonly EntProtoId Flames = "ReclamationFissionFlames";
    /// <summary>Flames are spawned every this many fire steps, so every FireStep * FlameStep tiles.</summary>
    public const int FlameStep = 2;
    public const int FlameLimit = 80;
    public const float LockDelay = 1.1f;
    private static readonly SoundSpecifier GasSound = new SoundPathSpecifier("/Audio/Effects/Smoke-grenade.ogg");

    [Dependency] private readonly Content.Server.Atmos.EntitySystems.AtmosphereSystem _atmos = default!;
    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly ExplosionSystem _explosion = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPointLightSystem _light = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SmokeSystem _smoke = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<FissionChargeComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<FissionChargeComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<FissionChargeComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<FissionChargeComponent, ContainerIsInsertingAttemptEvent>(OnInsertAttempt);
        SubscribeLocalEvent<FissionChargeComponent, ContainerIsRemovingAttemptEvent>(OnRemoveAttempt);
        SubscribeLocalEvent<FissionChargeComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<FissionChargeComponent, Content.Server.Defusable.Systems.BombArmedEvent>(OnArmed);
        SubscribeLocalEvent<FissionChargeComponent, TriggerEvent>(OnTrigger);
    }

    /// <summary>Remembers how big its own blast is before any payload changes it.</summary>
    private void OnMapInit(Entity<FissionChargeComponent> ent, ref MapInitEvent args)
    {
        if (TryComp<ExplosiveComponent>(ent, out var boom))
        {
            ent.Comp.BaseType = boom.ExplosionType;
            ent.Comp.BaseTotal = boom.TotalIntensity;
            ent.Comp.BaseSlope = boom.IntensitySlope;
            ent.Comp.BaseMax = boom.MaxIntensity;
            ent.Comp.BaseTiles = Math.Max(1, (int) MathF.Round(Across(ent.Comp, boom.TotalIntensity)));
            ent.Comp.Tiles = ent.Comp.BaseTiles;
        }
        Refresh(ent);
    }

    /// <summary>How many tiles across a blast of this strength is.</summary>
    public float Across(FissionChargeComponent comp, float intensity)
        => _explosion.IntensityToRadius(intensity, comp.BaseSlope <= 0 ? 3f : comp.BaseSlope, comp.BaseMax <= 0 ? 400f : comp.BaseMax) * 2f;

    /// <summary>How strong a blast has to be to reach that many tiles across.</summary>
    public float Strength(FissionChargeComponent comp, int tiles)
        => _explosion.RadiusToIntensity(tiles / 2f, comp.BaseSlope <= 0 ? 3f : comp.BaseSlope, comp.BaseMax <= 0 ? 400f : comp.BaseMax);

    /// <summary>Turns the yield up or down, in tiles across. Only while it isn't counting down.</summary>
    public bool SetTiles(Entity<FissionChargeComponent> ent, int tiles)
    {
        // A dud has no dial, and nothing can be set while it is counting down.
        if (ent.Comp.MaxTiles <= 0 || IsLive(ent))
            return false;
        ent.Comp.Tiles = Math.Clamp(tiles, ent.Comp.MinTiles, ent.Comp.MaxTiles);
        Refresh(ent);
        return true;
    }

    /// <summary>What the blast will be once the payload has had its say, in tiles across.</summary>
    public float TilesNow(Entity<FissionChargeComponent> ent)
        => TryComp<ExplosiveComponent>(ent, out var boom) ? Across(ent.Comp, boom.TotalIntensity) : 0f;

    /// <summary>Looks at the canister in the slot and sets the charge up for it.</summary>
    public void Refresh(Entity<FissionChargeComponent> ent)
    {
        var fitted = ChargePayload.Blast;
        if (TryComp<ChargePayloadComponent>(_slots.GetItemOrNull(ent, ent.Comp.Slot), out var payload))
            fitted = payload.Kind;
        ent.Comp.Fitted = fitted;

        if (!TryComp<ExplosiveComponent>(ent, out var boom))
            return;

        // Whatever the dial says is what it does. A payload adds its effect on top (user, 2026-12-27).
        // A charge with no dial is a dud: it keeps its own harmless yield no matter what is fitted to it.
        var full = ent.Comp.MaxTiles <= 0 || ent.Comp.Tiles == ent.Comp.BaseTiles
            ? ent.Comp.BaseTotal
            : Strength(ent.Comp, ent.Comp.Tiles);
        switch (fitted)
        {
            case ChargePayload.Fire:
                // The same blast, and everything it reaches catches fire.
                Set(boom, "ReclamationFissionFire", full, ent.Comp.BaseSlope, ent.Comp.BaseMax);
                break;
            case ChargePayload.Radiation:
                Set(boom, "ReclamationFalloutBlast", full, ent.Comp.BaseSlope, ent.Comp.BaseMax);
                break;
            case ChargePayload.Gas:
                // No blast at all: it lets the canister out as one huge cloud.
                Set(boom, ent.Comp.BaseType, 0f, 1f, 0f);
                break;
            default:
                Set(boom, ent.Comp.BaseType, full, ent.Comp.BaseSlope, ent.Comp.BaseMax);
                break;
        }
        RemComp<ExplodeOnTriggerComponent>(ent);
        if (fitted != ChargePayload.Gas)
            EnsureComp<ExplodeOnTriggerComponent>(ent);
    }

    private static void Set(ExplosiveComponent boom, string type, float total, float slope, float max)
    {
        boom.ExplosionType = type;
        boom.TotalIntensity = total;
        boom.IntensitySlope = slope;
        boom.MaxIntensity = max;
    }

    private void OnInserted(Entity<FissionChargeComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == ent.Comp.Slot && !TerminatingOrDeleted(ent))
            Refresh(ent);
    }

    private void OnRemoved(Entity<FissionChargeComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == ent.Comp.Slot && !TerminatingOrDeleted(ent))
            Refresh(ent);
    }

    /// <summary>The payload can't be swapped once the thing is counting down.</summary>
    private void OnInsertAttempt(Entity<FissionChargeComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (args.Container.ID == ent.Comp.Slot && IsLive(ent))
            args.Cancel();
    }

    private void OnRemoveAttempt(Entity<FissionChargeComponent> ent, ref ContainerIsRemovingAttemptEvent args)
    {
        if (args.Container.ID == ent.Comp.Slot && IsLive(ent))
            args.Cancel();
    }

    public bool IsLive(EntityUid uid)
        => TryComp<DefusableComponent>(uid, out var bomb) && bomb is { Activated: true, Usable: true };

    private void OnExamine(Entity<FissionChargeComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;
        args.PushMarkup(Loc.GetString("fission-charge-examine-size", ("tiles", (int) MathF.Round(TilesNow(ent)))));
        args.PushMarkup(Loc.GetString("fission-charge-payload-" + ent.Comp.Fitted.ToString().ToLowerInvariant()));
        if (ent.Comp.Drilled)
            args.PushMarkup(Loc.GetString("fission-charge-examine-drilled"));
    }

    /// <summary>Armed on the floor: the legs go in and nobody is carrying it anywhere.</summary>
    private void OnArmed(Entity<FissionChargeComponent> ent, ref Content.Server.Defusable.Systems.BombArmedEvent args)
    {
        if (_containers.IsEntityInContainer(ent))
            return; // armed inside a box: it drills in when the box comes off

        ent.Comp.Drilled = true;
        ent.Comp.Locking = LockDelay * Scale(ent.Comp);
        _audio.PlayPvs(ent.Comp.DrillSound, ent);
        _popup.PopupEntity(Loc.GetString("fission-charge-drill"), ent, PopupType.LargeCaution);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<FissionChargeComponent>();
        while (query.MoveNext(out var uid, out var charge))
        {
            // The legs grinding in, then the clunk when they hit home.
            if (charge.Locking is { } left)
            {
                left -= frameTime;
                charge.Locking = left > 0f ? left : null;
                if (charge.Locking == null)
                    _audio.PlayPvs(charge.LockSound, uid);
            }

            if (!TryComp<ActiveTimerTriggerComponent>(uid, out var timer) || timer.TimeRemaining > charge.FlashFrom * Scale(charge))
            {
                Hot((uid, charge), false);
                continue;
            }

            // Last few seconds: it flashes red, and if it isn't on a silent timer it beeps fast.
            if (!charge.Panicking)
            {
                charge.Panicking = true;
                if (timer.BeepSound != null)
                {
                    timer.BeepSound = charge.PanicBeep;
                    timer.BeepInterval = charge.PanicBeepInterval;
                    timer.TimeUntilBeep = 0f;
                }
            }
            // Last few seconds: the core spins up, and that takes over from the beeping.
            if (!charge.Charging && timer.TimeRemaining <= charge.ChargeFrom)
            {
                charge.Charging = true;
                if (timer.BeepSound != null)
                {
                    _audio.PlayPvs(charge.ChargeSound, uid);
                    timer.BeepSound = null;
                }
            }

            Hot((uid, charge), (int) (timer.TimeRemaining / charge.FlashRate) % 2 == 0);
        }
    }

    /// <summary>How much bigger than built it is set to be.</summary>
    public static float Scale(FissionChargeComponent comp)
        => comp.BaseTiles <= 0 ? 1f : Math.Clamp((float) comp.Tiles / comp.BaseTiles, 0.5f, 3f);

    private void Hot(Entity<FissionChargeComponent> ent, bool on)
    {
        if (ent.Comp.Flashing == on)
            return;
        ent.Comp.Flashing = on;
        _appearance.SetData(ent, FissionChargeVisuals.Hot, on);
        if (TryComp<PointLightComponent>(ent, out var light))
            _light.SetColor(ent, on ? Color.FromHex("#FF4433") : Color.FromHex("#4FD8FF"), light);
    }

    private void OnTrigger(Entity<FissionChargeComponent> ent, ref TriggerEvent args)
    {
        var at = _transform.GetMapCoordinates(ent);
        switch (ent.Comp.Fitted)
        {
            case ChargePayload.Radiation:
                // The blast is the explosion prototype's job; this lays the hot ground it leaves behind, over the
                // whole footprint rather than a single spot in the middle (user, 2026-12-27).
                var patches = Fallout(ent, at);
                _log.Add(LogType.Explosion, LogImpact.Extreme,
                    $"{ToPrettyString(ent):bomb} left {patches} patches of fallout across {(int) MathF.Round(TilesNow(ent))} tiles at {at}");
                break;
            case ChargePayload.Fire:
                var lit = Burn(ent, at);
                _log.Add(LogType.Explosion, LogImpact.Extreme,
                    $"{ToPrettyString(ent):bomb} set {lit} tiles alight across {(int) MathF.Round(TilesNow(ent))} tiles at {at}");
                break;
            case ChargePayload.Gas:
                Gas(ent, at);
                args.Handled = true;
                QueueDel(ent.Owner);
                break;
        }
    }

    /// <summary>
    /// Sets the ground alight across the whole blast. Hotspots are laid every <see cref="FireStep"/> tiles and
    /// atmos carries the fire from each of them, so the whole area burns rather than only the people in it.
    /// </summary>
    private int Burn(Entity<FissionChargeComponent> ent, Robust.Shared.Map.MapCoordinates at)
    {
        var radius = MathF.Max(1f, TilesNow(ent) / 2f);
        if (!_map.TryFindGridAt(at, out var gridUid, out var grid))
            return 0;

        // Everything inside the blast burns while the fire lasts, whether or not the room has air to carry it.
        var field = Spawn(FireField, at);
        if (TryComp<BurningGroundComponent>(field, out var burning))
            burning.Radius = radius;

        var reach = (int) MathF.Ceiling(radius / FireStep);
        var lit = 0;
        var flames = 0;
        for (var i = -reach; i <= reach; i++)
        {
            for (var j = -reach; j <= reach; j++)
            {
                var offset = new Vector2(i * FireStep, j * FireStep);
                if (offset.Length() > radius)
                    continue;

                var coords = _map.MapToGrid(gridUid, new Robust.Shared.Map.MapCoordinates(at.Position + offset, at.MapId));
                if (!_map.TryGetTileRef(gridUid, grid, coords, out var tile) || tile.Tile.IsEmpty)
                    continue;

                // Real fire where the room has the air to carry it, so it spreads and eats what will burn.
                _atmos.HotspotExpose(gridUid, tile.GridIndices, FireTemperature, FireVolume, ent.Owner, true);
                lit++;

                // Flames you can see, spread thinner than the burning itself.
                if (flames < FlameLimit && i % FlameStep == 0 && j % FlameStep == 0)
                {
                    Spawn(Flames, coords.SnapToGrid());
                    flames++;
                }
            }
        }

        return lit;
    }

    /// <summary>
    /// Lays fallout across the whole blast, not just the middle. One patch every <see cref="FalloutStep"/> tiles
    /// covers the ground it reaches, and each patch's own falloff fills the gaps between them.
    /// </summary>
    private int Fallout(Entity<FissionChargeComponent> ent, Robust.Shared.Map.MapCoordinates at)
    {
        var radius = MathF.Max(1f, TilesNow(ent) / 2f);

        // The ground itself is still burning hot for the first minute: step on it and you catch fire.
        var hot = Spawn(HotGround, at);
        if (TryComp<BurningGroundComponent>(hot, out var hotGround))
            hotGround.Radius = radius;

        if (!_map.TryFindGridAt(at, out var gridUid, out var grid))
        {
            Spawn(FalloutPatch, at);
            return 1;
        }

        var reach = (int) MathF.Ceiling(radius / FalloutStep);
        var placed = 0;
        for (var i = -reach; i <= reach && placed < FalloutLimit; i++)
        {
            for (var j = -reach; j <= reach && placed < FalloutLimit; j++)
            {
                var offset = new Vector2(i * FalloutStep, j * FalloutStep);
                if (offset.Length() > radius)
                    continue;

                var coords = _map.MapToGrid(gridUid, new Robust.Shared.Map.MapCoordinates(at.Position + offset, at.MapId));
                if (!_map.TryGetTileRef(gridUid, grid, coords, out var tile) || tile.Tile.IsEmpty)
                    continue;

                Spawn(FalloutPatch, coords.SnapToGrid());
                placed++;
            }
        }

        // Nowhere on the grid took a patch (a charge sat on the very edge): at least poison the spot it stood on.
        if (placed == 0)
        {
            Spawn(FalloutPatch, at);
            placed = 1;
        }

        return placed;
    }

    private void Gas(Entity<FissionChargeComponent> ent, Robust.Shared.Map.MapCoordinates at)
    {
        if (_slots.GetItemOrNull(ent, ent.Comp.Slot) is not { } canister
            || !TryComp<ChargePayloadComponent>(canister, out var payload)
            || !_solutions.TryGetSolution(canister, payload.Solution, out var holder, out var solution)
            || solution.Volume <= 0
            || !_map.TryFindGridAt(at, out var gridUid, out var grid))
            return;

        var coords = _map.MapToGrid(gridUid, at);
        if (!_map.TryGetTileRef(gridUid, grid, coords, out var tile) || tile.Tile.IsEmpty)
            return;

        var cloud = Spawn(InstituteGas, coords.SnapToGrid());
        var spread = (int) (GasSpread * Scale(ent.Comp)); // turn the dial up and the cloud grows with it
        _smoke.StartSmoke(cloud, _solutions.SplitSolution(holder.Value, solution.Volume), GasDuration, spread);
        _audio.PlayPvs(GasSound, coords);
        _log.Add(LogType.Explosion, LogImpact.Extreme,
            $"{ToPrettyString(ent):bomb} let out {SharedSolutionContainerSystem.ToPrettyString(solution)} as a cloud at {at}");
    }
}
