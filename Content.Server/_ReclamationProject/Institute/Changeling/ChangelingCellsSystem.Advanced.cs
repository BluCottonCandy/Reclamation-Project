// #Reclamation Project - things only advanced changelings can buy, and the admin DNA injector (user, 2026-12-24).
using Content.Server.Administration.Logs;
using Content.Server.Polymorph.Components;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.Audio;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>Only an injector user, or a Shapeshifter who evolved, can see and buy this.</summary>
public sealed partial class AdvancedChangelingCondition : ListingCondition
{
    public override bool Condition(ListingConditionArgs args) => args.EntityManager.System<ChangelingCellsSystem>().IsAdvanced(args.Buyer);
}

/// <summary>Adds DNA to a changeling's shop, as often as you like.</summary>
[RegisterComponent]
public sealed partial class ChangelingDnaInjectorComponent : Component
{
    [DataField] public int Amount = 1000;
}

public sealed partial class ChangelingCellsSystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;

    private static readonly SoundSpecifier InjectSound = new SoundPathSpecifier("/Audio/Items/hypospray.ogg");

    private void InitializeAdvanced()
    {
        SubscribeLocalEvent<ChangelingDnaInjectorComponent, UseInHandEvent>(OnDnaSelf);
        SubscribeLocalEvent<ChangelingDnaInjectorComponent, AfterInteractEvent>(OnDnaOther);
    }

    private void OnDnaSelf(Entity<ChangelingDnaInjectorComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;
        InjectDna(ent, args.User, args.User);
    }

    private void OnDnaOther(Entity<ChangelingDnaInjectorComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;
        args.Handled = true;
        InjectDna(ent, args.User, target);
    }

    private void InjectDna(Entity<ChangelingDnaInjectorComponent> ent, EntityUid user, EntityUid target)
    {
        if (!AddDna(target, ent.Comp.Amount))
        {
            _popup.PopupEntity(Loc.GetString("changeling-dna-nothing"), target, user);
            return;
        }
        _audio.PlayPvs(InjectSound, target);
        _popup.PopupEntity(Loc.GetString("changeling-dna-added", ("amount", ent.Comp.Amount)), target, user);
        _adminLog.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(user):player} gave {ToPrettyString(target):target} {ent.Comp.Amount} changeling DNA");
    }

    /// <summary>Works on every kind of changeling: in their own body, a borrowed one, a creature's shape, or as a slug.</summary>
    public bool AddDna(EntityUid uid, int amount)
    {
        if (Wallet(uid) is { } wallet && TryComp<StoreComponent>(wallet, out var store))
            return _store.TryAddCurrency(new Dictionary<string, FixedPoint2> { [Dna] = amount }, wallet, store);
        if (TryComp<ChangelingSlugComponent>(uid, out var slug))
        {
            slug.State.Dna += amount;
            return true;
        }
        return TryComp<PolymorphedEntityComponent>(uid, out var form) && AddDna(form.Parent, amount);
    }
}
