// #Reclamation Project - laser beams on the client.
using System.Numerics;
using Content.Shared._ReclamationProject.Weapons.Ranged;
using Content.Shared.Mech.Components;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using TimedDespawnComponent = Robust.Shared.Spawners.TimedDespawnComponent;

namespace Content.Client.Weapons.Ranged.Systems;

/// <summary>
/// Draws laser beams. Your own shots are drawn the moment you fire, from where you stand, without waiting for the server.
/// The splitting into lit pieces is ported from Wizard's Den (MIT).
/// </summary>
public sealed partial class GunSystem
{
    /// <summary>How long a drawn shot waits for the server's copy of it, which is then skipped.</summary>
    private static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(2);

    /// <summary>If a shooter is further than this from where the server says they fired, they were moved: don't follow.</summary>
    private const float MaxOriginShift = 2f;

    /// <summary>The engine can light about 128 of these with shadows. Past this, only every third piece is lit.</summary>
    private const int ManyLights = 80;

    private readonly Dictionary<EntityUid, Queue<TimeSpan>> _drawnShots = new();
    private readonly List<EntityUid> _beamLights = new();

    private void PredictBeams(EntityUid gunUid,
        GunComponent gun,
        HitscanPrototype hitscan,
        MapCoordinates from,
        Angle angle,
        EntityUid? user,
        ICommonSession? session)
    {
        // Only shots you asked for: the server sends the rest.
        if (session == null || session != _player.LocalSession || user is not { } shooter || !Timing.IsFirstTimePredicted)
            return;

        if (TryResolveGunHitscan(gunUid, out var resolved))
            hitscan = resolved;

        foreach (var beamAngle in GetBeamAngles(hitscan, angle))
        {
            var direction = beamAngle.ToVec();
            var distance = GetBeamLength(from, direction, hitscan, shooter, gun.Target);
            DrawBeam(from, from.Position + direction * distance, hitscan);
        }

        _drawnShots.GetOrNew(gunUid).Enqueue(Timing.RealTime + ConfirmTime);
    }

    private float GetBeamLength(MapCoordinates from, Vector2 direction, HitscanPrototype hitscan, EntityUid shooter, EntityUid? target)
    {
        var ignored = GetShotExtraIgnoredEntity(shooter);
        var results = Physics.IntersectRayWithPredicate(
            from.MapId,
            new CollisionRay(from.Position, direction, hitscan.CollisionMask),
            (Source: shooter, Extra: ignored),
            static (hit, state) => hit == state.Source || hit == state.Extra,
            hitscan.MaxLength,
            false).ToList();

        var ev = new HitScanAfterRayCastEvent(results);
        RaiseLocalEvent(shooter, ref ev);

        var inContainer = Containers.IsEntityOrParentInContainer(shooter);
        return ev.RayCastResults != null &&
               TryGetFirstValidHitscanResult(ev.RayCastResults, target, inContainer, out _, out var distance)
            ? distance
            : hitscan.MaxLength;
    }

    private void OnHitscan(HitscanEvent ev)
    {
        if (!ProtoManager.TryIndex(ev.Hitscan, out var hitscan))
            return;

        var gun = GetEntity(ev.Gun);
        var alreadyDrawn = IsLocalShooter(GetEntity(ev.Shooter)) && TakeDrawnShot(gun);

        foreach (var beam in ev.Beams)
        {
            // Reflections are decided by the server, so those are always drawn from its message.
            if (alreadyDrawn && !beam.Reflected)
                continue;

            var fromCoords = GetCoordinates(beam.From);
            var toCoords = GetCoordinates(beam.To);
            if (!fromCoords.IsValid(EntityManager) || !toCoords.IsValid(EntityManager))
                continue;

            var from = _xform.ToMapCoordinates(fromCoords);
            var to = _xform.ToMapCoordinates(toCoords);
            if (from.MapId == MapId.Nullspace || from.MapId != to.MapId)
                continue;

            DrawBeam(GetBeamOrigin(from, GetEntity(beam.Source), beam.Reflected ? null : gun), to.Position, hitscan);
        }
    }

