// Last Resort: the body bursts and a slug crawls out. The slug takes a corpse, or a surgeon puts it in a head like a brain.
// The real body is never lost: it is put away whole, so Restore brings it back with every augment (user, 2026-12-22).
using System.Linq;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.FEV;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Hands.Systems;
using Content.Server.Humanoid;
using Content.Server.Inventory;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared._Shitmed.Body.Organ;
using Content.Shared.Atmos.Rotting;
using Content.Shared.Body.Events;
using Content.Shared.Body.Part;
using Content.Shared.Buckle;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingCellsSystem
{
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly ServerInventorySystem _inventory = default!;
    [Dependency] private readonly HandsSystem _hands = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;

    public const string Slug = "MobChangelingSlug";
    private static readonly SoundSpecifier GibSound = new SoundCollectionSpecifier("gib");
    private static readonly SoundSpecifier Infest = new SoundPathSpecifier(Sounds + "headslug_infest.ogg");
    private static readonly SoundSpecifier Recover = new SoundPathSpecifier(Sounds + "recovery1.ogg");

    private void InitializeBodies()
    {
        SubscribeLocalEvent<ChangelingCellsComponent, ChangelingLastResortEvent>(OnLastResort);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, ChangelingLastResortEvent>(OnShapeshifterLastResort);
        SubscribeLocalEvent<ChangelingCellsComponent, ShotAttemptedEvent>(OnGunAttempt);
        SubscribeLocalEvent<ChangelingCellsComponent, ChangelingRestoreEvent>(OnRestore);
        SubscribeLocalEvent<ChangelingCellsComponent, ChangelingRestoreDoAfterEvent>(OnRestored);
        SubscribeLocalEvent<ChangelingSlugComponent, MapInitEvent>(OnSlugInit);
        SubscribeLocalEvent<ChangelingSlugComponent, ChangelingTakeOverEvent>(OnTakeOver);
        SubscribeLocalEvent<ChangelingSlugComponent, ChangelingTakeOverDoAfterEvent>(OnTakenOver);
        SubscribeLocalEvent<ChangelingSlugComponent, OrganAddedToBodyEvent>(OnSlugInserted);
        SubscribeLocalEvent<ChangelingSlugComponent, OrganRemovedFromBodyEvent>(OnSlugRemoved);
    }

    // ---------------------------------------------------------------- Last Resort

    private void OnLastResort(Entity<ChangelingCellsComponent> ent, ref ChangelingLastResortEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;
        args.Handled = true;
        if (_mobs.IsDead(ent) && StrainKilled(ent))
            _popup.PopupEntity(Loc.GetString("changeling-cells-burst-dead"), ent, ent);
        else
            Burst(ent);
    }

    private void OnShapeshifterLastResort(Entity<SkinWalkerPredatorComponent> ent, ref ChangelingLastResortEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || HasComp<CentaurTransitionComponent>(ent))
            return;
        args.Handled = true;
        BurstShapeshifter(ent);
    }

    /// <summary>The Shapeshifter's Last Resort (user, 2026-12-23). It works after death too, unless the strain or a Hunter elixir did it (user, 2026-12-24).</summary>
    public EntityUid? BurstShapeshifter(Entity<SkinWalkerPredatorComponent> ent)
    {
        if (_mobs.IsDead(ent) && StrainKilled(ent))
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-burst-dead"), ent, ent);
            return null;
        }

        _shifters.DropCloak(ent.Comp);
        RemComp<SkinWalkerFeigningComponent>(ent);
        var state = new ChangelingState
        {
            Shapeshifter = true,
            Evolved = ent.Comp.Evolved,
            Gland = EnsureComp<PoisonGlandComponent>(ent).Store,
            Bought = EnsureComp<ChangelingAdaptationsComponent>(ent).Bought,
        };
        if (state.Evolved)
            (state.Faces, state.Forms) = (ent.Comp.Faces, ent.Comp.Forms); // their wheel works in a borrowed body too
        return Burst(ent, state);
    }

    /// <summary>The real body of a Shapeshifter who is a slug or in a borrowed body now. Null for everyone else.</summary>
    public EntityUid? AwayFrom(EntityUid uid)
    {
        var state = CompOrNull<ChangelingCellsComponent>(uid)?.State ?? CompOrNull<ChangelingSlugComponent>(uid)?.State;
        return state is { Shapeshifter: true } ? state.Original : null;
    }

    private void OnGunAttempt(Entity<ChangelingCellsComponent> ent, ref ShotAttemptedEvent args)
    {
        if (ent.Comp.State.Shapeshifter && TryComp<SkinWalkerPredatorComponent>(ent.Comp.State.Original, out var predator))
            _shifters.BlockGun(ent, predator, ref args);
    }

    public EntityUid Burst(Entity<ChangelingCellsComponent> ent)
    {
        SaveShop(ent);
        return Burst(ent, ent.Comp.State);
    }

    private EntityUid Burst(EntityUid body, ChangelingState state)
    {
        var at = _transform.GetMapCoordinates(body);
        var slug = Spawn(Slug, at);
        Comp<ChangelingSlugComponent>(slug).State = state;
        if (state.Weak)
        {
            EnsureComp<CryptidQuarryComponent>(slug);
        }
        else
        {
            _gland.Give(slug, state.Gland); // poison doesn't hurt an advanced changeling in any shape
            EnsureComp<EffortlessInvisibilityComponent>(slug);
        }
        if (_minds.TryGetMind(body, out var mindId, out var mind))
            _minds.TransferTo(mindId, slug, mind: mind);

        MeltCuffs(body);
        _buckle.TryUnbuckle(body, body, true);
        if (TryComp<PullableComponent>(body, out var pull) && pull.BeingPulled)
            _pulling.TryStopPull(body, pull);
        DropEverything(body);

        _audio.PlayPvs(GibSound, slug);
        _popup.PopupEntity(Loc.GetString("changeling-cells-burst", ("name", Name(body))), slug, PopupType.LargeCaution);

        if (state.Original is { } original && original != body && !TerminatingOrDeleted(original))
        {
            // A borrowed body really is destroyed. A slug living in its skull is the one that just left.
            foreach (var (organ, _) in _body.GetBodyOrgans(body).ToArray())
            {
                if (HasComp<ChangelingSlugComponent>(organ))
                    Del(organ);
            }
            RemComp<ChangelingCellsComponent>(body);
            _body.GibBody(body, true);
            return slug;
        }

        RememberLanguages(body, state);
        // Their own body is put away whole. What bursts is a copy of the outside.
        state.Original = body;
        var shell = Spawn("MobHuman", at);
        _humanoid.CloneAppearance(body, shell);
        _meta.SetEntityName(shell, Name(body));
        _morph.PutAway(body);
        _body.GibBody(shell, true);
        return slug;
    }

    private void DropEverything(EntityUid body)
    {
        if (_inventory.TryGetContainerSlotEnumerator(body, out var slots))
        {
            while (slots.MoveNext(out var slot))
                _inventory.TryUnequip(body, slot.ID, true, true);
        }
        foreach (var held in _hands.EnumerateHeld(body).ToArray())
            _hands.TryDrop(body, held, checkActionBlocker: false);
    }

    // ---------------------------------------------------------------- the slug

    private void OnSlugInit(Entity<ChangelingSlugComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.TakeOverAction, "ActionChangelingCellsTakeOver");
        _actions.AddAction(ent, ref ent.Comp.ChameleonAction, "ActionChangelingSlugChameleon");
    }

    public bool CanTakeOver(EntityUid slug, EntityUid corpse) =>
        !TerminatingOrDeleted(corpse) && _mobs.IsAlive(slug) && HasComp<MobStateComponent>(corpse) && _mobs.IsDead(corpse) &&
        TryComp<HumanoidAppearanceComponent>(corpse, out var look) && look.Species.Id == "Human" &&
        HasComp<BloodstreamComponent>(corpse) && !_shifters.Protected(corpse) &&
        !HasComp<SkinWalkerPredatorComponent>(corpse) && !HasComp<ChangelingCellsComponent>(corpse) &&
        _interaction.InRangeUnobstructed(slug, corpse, 1.5f);

    private void OnTakeOver(Entity<ChangelingSlugComponent> ent, ref ChangelingTakeOverEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;
        args.Handled = true;
        if (!CanTakeOver(ent, args.Target))
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-corpse-wrong"), ent, ent);
            return;
        }
        _popup.PopupEntity(Loc.GetString("changeling-cells-corpse-start", ("name", Name(args.Target))), args.Target, PopupType.LargeCaution);
        Stage(ent, args.Target, new ChangelingTakeOverDoAfterEvent(), 5);
    }

    private void OnTakenOver(Entity<ChangelingSlugComponent> ent, ref ChangelingTakeOverDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } corpse || !CanTakeOver(ent, corpse))
            return;
        args.Handled = true;
        TakeOver(ent, corpse);
    }

    public void TakeOver(Entity<ChangelingSlugComponent> ent, EntityUid corpse)
    {
        if (!GrowHead(corpse))
            return;
        if (!_body.GetBodyOrgans(corpse).Any(organ => HasComp<BrainComponent>(organ.Id)))
        {
            var head = _body.GetBodyChildrenOfType(corpse, BodyPartType.Head).First().Id;
            var brain = Spawn("OrganHumanBrain", Transform(corpse).Coordinates);
            if (!_body.InsertOrgan(head, brain, "brain"))
                Del(brain);
        }

        Revive(corpse);
        AddCells(corpse, ent.Comp.State);
        _shifters.CarryDecay(ent, corpse);
        if (_minds.TryGetMind(ent, out var mindId, out var mind))
            _minds.TransferTo(mindId, corpse, mind: mind);
        _audio.PlayPvs(Infest, corpse);
        _popup.PopupEntity(Loc.GetString("changeling-cells-corpse-done", ("name", Name(corpse))), corpse, PopupType.LargeCaution);
        QueueDel(ent);
    }

    private void OnSlugInserted(Entity<ChangelingSlugComponent> ent, ref OrganAddedToBodyEvent args)
    {
        // The surgery is still busy with the body. Finish on the next tick.
        _surgery.Add((ent, args.Body));
    }

    private void FinishSurgery()
    {
        if (_surgery.Count == 0)
            return;
        foreach (var (slug, host) in _surgery.ToArray())
        {
            if (TerminatingOrDeleted(host) || !TryComp<ChangelingSlugComponent>(slug, out var comp) || HasComp<ChangelingCellsComponent>(host) ||
                !_body.GetBodyOrgans(host).Any(organ => organ.Id == slug) || StrainKilled(slug))
                continue;
            Revive(host);
            AddCells(host, comp.State);
            _shifters.CarryDecay(slug, host);
            _audio.PlayPvs(Infest, host);
        }
        _surgery.Clear();
    }

    private void OnSlugRemoved(Entity<ChangelingSlugComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        // Cut out again: the brain system moves the player back into the slug, and what they know goes along.
        if (!TerminatingOrDeleted(ent) && !TerminatingOrDeleted(args.OldBody) && TryComp<ChangelingCellsComponent>(args.OldBody, out var cells))
            RemoveCells((args.OldBody, cells));
    }

    private void Revive(EntityUid body)
    {
        RemComp<DebrainedComponent>(body);
        RemComp<RottingComponent>(body);
        _shifters.HealRegrownBody(body);
        if (TryComp<MobThresholdsComponent>(body, out var thresholds))
        {
            var before = thresholds.AllowRevives;
            _thresholds.SetAllowRevives(body, true, thresholds);
            _thresholds.SetAllowRevives(body, before, thresholds);
        }
        if (_mobs.IsAlive(body))
            _standing.Stand(body);
    }

    // ---------------------------------------------------------------- back to their real body

    private void OnRestore(Entity<ChangelingCellsComponent> ent, ref ChangelingRestoreEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !_mobs.IsAlive(ent))
            return;
        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("changeling-cells-restore-start", ("name", Name(ent))), ent, PopupType.MediumCaution);
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, ent, TimeSpan.FromSeconds(10), new ChangelingRestoreDoAfterEvent(), ent)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = ent.Comp.State.Weak, // being hurt doesn't stop an injector user
        });
    }

    private void OnRestored(Entity<ChangelingCellsComponent> ent, ref ChangelingRestoreDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;
        args.Handled = true;
        Restore(ent);
    }

    /// <summary>The borrowed body turns back into their own, which still has every augment, implant and power it had.</summary>
    public bool Restore(Entity<ChangelingCellsComponent> ent)
    {
        var host = ent.Owner;
        var state = ent.Comp.State;
        if (state.Original is not { } original || original == host || TerminatingOrDeleted(original) ||
            !TryComp<ChangelingCellsComponent>(original, out var cells) && !state.Shapeshifter)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-restore-failed"), ent, ent);
            return false;
        }

        SaveShop(ent);
        MeltCuffs(host);
        _buckle.TryUnbuckle(host, host, true);
        _transform.SetCoordinates(original, Transform(host).Coordinates);
        _transform.AttachToGridOrMap(original);
        RemComp<ShapeshifterStrainDeathComponent>(original);
        Revive(original);

        _inventory.TransferEntityInventories(host, original);
        foreach (var held in _hands.EnumerateHeld(host).ToArray())
        {
            _hands.TryDrop(host, held, checkActionBlocker: false);
            _hands.TryPickupAnyHand(original, held, checkActionBlocker: false);
        }
        DropEverything(host);

        var before = Name(host);
        state.Original = null;
        state.Current = 0;
        if (cells != null)
        {
            cells.State = state;
            LoadShop((original, cells));
            Grant((original, cells));
        }
        else if (TryComp<SkinWalkerPredatorComponent>(original, out var predator))
        {
            predator.Sleeping = false;
            Adapt(original, state.Bought); // bought while they were away
        }
        if (_minds.TryGetMind(host, out var mindId, out var mind))
            _minds.TransferTo(mindId, original, mind: mind);

        _audio.PlayPvs(Recover, original);
        _popup.PopupEntity(Loc.GetString("changeling-cells-restored", ("before", before), ("after", Name(original))), original, PopupType.LargeCaution);
        Del(host);
        return true;
    }
}
