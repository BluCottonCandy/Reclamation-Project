// #Reclamation Project - physical research points: use the disk in your hand to upload it to your Institute uplink.
using System.Linq;
using Content.Server.Popups;
using Content.Server.Stack;
using Content.Server.Store.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Store.Components;

namespace Content.Server._ReclamationProject.Institute.Uplink;

/// <summary>On research data disks: using one in hand uploads it to the user's own Institute uplink.</summary>
[RegisterComponent]
public sealed partial class InstituteResearchDataComponent : Component;

public sealed class InstituteResearchDataSystem : EntitySystem
{
    [Dependency] private readonly StoreSystem _store = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly Content.Server._Misfits.Currency.Systems.PersistentCurrencySystem _wallet = default!;
    [Dependency] private readonly Content.Server._ReclamationProject.Institute.Director.DirectorDisguiseSystem _disguise = default!;

    /// <summary>#Reclamation Project - the Director trades caps for research points (user, 2026-12-21).</summary>
    public const int CapsPerResearchPoint = 10;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteResearchDataComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<StackComponent, GetVerbsEvent<Verb>>(OnCapsVerbs);
    }

    private void OnUseInHand(Entity<InstituteResearchDataComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;

        if (FindUplink(args.User) is not { } uplink)
        {
            _popup.PopupEntity(Loc.GetString("institute-research-data-no-uplink"), args.User, args.User);
            return;
        }

        if (!_store.TryAddCurrency((ent.Owner, null), (uplink.Owner, uplink.Comp)))
            return;

        _store.UpdateUserInterface(null, uplink, uplink.Comp);
        _popup.PopupEntity(Loc.GetString("institute-research-data-uploaded"), args.User, args.User);
    }

    private void OnCapsVerbs(Entity<StackComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.StackTypeId != "Caps" ||
            !Content.Shared._ReclamationProject.Institute.Director.DirectorRace.Is(args.User, EntityManager) ||
            !_hands.IsHolding(args.User, ent.Owner, out _))
            return;

        var user = args.User;
        var points = _stacks.GetCount(ent.Owner, ent.Comp) / CapsPerResearchPoint;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("institute-trade-caps-verb", ("points", points), ("rate", CapsPerResearchPoint)),
            Disabled = points < 1,
            Message = points < 1 ? Loc.GetString("institute-trade-caps-too-few", ("rate", CapsPerResearchPoint)) : null,
            Act = () => TradeCaps(user, ent.Owner),
        });
    }

    /// <summary>
    /// The Director only: turn held caps into research points on their uplink, <see cref="CapsPerResearchPoint"/> caps
    /// each. Leftover caps stay in the stack. Returns the points added.
    /// </summary>
    public int TradeCaps(EntityUid user, EntityUid caps)
    {
        if (!Content.Shared._ReclamationProject.Institute.Director.DirectorRace.Is(user, EntityManager) ||
            !TryComp<StackComponent>(caps, out var stack) || stack.StackTypeId != "Caps" || !_hands.IsHolding(user, caps, out _))
            return 0;

        if (FindUplink(user) is not { } uplink)
        {
            _popup.PopupEntity(Loc.GetString("institute-research-data-no-uplink"), user, user);
            return 0;
        }

        var count = _stacks.GetCount(caps, stack);
        var points = count / CapsPerResearchPoint;
        if (points < 1)
            return 0;

        var currency = new Dictionary<string, FixedPoint2> { [InstituteUplinkSystem.Currency] = points };
        if (!_store.TryAddCurrency(currency, uplink.Owner, uplink.Comp))
            return 0;

        _stacks.SetCount(caps, count - points * CapsPerResearchPoint, stack);
        _store.UpdateUserInterface(null, uplink, uplink.Comp);
        _popup.PopupEntity(Loc.GetString("institute-trade-caps-done", ("caps", points * CapsPerResearchPoint), ("points", points)), user, user);
        return points;
    }

    /// <summary>Caps this person carries (hands, pockets, bags, wallet item) and caps in their saved wallet.</summary>
    public (int Carried, int Saved) CountCaps(EntityUid user)
    {
        return (CarriedCaps(user).Sum(c => _stacks.GetCount(c.Owner, c.Comp)), _wallet.GetCaps(user));
    }

    private List<Entity<StackComponent>> CarriedCaps(EntityUid user)
    {
        var found = new List<Entity<StackComponent>>();
        foreach (var item in _disguise.AllCarried(user))
        {
            if (TryComp<StackComponent>(item, out var stack) && stack.StackTypeId == "Caps" && !stack.Unlimited && !TerminatingOrDeleted(item))
                found.Add((item, stack));
        }
        return found;
    }

    /// <summary>
    /// The Director race only: trade up to <paramref name="caps"/> caps from the network window, carried ones first, then
    /// the saved wallet. Only whole points are traded. Returns the points added.
    /// </summary>
    public int TradeAnyCaps(EntityUid user, int caps)
    {
        if (caps < CapsPerResearchPoint ||
            !Content.Shared._ReclamationProject.Institute.Director.DirectorRace.Is(user, EntityManager) ||
            FindUplink(user) is not { } uplink)
            return 0;

        var (carried, saved) = CountCaps(user);
        // Subtracting avoids an overflow with a huge wallet.
        var usable = carried >= caps || saved >= caps - carried ? caps : carried + saved;
        var points = usable / CapsPerResearchPoint;
        if (points < 1)
            return 0;

        var left = points * CapsPerResearchPoint;
        var fromWallet = Math.Max(0, left - carried);
        if (fromWallet > 0 && !_wallet.TrySpendCaps(user, fromWallet))
            return 0;
        left -= fromWallet;
        foreach (var stack in CarriedCaps(user))
        {
            if (left <= 0)
                break;
            var count = _stacks.GetCount(stack.Owner, stack.Comp);
            var take = Math.Min(count, left);
            _stacks.SetCount(stack.Owner, count - take, stack.Comp);
            left -= take;
        }

        _store.TryAddCurrency(new Dictionary<string, FixedPoint2> { [InstituteUplinkSystem.Currency] = points }, uplink.Owner, uplink.Comp);
        _store.UpdateUserInterface(null, uplink, uplink.Comp);
        return points;
    }

    /// <summary>The Institute uplink implant in this body, if it has one.</summary>
    public Entity<StoreComponent>? FindUplink(EntityUid body)
    {
        if (!TryComp<ImplantedComponent>(body, out var implanted))
            return null;

        foreach (var implant in implanted.ImplantContainer.ContainedEntities)
        {
            if (HasComp<InstituteUplinkComponent>(implant) && TryComp<StoreComponent>(implant, out var store))
                return (implant, store);
        }

        return null;
    }
}
