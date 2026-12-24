// #Reclamation Project - the poison gland (user, 2026-12-22 and 2026-12-23). Injector users and the normal Shapeshifter have one.
// Poison that would hurt them goes in by itself, and they can move anything they swallowed into it. Then they spit it or shoot it.
// Injector users can also put chems straight in from a container, and theirs holds 600 (user, 2026-12-24).
// They also set how much a bone needle carries, up to 100.
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Server.Actions;
using Content.Server.Administration;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Server.Popups;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>What is in a gland. Poison is counted in points of damage, liquids in units. They share the same room.</summary>
public sealed class GlandStore
{
    public float Poison;
    /// <summary>How much fits. An injector user's gland holds more.</summary>
    public float Size = PoisonGlandSystem.Size;
    /// <summary>How much one bone needle carries. Injector users pick this.</summary>
    public float Dose = PoisonGlandSystem.NeedleCost;
    /// <summary>Not a real container on purpose: chems in here never react, whatever is mixed (user, 2026-12-24).</summary>
    public readonly Solution Liquid = new() { CanReact = false, Temperature = PoisonGlandSystem.BodyHeat };
    public float Total => Poison + Liquid.Volume.Float();
    public float Room => MathF.Max(0f, Size - Total);

    /// <summary>Everything in the gland is kept at body heat, so hot chems can't go off when they leave it either.</summary>
    public void Add(Solution liquid)
    {
        liquid.Temperature = PoisonGlandSystem.BodyHeat;
        Liquid.AddSolution(liquid, null);
        Liquid.Temperature = PoisonGlandSystem.BodyHeat;
    }
}

[RegisterComponent]
public sealed partial class PoisonGlandComponent : Component
{
    [ViewVariables] public GlandStore Store = new();

    /// <summary>A full gland lets the rest of the poison through. True for the Shapeshifter, false for the stronger injector.</summary>
    [ViewVariables] public bool Overflows;

    [ViewVariables] public readonly List<EntityUid> Actions = new();
}

/// <summary>Spit or a bone needle: its chems mix in whoever it hits, and not before.</summary>
[RegisterComponent]
public sealed partial class GlandShotComponent : Component;

