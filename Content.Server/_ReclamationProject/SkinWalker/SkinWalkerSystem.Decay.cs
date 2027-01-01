// #Reclamation Project - an advanced Shapeshifter's cells break down (user, 2026-12-30): 5 genetic damage every 15 seconds,
// as a headslug too, and only Hybernating heals it. A normal Shapeshifter and an injector user never get this.
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.Institute.Changeling;
using Content.Server.Polymorph.Components;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Organ;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.SkinWalker;

/// <summary>On whatever body an advanced Shapeshifter is in right now: their own, a slug, a borrowed one or a creature.</summary>
[RegisterComponent]
public sealed partial class GeneticDecayComponent : Component
{
    [ViewVariables] public TimeSpan NextHit;
    [ViewVariables] public bool Warned;

    /// <summary>Slugs and borrowed bodies only. Their own body has its own Hybernate.</summary>
    [ViewVariables] public EntityUid? HybernateAction;
    [ViewVariables] public bool Hybernating;
}

public sealed partial class SkinWalkerSystem
{
    public const int DecayDamage = 5;
    public static readonly TimeSpan DecayInterval = TimeSpan.FromSeconds(15);
    private const string Genetic = "Cellular";

    private readonly List<EntityUid> _decaying = new();
    private bool _dealingDecay;

    private void InitializeDecay()
    {
        SubscribeLocalEvent<GeneticDecayComponent, BeforeDamageChangedEvent>(OnDecayHealed,
            after: new[] { typeof(HunterEquipmentSystem) }); // the same order as this system's other two
        SubscribeLocalEvent<GeneticDecayComponent, SkinWalkerWakeEvent>(OnBorrowedHybernate);
        SubscribeLocalEvent<GeneticDecayComponent, MobStateChangedEvent>(OnDecayMobState);
    }

    /// <summary>An advanced Shapeshifter, in any body but the Centaur, which keeps its own rules.</summary>
    public bool Decays(EntityUid uid)
    {
        if (HasComp<SkinWalkerCentaurComponent>(uid))
            return false;
        if (TryComp<ChangelingCellsComponent>(uid, out var cells))
            return cells.State is { Shapeshifter: true, Evolved: true };
        if (TryComp<ChangelingSlugComponent>(uid, out var slug)) // a slug inside a head is part of that body
            return slug.State is { Shapeshifter: true, Evolved: true } && CompOrNull<OrganComponent>(uid)?.Body == null;
        if (TryComp<SkinWalkerPredatorComponent>(uid, out var predator))
            return predator.Evolved;
        return TryComp<PolymorphedEntityComponent>(uid, out var form) && form.Parent != uid && Decays(form.Parent);
    }

    public bool Hybernating(EntityUid uid) =>
        CompOrNull<SkinWalkerPredatorComponent>(uid)?.Sleeping == true || CompOrNull<GeneticDecayComponent>(uid)?.Hybernating == true;

    /// <summary>Once a second.</summary>
    private void UpdateDecay(TimeSpan now)
    {
        _decaying.Clear();
        var walkers = EntityQueryEnumerator<SkinWalkerPredatorComponent>();
        while (walkers.MoveNext(out var uid, out _))
            _decaying.Add(uid);
        var slugs = EntityQueryEnumerator<ChangelingSlugComponent>();
        while (slugs.MoveNext(out var uid, out _))
            _decaying.Add(uid);
        var borrowed = EntityQueryEnumerator<ChangelingCellsComponent>();
        while (borrowed.MoveNext(out var uid, out _))
            _decaying.Add(uid);
        var forms = EntityQueryEnumerator<PolymorphedEntityComponent>();
        while (forms.MoveNext(out var uid, out _))
            _decaying.Add(uid);

        foreach (var uid in _decaying)
        {
            if (!TerminatingOrDeleted(uid) && Decays(uid) && HasComp<DamageableComponent>(uid))
                Decay(uid, now);
        }

        // Left that body, or a surgeon cut the slug out.
        var old = EntityQueryEnumerator<GeneticDecayComponent>();
        while (old.MoveNext(out var uid, out var comp))
        {
            if (Decays(uid))
                continue;
            StopHybernating((uid, comp));
            _actions.RemoveAction(uid, comp.HybernateAction);
            RemCompDeferred<GeneticDecayComponent>(uid);
        }
    }