    /// <summary>
    /// Starts the beam at the shooter as they appear on this screen, instead of where the server had them.
    /// </summary>
    private MapCoordinates GetBeamOrigin(MapCoordinates from, EntityUid source, EntityUid? gunUid)
    {
        if (!Exists(source))
            return from;

        var coords = Transform(source).Coordinates;
        if (!coords.IsValid(EntityManager))
            return from;

        if (TryComp<GunComponent>(gunUid, out var gun) && gun.ShootOffset != Vector2.Zero)
            coords = coords.Offset(gun.ShootOffset);

        var shown = _xform.ToMapCoordinates(coords);
        return shown.MapId == from.MapId && (shown.Position - from.Position).Length() <= MaxOriginShift ? shown : from;
    }

    private bool IsLocalShooter(EntityUid? shooter)
    {
        return _player.LocalEntity is { } local &&
               (shooter == local || TryComp<MechPilotComponent>(local, out var pilot) && pilot.Mech == shooter);
    }

    private bool TakeDrawnShot(EntityUid gun)
    {
        if (!_drawnShots.TryGetValue(gun, out var shots))
            return false;

        while (shots.TryPeek(out var expires) && expires < Timing.RealTime)
        {
            shots.Dequeue();
        }

        var drawn = shots.TryDequeue(out _);
        if (shots.Count == 0)
            _drawnShots.Remove(gun);

        return drawn;
    }

    private void DrawBeam(MapCoordinates from, Vector2 to, HitscanPrototype hitscan)
    {
        var line = to - from.Position;
        var distance = line.Length();
        var angle = distance > 0.001f ? line.ToAngle() : Angle.Zero;
        var direction = angle.ToVec();

        // Every piece hangs off the same grid (or the map), so a moving grid can't pull the beam apart.
        var anchor = GetShotEffectCoordinates(from).EntityId;
        var (_, anchorRotation, toAnchor) = _xform.GetWorldPositionRotationInvMatrix(anchor);

        _beamLights.RemoveAll(light => Deleted(light));

        var index = 0;
        foreach (var part in BeamParts.Split(distance))
        {
            var sprite = part.Kind switch
            {
                BeamParts.Kind.Muzzle => hitscan.MuzzleFlash,
                BeamParts.Kind.Travel => hitscan.TravelFlash,
                _ => hitscan.ImpactFlash,
            };

            var coords = new EntityCoordinates(anchor, Vector2.Transform(from.Position + direction * part.Center, toAnchor));
            var rotation = angle - anchorRotation;
            var lit = _beamLights.Count < ManyLights || index % 3 == 0;
            SpawnBeamPart(coords, part.Kind == BeamParts.Kind.Impact ? rotation.FlipPositive() : rotation, sprite, part.Length, hitscan, lit);
            index++;
        }
    }

    private void SpawnBeamPart(EntityCoordinates coords, Angle rotation, SpriteSpecifier? specifier, float length, HitscanPrototype hitscan, bool lit)
    {
        if (specifier is not SpriteSpecifier.Rsi rsi || Deleted(coords.EntityId))
            return;

        var ent = Spawn(HitscanProto, coords);
        _xform.SetLocalRotationNoLerp(ent, rotation);

        var sprite = Comp<SpriteComponent>(ent);
        sprite[EffectLayers.Unshaded].AutoAnimated = false;
        sprite.LayerSetSprite(EffectLayers.Unshaded, rsi);
        sprite.LayerSetState(EffectLayers.Unshaded, rsi.RsiState);
        sprite.Scale = new Vector2(length, hitscan.BeamWidth);
        sprite[EffectLayers.Unshaded].Visible = true;

        if (hitscan.TintColor is { } tint)
            sprite.LayerSetColor(EffectLayers.Unshaded, tint);

        if (hitscan.BeamDuration > 2f && TryComp<TimedDespawnComponent>(ent, out var despawn))
            despawn.Lifetime = hitscan.BeamDuration + 0.5f;

        if (lit && hitscan.LightColor is { } color)
        {
            var light = Lights.EnsureLight(ent);
            Lights.SetColor(ent, color, light);
            Lights.SetRadius(ent, hitscan.LightRadius, light);
            _beamLights.Add(ent);
        }

        var anim = new Animation
        {
            Length = TimeSpan.FromSeconds(hitscan.BeamDuration),
            AnimationTracks =
            {
                new AnimationTrackSpriteFlick
                {
                    LayerKey = EffectLayers.Unshaded,
                    KeyFrames =
                    {
                        new AnimationTrackSpriteFlick.KeyFrame(rsi.RsiState, 0f),
                    },
                },
            },
        };

        _animPlayer.Play(ent, anim, "hitscan-effect");
    }
}