public sealed class PoisonGlandSystem : EntitySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly GunSystem _guns = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly QuickDialogSystem _dialog = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SolutionContainerSystem _solutions = default!;

    public const float Size = 100f;
    public const float InjectorSize = 600f;
    public const float BodyHeat = 310.15f;
    public const float SpitCost = 40f;
    public const float NeedleCost = 20f;
    public const float NeedleMost = 100f;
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
        SubscribeLocalEvent<PoisonGlandComponent, GetVerbsEvent<InnateVerb>>(OnVerbs);
        SubscribeLocalEvent<PoisonGlandComponent, ChangelingSpitEvent>(OnSpit);
        SubscribeLocalEvent<PoisonGlandComponent, ChangelingNeedleEvent>(OnNeedle);
        SubscribeLocalEvent<PoisonGlandComponent, ChangelingNeedleDoseEvent>(OnDose);
        SubscribeLocalEvent<GlandShotComponent, ProjectileHitEvent>(OnShotHit);
    }

    /// <summary>Gives a body the gland and its buttons. The store can come from another body.</summary>
    public void Give(EntityUid uid, GlandStore? store = null, bool overflows = false)
    {
        var gland = EnsureComp<PoisonGlandComponent>(uid);
        gland.Overflows = overflows;
        if (store != null)
            gland.Store = store;
        if (gland.Actions.Count > 0)
            return;
        string[] buttons = overflows
            ? ["ActionChangelingCellsSpit", "ActionChangelingCellsNeedle", "ActionChangelingCellsFillGland"]
            : ["ActionChangelingCellsSpit", "ActionChangelingCellsNeedleInjector", "ActionChangelingCellsNeedleDose", "ActionChangelingCellsFillGlandInjector"];
        foreach (var prototype in buttons)
        {
            EntityUid? action = null;
            if (_actions.AddAction(uid, ref action, prototype) && action != null)
                gland.Actions.Add(action.Value);
        }
        ShowDose((uid, gland));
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

        // Injector users: whatever they hold goes in first. With nothing in their hand, it is what they drank.
        if (_hands.GetActiveItem(ent.Owner) is { } held && TryGetChems(ent, held, out _))
        {
            Pour(ent, held);
            return;
        }

        var moved = Fill(ent);
        if (moved <= 0)
        {
            _popup.PopupEntity(Loc.GetString(ent.Comp.Overflows ? "changeling-cells-gland-nothing" : "changeling-cells-gland-nothing-injector"), ent, ent);
            return;
        }
        Filled(ent, "changeling-cells-gland-filled", moved);
    }

    private void Filled(Entity<PoisonGlandComponent> ent, string message, FixedPoint2 moved)
    {
        var store = ent.Comp.Store;
        _audio.PlayEntity(FillSound, ent, ent);
        _popup.PopupEntity(Loc.GetString(message, ("amount", moved), ("total", (int) MathF.Round(store.Total)), ("max", (int) store.Size)), ent, ent);
    }

    private void OnVerbs(Entity<PoisonGlandComponent> ent, ref GetVerbsEvent<InnateVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.User != ent.Owner || !_mobs.IsAlive(ent) || !TryGetChems(ent, args.Target, out _))
            return;

        var target = args.Target;
        args.Verbs.Add(new InnateVerb
        {
            Text = Loc.GetString("changeling-cells-gland-verb"),
            Act = () => Pour(ent, target),
        });
    }

    /// <summary>Chems an injector user can put straight into the gland: an open container or a syringe with something in it.</summary>
    private bool TryGetChems(Entity<PoisonGlandComponent> ent, EntityUid from, [NotNullWhen(true)] out Entity<SolutionComponent>? chems)
    {
        chems = null;
        if (ent.Comp.Overflows || HasComp<MobStateComponent>(from) || _openable.IsClosed(from))
            return false;

        Solution? inside;
        if (TryComp<InjectorComponent>(from, out var syringe))
        {
            if (!_solutions.TryGetSolution(from, syringe.SolutionName, out chems, out inside))
                return false;
        }
        else if (!_solutions.TryGetDrainableSolution(from, out chems, out inside) && !_solutions.TryGetDrawableSolution(from, out chems, out inside))
            return false;
        return inside.Volume > 0;
    }

    /// <summary>Moves chems from a container straight into the gland, as much as fits. The rest stays in the container.</summary>
    public FixedPoint2 Pour(Entity<PoisonGlandComponent> ent, EntityUid from)
    {
        if (!_mobs.IsAlive(ent) || !TryGetChems(ent, from, out var chems))
            return FixedPoint2.Zero;
        if (ent.Comp.Store.Room <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-gland-full"), ent, ent);
            return FixedPoint2.Zero;
        }

        var taken = _solutions.SplitSolution(chems.Value, FixedPoint2.New(ent.Comp.Store.Room));
        var moved = taken.Volume;
        ent.Comp.Store.Add(taken);
        Filled(ent, "changeling-cells-gland-poured", moved);
        return moved;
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
            ent.Comp.Store.Add(taken);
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
            args.Handled = Shoot(ent, args.Target, "ChangelingBoneNeedle", ent.Comp.Overflows ? NeedleCost : ent.Comp.Store.Dose, 28f, NeedleSound);
    }

    private void OnDose(Entity<PoisonGlandComponent> ent, ref ChangelingNeedleDoseEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !TryComp<ActorComponent>(ent, out var actor))
            return;

        args.Handled = true;
        _dialog.OpenDialog(actor.PlayerSession, Loc.GetString("changeling-cells-dose-title"),
            Loc.GetString("changeling-cells-dose-prompt", ("min", (int) Least), ("max", (int) NeedleMost), ("now", (int) ent.Comp.Store.Dose)),
            (int amount) =>
            {
                if (TryComp<PoisonGlandComponent>(ent, out var gland))
                    SetDose((ent, gland), amount);
            });
    }

    /// <summary>How much each bone needle carries from now on. It stays set in every body.</summary>
    public void SetDose(Entity<PoisonGlandComponent> ent, float amount)
    {
        if (ent.Comp.Overflows)
            return;

        ent.Comp.Store.Dose = Math.Clamp(amount, Least, NeedleMost);
        ShowDose(ent);
        _popup.PopupEntity(Loc.GetString("changeling-cells-dose-set", ("amount", (int) ent.Comp.Store.Dose)), ent, ent);
    }

    /// <summary>The button itself says what it is set to.</summary>
    private void ShowDose(Entity<PoisonGlandComponent> ent)
    {
        foreach (var action in ent.Comp.Actions)
        {
            if (Prototype(action)?.ID == "ActionChangelingCellsNeedleInjector")
                _meta.SetEntityName(action, Loc.GetString("changeling-cells-dose-button", ("amount", (int) ent.Comp.Store.Dose)));
        }
    }

    /// <summary>The chems mix with each other as the shot hits (user, 2026-12-24). Then they go into the blood, as much as fits.</summary>
    private void OnShotHit(Entity<GlandShotComponent> shot, ref ProjectileHitEvent args)
    {
        if (!TryComp<BloodstreamComponent>(args.Target, out var blood) ||
            !_solutions.TryGetSolution(shot.Owner, ShotSolution, out var liquid) ||
            !_solutions.ResolveSolution(args.Target, blood.ChemicalSolutionName, ref blood.ChemicalSolution))
            return;

        liquid.Value.Comp.Solution.CanReact = true;
        _solutions.UpdateChemicals(liquid.Value);
        _solutions.AddSolution(blood.ChemicalSolution.Value, _solutions.SplitSolution(liquid.Value, liquid.Value.Comp.Solution.Volume));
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
            _solutions.TryAddSolution(inside.Value, liquid);
        }

        _guns.ShootProjectile(shot, direction, Vector2.Zero, ent, ent, speed);
        _audio.PlayPvs(sound, ent);
        _popup.PopupEntity(Loc.GetString("changeling-cells-gland-left", ("amount", (int) MathF.Round(store.Total)), ("max", (int) store.Size)), ent, ent);
        return true;
    }
}
