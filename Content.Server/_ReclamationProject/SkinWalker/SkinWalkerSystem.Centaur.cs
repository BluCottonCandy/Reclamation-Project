using Content.Shared._Misfits.Genetics.Abilities;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Nutrition.Components;
using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Systems;
using Content.Server.Polymorph.Systems;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Administration;
using Content.Shared.Body.Components;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Store;
using Content.Shared.Polymorph;
using Content.Shared.Store.Components;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.SkinWalker;

[RegisterComponent]
public sealed partial class SkinWalkerCentaurComponent : Component
{
    public EntityUid Original;
    public EntityUid? Feed;
    public TimeSpan NextRecovery;
    public EntityUid? ReturnAction;
    public EntityUid? Sting;
    public EntityUid? Blind;
    public EntityUid? Poison;
    public EntityUid? Regrow;
}

[RegisterComponent]
public sealed partial class CentaurTransitionComponent : Component
{
    public TimeSpan NextScream;
    public bool Forced;
    public int Remaining = 3;
}

public sealed partial class SkinWalkerSystem
{
    [Dependency] private readonly IAdminManager _cryptidAdmins = default!;

    private const int CellularLimit = 100;
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ScreamInterval = TimeSpan.FromSeconds(10);

    private void InitializeCentaur()
    {
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnCryptidVerbs);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerCentaurEvent>(OnEnterCentaur);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerCentaurEvent>(OnReturnCentaur);
        SubscribeLocalEvent<CentaurTransitionComponent, MobStateChangedEvent>(OnTransitionState);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, BeforeDamageChangedEvent>(OnCentaurDamage,
            after: new[] { typeof(HunterEquipmentSystem) });
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerStingEvent>(OnCentaurSting);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerPoisonStingEvent>(OnCentaurPoison);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerBlindingStingEvent>(OnCentaurBlind);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerRegrowEvent>(OnCentaurRegrow);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerRegrowCompleteEvent>(OnCentaurRegrown);
    }

    private bool CanGrantCryptid(EntityUid user) =>
        TryComp<ActorComponent>(user, out var actor) &&
        _cryptidAdmins.IsAdmin(actor.PlayerSession) &&
        _cryptidAdmins.HasAdminFlag(actor.PlayerSession, AdminFlags.Fun);

    private void OnCryptidVerbs(GetVerbsEvent<Verb> args)
    {
        var target = args.Target;
        var user = args.User;
        if (!TryComp<SkinWalkerPredatorComponent>(target, out var predator) || !CanGrantCryptid(user))
            return;

        var category = new VerbCategory("skin-walker-cryptid-category");
        if (predator.CentaurAction == null)
            args.Verbs.Add(new Verb
            {
                Category = category,
                Text = Loc.GetString("skin-walker-grant-centaur"),
                Act = () =>
                {
                    if (CanGrantCryptid(user) && TryComp<SkinWalkerPredatorComponent>(target, out var current))
                        GrantCentaur(target, current);
                }
            });

        if (!predator.GrantedShop && predator.Organ != null)
            args.Verbs.Add(new Verb
            {
                Category = category,
                Text = Loc.GetString("skin-walker-grant-shop"),
                Act = () =>
                {
                    if (CanGrantCryptid(user) && TryComp<SkinWalkerPredatorComponent>(target, out var current))
                        GrantShop(target, current);
                }
            });
    }

    internal void GrantCentaur(EntityUid uid, SkinWalkerPredatorComponent comp)
    {
        if (comp.CentaurAction == null &&
            _actions.AddAction(uid, ref comp.CentaurAction, "ActionSkinWalkerCentaur"))
            _popup.PopupEntity(Loc.GetString("skin-walker-granted"), uid, uid);
    }

    internal void GrantShop(EntityUid uid, SkinWalkerPredatorComponent comp)
    {
        if (comp.GrantedShop || comp.Organ is not { } organ ||
            !TryComp<StoreComponent>(organ, out var store) || store.AccountOwner != uid)
            return;

        // Limited-stock conditions exclude upgrades already bought with DNA. Evolution stays something they buy themselves.
        var listings = _store.GetAvailableListings(uid, organ, store)
            .Where(listing => listing.ProductEvent is not SkinWalkerBuyEvolutionEvent)
            .ToArray();
        if (listings.Length == 0)
            return;

        comp.GrantedShop = true;
        foreach (var listing in listings)
        {
            if (listing.ProductEvent != null && listing.RaiseProductEventOnUser)
                RaiseLocalEvent(uid, listing.ProductEvent);
            else if (listing.ProductEntity != null)
            {
                var item = Spawn(listing.ProductEntity, Transform(uid).Coordinates);
                EntityManager.System<SharedHandsSystem>().PickupOrDrop(uid, item);
            }
            else
                continue;

            listing.PurchaseAmount++;
        }

        _store.UpdateUserInterface(uid, organ, store);
        _popup.PopupEntity(Loc.GetString("skin-walker-granted-shop"), uid, uid);
    }

    private void OnEnterCentaur(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerCentaurEvent args)
    {
        if (ent.Comp.CentaurAction != null && !ent.Comp.Sleeping)
            BeginCentaurChange(ent.Owner, args);
    }

    private void OnReturnCentaur(Entity<SkinWalkerCentaurComponent> ent, ref SkinWalkerCentaurEvent args)
    {
        if (Cellular(ent.Owner) >= CellularLimit)
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-centaur-locked"), ent.Owner, ent.Owner);
            return;
        }

        if (ent.Comp.ReturnAction != null)
            BeginCentaurChange(ent.Owner, args);
    }

    private void BeginCentaurChange(EntityUid uid, SkinWalkerCentaurEvent args)
    {
        if (args.Handled || args.Performer != uid || !_mobs.IsAlive(uid) || HasComp<CentaurTransitionComponent>(uid))
            return;

        args.Handled = true;
        StartChange(uid);
    }

    private void StartChange(EntityUid uid)
    {
        AddComp<CentaurTransitionComponent>(uid).NextScream = _timing.CurTime + ScreamInterval;
        _popup.PopupEntity(Loc.GetString("skin-walker-centaur-start"), uid, uid);
    }

    private void OnTransitionState(Entity<CentaurTransitionComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead ||
            (args.NewMobState == MobState.Critical && !ent.Comp.Forced && Cellular(ent.Owner) < CellularLimit))
            RemCompDeferred<CentaurTransitionComponent>(ent.Owner);
    }

    private FixedPoint2 Cellular(EntityUid uid) =>
        TryComp<DamageableComponent>(uid, out var damage)
            ? damage.Damage.DamageDict.GetValueOrDefault("Cellular")
            : FixedPoint2.Zero;

    // Polymorph normally scales every damage type by maximum HP. Cellular damage
    // uses absolute units in both bodies, independently of their HP pools.
    private void SetCellular(EntityUid uid, FixedPoint2 value)
    {
        var damage = Comp<DamageableComponent>(uid);
        var updated = new DamageSpecifier(damage.Damage);
        updated.DamageDict["Cellular"] = value;
        _damage.SetDamage(uid, damage, updated);
    }

    private void CopyNeeds(EntityUid from, EntityUid to)
    {
        if (TryComp<HungerComponent>(from, out var food) && HasComp<HungerComponent>(to))
            _hunger.SetHunger(to, food.CurrentHunger);
        if (TryComp<ThirstComponent>(from, out var water) && TryComp<ThirstComponent>(to, out var dest))
            _thirst.SetThirst(to, dest, water.CurrentThirst);
    }

    internal void DropCloak(SkinWalkerPredatorComponent predator)
    {
        if (predator.ChameleonAction is { } action &&
            TryComp<ChameleonInvisibilityActionComponent>(action, out var cloak) && cloak.Active)
            EntityManager.System<ChameleonInvisibilityActionSystem>().Deactivate((action, cloak), recharge: true);
    }

    private void UpdateCentaur(TimeSpan now)
    {
        var walkers = EntityQueryEnumerator<SkinWalkerPredatorComponent, DamageableComponent>();
        while (walkers.MoveNext(out var walker, out var owner, out var damage))
        {
            if (damage.Damage.DamageDict.GetValueOrDefault("Cellular") < CellularLimit || _mobs.IsDead(walker))
                continue;

            // Cellular damage alone can put the original body into critical condition.
            DropCloak(owner);
            if (!HasComp<CentaurTransitionComponent>(walker))
                StartChange(walker);
            Comp<CentaurTransitionComponent>(walker).Forced = true;
        }

        var forms = EntityQueryEnumerator<SkinWalkerCentaurComponent>();
        while (forms.MoveNext(out var beast, out var form))
        {
            if (now < form.NextRecovery || _mobs.IsDead(beast))
                continue;

            form.NextRecovery = now + RecoveryInterval;
            var amount = Cellular(beast);
            if (amount <= 0)
                continue;

            SetCellular(beast, amount > 10 ? amount - 10 : FixedPoint2.Zero);
            if (amount >= CellularLimit && Cellular(beast) < CellularLimit)
                _popup.PopupEntity(Loc.GetString("skin-walker-centaur-ready"), beast, beast);
        }

        var query = EntityQueryEnumerator<CentaurTransitionComponent>();
        while (query.MoveNext(out var uid, out var change))
        {
            if (now < change.NextScream)
                continue;

            if (_mobs.IsDead(uid) || (!change.Forced && !_mobs.IsAlive(uid)) ||
                (!HasComp<SkinWalkerPredatorComponent>(uid) && !HasComp<SkinWalkerCentaurComponent>(uid)))
            {
                RemCompDeferred<CentaurTransitionComponent>(uid);
                continue;
            }

            EntityManager.System<ChatSystem>().TryEmoteWithChat(uid, "Scream",
                ignoreActionBlocker: true, forceEmote: true);
            change.NextScream += ScreamInterval;
            if (--change.Remaining > 0)
                continue;

            RemCompDeferred<CentaurTransitionComponent>(uid);
            var morph = EntityManager.System<PolymorphSystem>();
            if (HasComp<SkinWalkerCentaurComponent>(uid))
            {
                var remaining = Cellular(uid);
                if (remaining >= CellularLimit)
                    _popup.PopupEntity(Loc.GetString("skin-walker-centaur-locked"), uid, uid);
                else if (morph.Revert((uid, null)) is { } original)
                {
                    SetCellular(original, remaining);
                    CopyNeeds(uid, original);
                }
                else
                    _popup.PopupEntity(Loc.GetString("skin-walker-centaur-failed"), uid, uid);
                continue;
            }

            if (TryComp<SkinWalkerPredatorComponent>(uid, out var predator) &&
                !EnterCentaur(uid, predator, morph))
                _popup.PopupEntity(Loc.GetString("skin-walker-centaur-failed"), uid, uid);
        }
    }

    private bool EnterCentaur(EntityUid uid, SkinWalkerPredatorComponent predator, PolymorphSystem morph)
    {
        // Keep the original body, implants and purchases on the paused map. Only transfer
        // proportional damage and the abilities explicitly allowed in this form.
        if (morph.PolymorphEntity(uid, new PolymorphConfiguration
            {
                Entity = new EntProtoId("SkinWalkerCentaur"),
                Forced = true,
                TransferDamage = true,
                Inventory = PolymorphInventoryChange.None,
                RevertOnCrit = false,
                RevertOnDeath = true,
            }) is not { } centaur)
            return false;

        DropCloak(predator);
        var form = Comp<SkinWalkerCentaurComponent>(centaur);
        form.NextRecovery = _timing.CurTime + RecoveryInterval;
        SetCellular(centaur, Cellular(uid));
        CopyNeeds(uid, centaur);
        if (!predator.Evolved)
            _hunger.ScaleHungerDecay(centaur, 2f);
        form.Original = uid;
        Cells.FinishForm(uid, centaur);
        if (!_actions.AddAction(centaur, ref form.ReturnAction, "ActionSkinWalkerCentaur"))
        {
            morph.Revert((centaur, null));
            return false;
        }

        if (predator.FeedAction != null)
            _actions.AddAction(centaur, ref form.Feed, "ActionSkinWalkerFeed");
        if (predator.StingAction != null)
            _actions.AddAction(centaur, ref form.Sting, "ActionSkinWalkerSting");
        if (predator.PoisonStingAction != null)
            _actions.AddAction(centaur, ref form.Poison, "ActionSkinWalkerPoisonSting");
        if (predator.BlindingStingAction != null)
            _actions.AddAction(centaur, ref form.Blind, "ActionSkinWalkerBlindingSting");
        if (predator.RegrowAction != null)
            _actions.AddAction(centaur, ref form.Regrow, "ActionSkinWalkerCentaurRegrow");
        return true;
    }

    private void OnCentaurDamage(EntityUid uid, SkinWalkerCentaurComponent form, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled)
            return;

        var adjusted = new DamageSpecifier();
        foreach (var (kind, amount) in args.Damage.DamageDict)
        {
            if (amount > 0)
                adjusted.DamageDict[kind] = amount * 0.5f;
        }

        args.Damage = adjusted;
        args.Cancelled = !adjusted.AnyPositive();
    }

    private void OnCentaurSting(Entity<SkinWalkerCentaurComponent> ent, ref SkinWalkerStingEvent args)
    {
        TrySting(ent.Owner, ent.Comp.Sting, args, "SkinWalkerStingDose");
    }

    private void OnCentaurPoison(Entity<SkinWalkerCentaurComponent> ent, ref SkinWalkerPoisonStingEvent args)
    {
        TrySting(ent.Owner, ent.Comp.Poison, args, "SkinWalkerPoisonStingDose");
    }

    private void OnCentaurBlind(Entity<SkinWalkerCentaurComponent> ent, ref SkinWalkerBlindingStingEvent args)
    {
        BlindTarget(ent.Owner, ent.Comp.Blind, args);
    }

    private void OnCentaurRegrow(Entity<SkinWalkerCentaurComponent> ent, ref SkinWalkerRegrowEvent args)
    {
        BeginRegrow(ent.Owner, ent.Comp.Regrow, args);
    }

    private void OnCentaurRegrown(EntityUid uid, SkinWalkerCentaurComponent form, SkinWalkerRegrowCompleteEvent args)
    {
        if (args.Cancelled || args.Handled || args.Args.User != uid || form.Regrow == null ||
            !_mobs.IsAlive(uid) || !TryComp<BodyComponent>(form.Original, out var body))
            return;

        args.Handled = true;
        EntityManager.System<RejuvenateRegrowSystem>().Regrow((form.Original, body), limbsOnly: true);
        HealRegrownBody(uid);
        _popup.PopupEntity(Loc.GetString("skin-walker-centaur-regrown"), uid, uid);
    }
}
