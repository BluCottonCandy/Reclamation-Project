// #Reclamation Project - the poison gland (user, 2026-12-22 and 2026-12-23). Injector users and the normal Shapeshifter have one.
// Poison that would hurt them goes in by itself, and they can move anything they swallowed into it. Then they spit it or shoot it.
using System.Numerics;
using Content.Server.Actions;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Chemistry.Components;
using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Server.Popups;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>What is in a gland. Poison is counted in points of damage, liquids in units. They share the same room.</summary>
public sealed class GlandStore
{
    public float Poison;
    public readonly Solution Liquid = new();
    public float Total => Poison + Liquid.Volume.Float();
    public float Room => MathF.Max(0f, PoisonGlandSystem.Size - Total);
}

[RegisterComponent]
public sealed partial class PoisonGlandComponent : Component
{
    [ViewVariables] public GlandStore Store = new();

    /// <summary>A full gland lets the rest of the poison through. True for the Shapeshifter, false for the stronger injector.</summary>
    [ViewVariables] public bool Overflows;

    [ViewVariables] public readonly List<EntityUid> Actions = new();
}

public sealed class PoisonGlandSystem : EntitySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly GunSystem _guns = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SolutionContainerSystem _solutions = default!;

    public const float Size = 100f;
    public const float SpitCost = 40f;
    public const float NeedleCost = 20f;
    private const float Least = 5f;
    private const string ShotSolution = "gland";

    private static readonly SoundSpecifier SpitSound = new SoundPathSpecifier("/Audio/Weapons/Xeno/alien_spitacid.ogg");
    private static readonly SoundSpecifier NeedleSound = new SoundPathSpecifier("/Audio/_ReclamationProject/Changeling/armblade1.ogg");
    private static readonly SoundSpecifier FillSound = new SoundPathSpecifier("/Audio/_ReclamationProject/Changeling/devour_suck.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PoisonGlandComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PoisonGlandComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
        SubscribeLocalEvent<PoisonGlandComponent, ChangelingFillGlandEvent>(OnFill);
        SubscribeLocalEvent<PoisonGlandComponent, ChangelingSpitEvent>(OnSpit);
        SubscribeLocalEvent<PoisonGlandComponent, ChangelingNeedleEvent>(OnNeedle);
    }

    /// <summary>Gives a body the gland and its three buttons. The store can come from another body.</summary>
    public void Give(EntityUid uid, GlandStore? store = null, bool overflows = false)
    {
        var gland = EnsureComp<PoisonGlandComponent>(uid);
        gland.Overflows = overflows;
        if (store != null)
            gland.Store = store;
        if (gland.Actions.Count > 0)
            return;
        foreach (var prototype in new[] { "ActionChangelingCellsSpit", "ActionChangelingCellsNeedle", "ActionChangelingCellsFillGland" })
        {
            EntityUid? action = null;
            if (_actions.AddAction(uid, ref action, prototype) && action != null)
                gland.Actions.Add(action.Value);
        }
    }

    private void OnShutdown(Entity<PoisonGlandComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
            return;
        foreach (var action in ent.Comp.Actions)
            _actions.RemoveAction(ent.Owner, action);
    }

    private void OnBeforeDamage(Entity<PoisonGlandComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || !args.Damage.DamageDict.TryGetValue("Poison", out var poison) || poison <= 0)
            return;

        var store = ent.Comp.Store;
        var room = store.Room;
        var taken = MathF.Min(room, poison.Float());
        var left = ent.Comp.Overflows ? poison - FixedPoint2.New(taken) : FixedPoint2.Zero;

        var damage = new DamageSpecifier(args.Damage);
        if (left > 0)
            damage.DamageDict["Poison"] = left;
        else
            damage.DamageDict.Remove("Poison");
        args.Damage = damage;

        store.Poison += taken;
        if (room > 0f && store.Room <= 0f)
            _popup.PopupEntity(Loc.GetString("changeling-cells-gland-full"), ent, ent);
    }

    private void OnFill(Entity<PoisonGlandComponent> ent, ref ChangelingFillGlandEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !_mobs.IsAlive(ent))
            return;
        args.Handled = true;

        if (ent.Comp.Store.Room <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-gland-full"), ent, ent);
            return;
        }

        var moved = Fill(ent);
        if (moved <= 0)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-gland-nothing"), ent, ent);
            return;
        }
        _audio.PlayEntity(FillSound, ent, ent);
        _popup.PopupEntity(Loc.GetString("changeling-cells-gland-filled", ("amount", moved), ("total", (int) ent.Comp.Store.Total), ("max", (int) Size)), ent, ent);
    }

    /// <summary>Moves whatever is still in the stomach into the gland, before the body takes it in.</summary>
    public FixedPoint2 Fill(Entity<PoisonGlandComponent> ent)
    {
        var moved = FixedPoint2.Zero;
        foreach (var (organ, _) in _body.GetBodyOrgans(ent.Owner))
        {
            if (!HasComp<StomachComponent>(organ) || !_solutions.TryGetSolution(organ, StomachSystem.DefaultSolutionName, out var stomach))
                continue;
            var taken = _solutions.SplitSolution(stomach.Value, FixedPoint2.New(ent.Comp.Store.Room));
            moved += taken.Volume;
            ent.Comp.Store.Liquid.AddSolution(taken, null);
        }
        return moved;
    }

    private void OnSpit(Entity<PoisonGlandComponent> ent, ref ChangelingSpitEvent args)
    {
        if (!args.Handled && args.Performer == ent.Owner)
            args.Handled = Shoot(ent, args.Target, "ChangelingPoisonSpit", SpitCost, 12f, SpitSound);
    }

    private void OnNeedle(Entity<PoisonGlandComponent> ent, ref ChangelingNeedleEvent args)
    {
        if (!args.Handled && args.Performer == ent.Owner)
            args.Handled = Shoot(ent, args.Target, "ChangelingBoneNeedle", NeedleCost, 28f, NeedleSound);
    }

    /// <summary>Stored poison is damage in the shot. Liquids go into the blood of whoever it hits. A mixed gland shoots a mix.</summary>
    private bool Shoot(Entity<PoisonGlandComponent> ent, EntityCoordinates target, string prototype, float most, float speed, SoundSpecifier sound)
    {
        var store = ent.Comp.Store;
        if (!_mobs.IsAlive(ent))
            return false;
        if (store.Total < Least)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-gland-empty"), ent, ent);
            return false;
        }

        var from = _transform.GetMapCoordinates(ent.Owner);
        var to = _transform.ToMapCoordinates(target);
        var direction = to.Position - from.Position;
        if (from.MapId != to.MapId || direction.LengthSquared() < 0.01f)
            return false;

        var share = MathF.Min(1f, most / store.Total);
        var poison = store.Poison * share;
        var liquid = store.Liquid.SplitSolution(store.Liquid.Volume * share);
        store.Poison -= poison;

        var shot = Spawn(prototype, from);
        if (poison > 0f)
        {
            var projectile = Comp<ProjectileComponent>(shot);
            projectile.Damage = new DamageSpecifier(projectile.Damage);
            projectile.Damage.DamageDict["Poison"] = poison;
        }
        if (liquid.Volume > 0 && _solutions.TryGetSolution(shot, ShotSolution, out var inside))
        {
            Comp<SolutionInjectOnProjectileHitComponent>(shot).TransferAmount = liquid.Volume;
            _solutions.TryAddSolution(inside.Value, liquid);
        }

        _guns.ShootProjectile(shot, direction, Vector2.Zero, ent, ent, speed);
        _audio.PlayPvs(sound, ent);
        _popup.PopupEntity(Loc.GetString("changeling-cells-gland-left", ("amount", (int) MathF.Round(store.Total)), ("max", (int) Size)), ent, ent);
        return true;
    }
}
