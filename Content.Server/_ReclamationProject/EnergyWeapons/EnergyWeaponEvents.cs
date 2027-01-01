// #Reclamation Project - energy weapon part events.
using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;

namespace Content.Server._ReclamationProject.EnergyWeapons;

/// <summary>Raised on the gun when its beam is about to hurt something, before any other bonuses.</summary>
[ByRefEvent]
public record struct GunHitscanDamageEvent(HitscanPrototype Hitscan, EntityUid Target, EntityUid? User, DamageSpecifier? Damage);

/// <summary>Raised on the gun where a beam lands. Beams added to the list are drawn for everyone.</summary>
[ByRefEvent]
public readonly record struct GunHitscanLandedEvent(
    EntityUid Gun,
    HitscanPrototype Hitscan,
    EntityUid Hit,
    EntityUid? User,
    MapCoordinates From,
    Vector2 Direction,
    float Distance,
    DamageSpecifier Damage,
    List<SharedGunSystem.HitscanBeam> Beams);
