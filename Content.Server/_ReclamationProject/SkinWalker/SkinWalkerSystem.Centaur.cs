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
    public int Remaining = 3;
}

public sealed partial class SkinWalkerSystem
{
    [Dependency] private readonly IAdminManager _cryptidAdmins = default!;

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

        // Limited-stock conditions exclude upgrades already bought with DNA.
        var listings = _store.GetAvailableListings(uid, organ, store).ToArray();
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
        if (ent.Comp.ReturnAction != null)
            BeginCentaurChange(ent.Owner, args);
    }

    private void BeginCentaurChange(EntityUid uid, SkinWalkerCentaurEvent args)
    {
        if (args.Handled || args.Performer != uid || !_mobs.IsAlive(uid) || HasComp<CentaurTransitionComponent>(uid))
            return;

        args.Handled = true;
        AddComp<CentaurTransitionComponent>(uid).NextScream = _timing.CurTime + ScreamInterval;
        _popup.PopupEntity(Loc.GetString("skin-walker-centaur-start"), uid, uid);
    }

    private void OnTransitionState(Entity<CentaurTransitionComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            RemCompDeferred<CentaurTransitionComponent>(ent.Owner);
    }

    private void UpdateCentaur(TimeSpan now)
    {
        var query = EntityQueryEnumerator<CentaurTransitionComponent>();
        while (query.MoveNext(out var uid, out var change))
        {
            if (now < change.NextScream)
                continue;

            if (!_mobs.IsAlive(uid) ||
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
                if (morph.Revert((uid, null)) == null)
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

        var form = Comp<SkinWalkerCentaurComponent>(centaur);
        form.Original = uid;
        if (!_actions.AddAction(centaur, ref form.ReturnAction, "ActionSkinWalkerCentaur"))
        {
            morph.Revert((centaur, null));
            return false;
        }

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
                adjusted.DamageDict[kind] = amount * 0.2f;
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
        _popup.PopupEntity(Loc.GetString("skin-walker-centaur-regrown"), uid, uid);
    }
}
