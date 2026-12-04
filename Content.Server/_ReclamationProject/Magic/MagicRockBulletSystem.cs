using System.Numerics;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - Rock Bullet. Each cast summons a heated rock that circles you (up to 4, 60 s each).
/// A left click in combat mode fires every stored rock at the mouse. It listens to the click itself (the light
/// attack request), so it works with empty hands, with a melee weapon, and even while the swing is on cooldown.
/// Rock damage is fixed (40 each): Empowered casts never add to it.
/// Orbiting Blades uses the same orbit: 3 blades circle you, and each left click throws one of them.
/// </summary>
public sealed class MagicRockBulletSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MagicSystem _magic = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly Content.Shared.CombatMode.SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly Content.Shared.Mobs.Systems.MobStateSystem _mobState = default!;
    [Dependency] private readonly Content.Shared.Throwing.ThrowingSystem _throwing = default!;

    private const float OrbitRadius = 0.7f;
    private const float OrbitSpeed = 2.5f; // radians per second
    private const float Spread = 0.12f;    // radians between rocks in a volley

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicSummonRockEvent>(OnSummon);
        // The client sends this on a left click in combat mode (melee only reaches ~1 tile, so it can't be used).
        SubscribeNetworkEvent<MagicFireRocksEvent>(OnFireRequest);
        SubscribeLocalEvent<MagicStoredRocksComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnSummon(MagicSummonRockEvent args)
    {
        if (args.Handled)
            return;

        var caster = args.Performer;
        var shot = args.Throw ?? args.Projectile;
        if (shot is not { } shotId)
            return;
        var stored = EnsureComp<MagicStoredRocksComponent>(caster);
        if (stored.Rocks.Count + args.Count > args.Max)
        {
            _magic.Notify(caster, Loc.GetString(args.Throw != null ? "magic-blades-full" : "magic-rocks-full", ("max", args.Max)));
            return;
        }

        if (!_magic.TryPayForSpell(args.Action, caster))
            return;
        args.Handled = true;

        for (var i = 0; i < args.Count; i++)
        {
            var rock = Spawn(args.Visual, Transform(caster).Coordinates);
            _transform.SetParent(rock, caster);
            stored.Rocks.Add(rock);
            stored.Expires.Add(_timing.CurTime + TimeSpan.FromSeconds(args.Lifetime));
            stored.Shots.Add(shotId);
            stored.Thrown.Add(args.Throw != null);
        }
        stored.Count = stored.Rocks.Count;
        Dirty(caster, stored);
        _magic.Notify(caster, args.Throw != null
            ? Loc.GetString("magic-blades-summoned", ("count", stored.Rocks.Count))
            : Loc.GetString("magic-rocks-summoned", ("count", stored.Rocks.Count), ("max", args.Max)));
    }

    /// <summary>Left click in combat mode: every stored rock flies at the clicked spot.</summary>
    private void OnFireRequest(MagicFireRocksEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } caster
            || !TryComp<MagicStoredRocksComponent>(caster, out var stored)
            || stored.Rocks.Count == 0
            || !_combat.IsInCombatMode(caster)
            || _mobState.IsIncapacitated(caster))
            return;

        var origin = _transform.GetMapCoordinates(caster);
        var aim = _transform.ToMapCoordinates(GetCoordinates(msg.Target));
        var facing = aim.MapId == origin.MapId && (aim.Position - origin.Position).LengthSquared() > 0.01f
            ? Vector2.Normalize(aim.Position - origin.Position)
            : _transform.GetWorldRotation(caster).ToWorldVec();
        var distance = aim.MapId == origin.MapId ? (aim.Position - origin.Position).Length() : 8f;
        Fire((caster, stored), facing, distance);
    }

    /// <summary>
    /// Every stored rock flies in <paramref name="facing"/> (a small fan when there are several). With no rocks
    /// circling, one blade is thrown instead.
    /// </summary>
    public void Fire(Entity<MagicStoredRocksComponent> ent, Vector2 facing, float distance = 8f)
    {
        var comp = ent.Comp;
        if (comp.Rocks.Count == 0)
            return;

        var caster = ent.Owner;
        var volley = new List<int>();
        for (var i = 0; i < comp.Rocks.Count; i++)
        {
            if (!comp.Thrown[i])
                volley.Add(i);
        }

        if (volley.Count > 0)
        {
            for (var n = 0; n < volley.Count; n++)
            {
                var i = volley[n];
                var angle = (n - (volley.Count - 1) / 2f) * Spread;
                var dir = new Angle(angle).RotateVec(facing);
                var shot = Spawn(comp.Shots[i], Transform(caster).Coordinates);
                if (TryComp<MagicOnHitComponent>(shot, out var onHit))
                {
                    // Fixed strength: an Empowered cast never makes the rocks hit harder.
                    onHit.Caster = caster;
                    onHit.Power = 1f;
                }
                _gun.ShootProjectile(shot, dir, Vector2.Zero, caster, caster, 25f);
            }
            for (var n = volley.Count - 1; n >= 0; n--)
                RemoveEntry(comp, volley[n]);
        }
        else
        {
            // Orbiting Blades: one blade per click, thrown like a throwing knife. It vanishes once it lands.
            var blade = Spawn(comp.Shots[0], Transform(caster).Coordinates);
            var conjured = EnsureComp<MagicConjuredComponent>(blade);
            conjured.VanishOnDrop = true;
            conjured.VanishAt = _timing.CurTime + TimeSpan.FromSeconds(0.2);
            _throwing.TryThrow(blade, facing * Math.Clamp(distance, 1f, 10f), 12f, caster, recoil: false);
            RemoveEntry(comp, 0);
        }

        comp.Count = comp.Rocks.Count;
        Dirty(ent);
    }

    private void RemoveEntry(MagicStoredRocksComponent comp, int i)
    {
        QueueDel(comp.Rocks[i]);
        comp.Rocks.RemoveAt(i);
        comp.Expires.RemoveAt(i);
        comp.Shots.RemoveAt(i);
        comp.Thrown.RemoveAt(i);
    }

    private void OnShutdown(Entity<MagicStoredRocksComponent> ent, ref ComponentShutdown args)
    {
        foreach (var rock in ent.Comp.Rocks)
            QueueDel(rock);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MagicStoredRocksComponent>();
        while (query.MoveNext(out var uid, out var stored))
        {
            if (stored.Rocks.Count == 0)
                continue;

            // Rocks that ran out of time crumble.
            for (var i = stored.Rocks.Count - 1; i >= 0; i--)
            {
                if (stored.Expires[i] > now && !Deleted(stored.Rocks[i]))
                    continue;
                var blade = stored.Thrown[i];
                RemoveEntry(stored, i);
                _magic.Notify(uid, Loc.GetString(blade ? "magic-blades-fade" : "magic-rocks-crumble"));
                stored.Count = stored.Rocks.Count;
                Dirty(uid, stored);
            }

            // The rest circle the caster.
            stored.Angle += OrbitSpeed * frameTime;
            for (var i = 0; i < stored.Rocks.Count; i++)
            {
                var a = stored.Angle + MathF.Tau * i / stored.Rocks.Count;
                _transform.SetLocalPosition(stored.Rocks[i], new Vector2(MathF.Cos(a), MathF.Sin(a)) * OrbitRadius);
            }
        }
    }
}