    private void Decay(EntityUid uid, TimeSpan now)
    {
        var comp = EnsureComp<GeneticDecayComponent>(uid);
        if (comp.NextHit == TimeSpan.Zero)
        {
            comp.NextHit = now + DecayInterval;
            if (HasComp<ChangelingSlugComponent>(uid) || HasComp<ChangelingCellsComponent>(uid))
                _actions.AddAction(uid, ref comp.HybernateAction, "ActionSkinWalkerWake");
        }

        if (comp.Hybernating)
            HybernateHeal(uid, Comp<DamageableComponent>(uid));

        // Not while they Hybernate, are dead, or have lost their connection.
        if (Hybernating(uid) || _mobs.IsDead(uid) ||
            TryComp<MindContainerComponent>(uid, out var mind) && mind.HasMind && !HasComp<ActorComponent>(uid))
        {
            comp.NextHit = now + DecayInterval;
            return;
        }
        if (now < comp.NextHit)
            return;
        comp.NextHit = now + DecayInterval;

        // A creature's damage is scaled to their own health when they change back, so it has to be scaled the other way here.
        FixedPoint2 amount = DecayDamage;
        if (TryComp<PolymorphedEntityComponent>(uid, out var form) && !HasComp<ChangelingCellsComponent>(uid) &&
            _thresholds.TryGetDeadThreshold(uid, out var mine) && _thresholds.TryGetDeadThreshold(form.Parent, out var theirs) && theirs.Value > 0)
            amount = DecayDamage * mine.Value.Float() / theirs.Value.Float();

        _dealingDecay = true;
        try
        {
            _damage.TryChangeDamage(uid, new DamageSpecifier { DamageDict = { [Genetic] = amount } }, ignoreResistances: true,
                interruptsDoAfters: false, canSever: false, doPartDamage: false);
        }
        finally
        {
            _dealingDecay = false;
        }

        if (comp.Warned)
            return;
        comp.Warned = true;
        _popup.PopupEntity(Loc.GetString("skin-walker-decay"), uid, uid, PopupType.MediumCaution);
    }

    private void HybernateHeal(EntityUid uid, DamageableComponent damage)
    {
        if (damage.TotalDamage <= 0)
            return;
        var healing = new DamageSpecifier();
        foreach (var (kind, amount) in damage.Damage.DamageDict)
        {
            if (amount > 0)
                healing.DamageDict[kind] = amount > 10 ? -10 : -amount;
        }
        _damage.TryChangeDamage(uid, healing, ignoreResistances: true, interruptsDoAfters: false, canSever: false, doPartDamage: false);
    }

    /// <summary>Medicine and spells heal everything else, just not the genetic damage.</summary>
    private void OnDecayHealed(Entity<GeneticDecayComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || Hybernating(ent) || args.Damage.DamageDict.GetValueOrDefault(Genetic) >= 0 || !Decays(ent))
            return;
        var rest = new DamageSpecifier(args.Damage);
        rest.DamageDict.Remove(Genetic);
        args.Damage = rest;
        args.Cancelled = rest.Empty;
    }

    // ---------------------------------------------------------------- Hybernate for a slug or a borrowed body

    private void OnBorrowedHybernate(Entity<GeneticDecayComponent> ent, ref SkinWalkerWakeEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || ent.Comp.HybernateAction == null || HasComp<SkinWalkerPredatorComponent>(ent))
            return;
        args.Handled = true;
        if (ent.Comp.Hybernating)
        {
            StopHybernating(ent);
            return;
        }
        if (_mobs.IsDead(ent) || !_mobs.IsCritical(ent) && Cellular(ent) <= 0)
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-awake-evolved"), ent, ent);
            return;
        }

        EnsureComp<SkinWalkerFeigningComponent>(ent);
        ent.Comp.Hybernating = true;
        if (HasComp<StandingStateComponent>(ent))
            EntityManager.System<StandingStateSystem>().Down(ent);
        EntityManager.System<ActionBlockerSystem>().UpdateCanMove(ent);
        EntityManager.System<SharedAppearanceSystem>().SetData(ent, MobStateVisuals.State, MobState.Dead);
        _popup.PopupEntity(Loc.GetString("skin-walker-sleep"), ent, ent);
    }

    private void StopHybernating(Entity<GeneticDecayComponent> ent)
    {
        if (!ent.Comp.Hybernating)
            return;
        ent.Comp.Hybernating = false;
        RemComp<SkinWalkerFeigningComponent>(ent);
        _thresholds.VerifyThresholds(ent);
        if (TryComp<MobStateComponent>(ent, out var state))
            EntityManager.System<SharedAppearanceSystem>().SetData(ent, MobStateVisuals.State, state.CurrentState);
        EntityManager.System<ActionBlockerSystem>().UpdateCanMove(ent);
        if (_mobs.IsAlive(ent) && HasComp<StandingStateComponent>(ent))
            EntityManager.System<StandingStateSystem>().Stand(ent);
    }

    private void OnDecayMobState(Entity<GeneticDecayComponent> ent, ref MobStateChangedEvent args)
    {
        if (!ent.Comp.Hybernating || args.NewMobState != MobState.Dead)
            return;
        ent.Comp.Hybernating = false;
        RemComp<SkinWalkerFeigningComponent>(ent);
    }

    /// <summary>Growing back or changing bodies doesn't get rid of it. Never enough to force the Centaur right away.</summary>
    private FixedPoint2 KeptDecay(EntityUid uid) =>
        Decays(uid) ? FixedPoint2.Min(Cellular(uid), CellularLimit - DecayDamage) : FixedPoint2.Zero;

    /// <summary>A slug brings its genetic damage along into the body it takes.</summary>
    internal void CarryDecay(EntityUid from, EntityUid to)
    {
        if (Decays(to) && HasComp<DamageableComponent>(to) && Cellular(from) is var amount && amount > 0)
            SetCellular(to, amount);
    }
}
