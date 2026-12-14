using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class CryptidHitboxComponent : Component
{
    // Radius in tiles, including the furthest visible limbs across facing directions.
    [DataField(required: true)] public float Radius;
    public readonly Dictionary<EntityUid, TimeSpan> RepelledBy = new();
}

[RegisterComponent]
public sealed partial class ZetanAllyComponent : Component { }

public sealed class CryptidHitboxSystem : EntitySystem
{
    [Dependency] private readonly Content.Shared.NPC.Systems.NpcFactionSystem _factions = default!;

    public bool AreAllies(EntityUid attacker, EntityUid target)
    {
        if (attacker == target || !HasComp<CryptidHitboxComponent>(attacker) ||
            !HasComp<CryptidHitboxComponent>(target))
            return false;

        return (HasComp<ZetanAllyComponent>(attacker) && HasComp<ZetanAllyComponent>(target))
            || _factions.IsIgnored(attacker, target);
    }

    private void OnZetanInit(EntityUid uid, ZetanAllyComponent component, MapInitEvent args)
    {
        var others = AllEntityQuery<ZetanAllyComponent>();
        while (others.MoveNext(out var other, out _))
        {
            if (uid == other || TerminatingOrDeleted(other) || Transform(uid).MapID != Transform(other).MapID)
                continue;

            _factions.IgnoreEntities(uid, new[] { other });
            _factions.IgnoreEntities(other, new[] { uid });
        }
    }
    [Dependency] private readonly FixtureSystem _fixtures = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    private readonly HashSet<EntityUid> _pending = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZetanAllyComponent, MapInitEvent>(OnZetanInit);
        SubscribeLocalEvent<CryptidHitboxComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<CryptidHitboxComponent, MobStateChangedEvent>(OnStateChanged);
    }

    private void OnInit(EntityUid uid, CryptidHitboxComponent hitbox, MapInitEvent args)
    {
        if (!_mobs.IsDead(uid))
            AddHitbox(uid, hitbox);
    }

    private void AddHitbox(EntityUid uid, CryptidHitboxComponent hitbox)
    {
        // Projectiles require a hard fixture. No movement mask or mass, so the body
        // keeps its original clearance, inertia and collision response to walls.
        _fixtures.TryCreateFixture(uid, new PhysShapeCircle(hitbox.Radius),
            SharedMeleeWeaponSystem.CryptidFixture, density: 0f, hard: true,
            collisionLayer: (int) CollisionGroup.MobLayer, collisionMask: 0);
    }

    private void OnStateChanged(EntityUid uid, CryptidHitboxComponent hitbox, MobStateChangedEvent args)
    {
        // A projectile can change mob state during a physics callback.
        _pending.Add(uid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        foreach (var uid in _pending)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<CryptidHitboxComponent>(uid, out var hitbox))
                continue;
            if (_mobs.IsDead(uid))
                _fixtures.DestroyFixture(uid, SharedMeleeWeaponSystem.CryptidFixture);
            else
                AddHitbox(uid, hitbox);
        }
        _pending.Clear();
    }
}
