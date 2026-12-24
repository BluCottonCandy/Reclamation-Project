// #Reclamation Project - Institute technology that outsiders can't make sense of (user, 2026-12-21).
// Who knows it: the Institute races (Gen 3 Synth, Courser, Institute Human, Augmented Human, Director) and anyone in
// the Institute faction (every Institute job puts you in it). Everyone else:
//   - sees "???" as its name (examine, right-click menu, popups); examining says only "You have no idea what this is.";
//   - gets that line when they pick it up;
//   - can't shoot it, swing it, use it in hand, use it on things, activate it or wear it;
//   - can open a tablet or the computer, but gets pages of Technospeak instead of the real window, and never the PIN
//     prompt (user, 2026-12-24); other windows (field ID) don't open at all;
//   - sees "???" and no readout on it in their hands and bags, and gets no buttons from holding it (user, 2026-12-24);
//   - can't take anything out of it or put anything in, disguised or not: ID, pen, cartridge, cell (user, 2026-12-24).
// Chameleon gear: while it's disguised as something else, outsiders see the disguise (name, look, description) and get
// no warning on pickup, but trying to use or wear it says it's beyond them. They can't open its chameleon menu, so
// they can never turn it back. Not disguised = "???" like the rest.
using Content.Shared.Clothing.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory.Events;
using Content.Shared.NPC.Components;
using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._ReclamationProject.Institute.Tech;

/// <summary>The Technospeak screen outsiders get. Only things with a screen have it in their prototype.</summary>
[Serializable, NetSerializable]
public enum InstituteUnreadableUiKey : byte
{
    Key,
}

public sealed class InstituteTechSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public static readonly HashSet<string> InstituteRaces = new() { "Gen3Synth", "Courser", "InstituteHuman", "AugmentedHuman", "Director" };
    public static readonly HashSet<string> InstituteFactions = new() { "Institute", "InstituteSynth" };

    public const string UnknownText = "institute-tech-unknown";
    public const string BeyondText = "institute-tech-beyond";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteTechComponent, GotEquippedHandEvent>(OnPickedUp);
        SubscribeLocalEvent<InstituteTechComponent, BeingEquippedAttemptEvent>(OnEquipAttempt);
        SubscribeLocalEvent<InstituteTechComponent, ShotAttemptedEvent>(OnShotAttempt);
        SubscribeLocalEvent<InstituteTechComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<InstituteTechComponent, ItemSlotEjectAttemptEvent>(OnEjectAttempt);
        SubscribeLocalEvent<InstituteTechComponent, ItemSlotInsertAttemptEvent>(OnInsertAttempt);
        SubscribeLocalEvent<HandsComponent, UseAttemptEvent>(OnUseAttempt);
        SubscribeLocalEvent<HandsComponent, AttackAttemptEvent>(OnAttackAttempt);
    }

    /// <summary>Does this person understand Institute technology.</summary>
    public static bool KnowsTech(EntityUid user, IEntityManager entMan)
    {
        if (entMan.TryGetComponent<HumanoidAppearanceComponent>(user, out var humanoid) && InstituteRaces.Contains(humanoid.Species.Id))
            return true;
        // Players' games aren't told about factions, only about this.
        return InInstituteFaction(user, entMan) || IoCManager.Resolve<INetManager>().IsClient && entMan.HasComponent<InstituteTechKnowledgeComponent>(user);
    }

    public static bool InInstituteFaction(EntityUid user, IEntityManager entMan)
    {
        if (entMan.TryGetComponent<NpcFactionMemberComponent>(user, out var faction))
        {
            foreach (var f in faction.Factions)
            {
                if (InstituteFactions.Contains(f.Id))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Chameleon gear currently made to look like some other item.</summary>
    public static bool IsDisguised(EntityUid item, IEntityManager entMan)
    {
        if (!entMan.TryGetComponent<ChameleonClothingComponent>(item, out var chameleon) || chameleon.Default is not { } shown)
            return false;
        var own = entMan.GetComponentOrNull<MetaDataComponent>(item)?.EntityPrototype?.ID;
        if (own == null || shown.Id == own)
            return false;

        // Looking like another piece of Institute tech hides nothing. Every tablet starts out looking like the scientist's.
        return !IoCManager.Resolve<IPrototypeManager>().TryIndex<EntityPrototype>(shown.Id, out var look) || !look.Components.ContainsKey("InstituteTech");
    }

    /// <summary>Show this person "???" for this item: Institute tech, they don't know it, and it isn't disguised.</summary>
    public static bool HiddenFrom(EntityUid item, EntityUid viewer, IEntityManager entMan)
    {
        return entMan.HasComponent<InstituteTechComponent>(item) && !KnowsTech(viewer, entMan) && !IsDisguised(item, entMan);
    }

    public bool KnowsTech(EntityUid user) => KnowsTech(user, EntityManager);

    /// <summary>Is this Institute tech that this person can't make sense of (disguised or not).</summary>
    public bool IsUnknownTo(EntityUid item, EntityUid user) => HasComp<InstituteTechComponent>(item) && !KnowsTech(user);

    /// <summary>Tells an outsider this is beyond them. True if they were turned away.</summary>
    public bool TurnAway(EntityUid item, EntityUid user)
    {
        if (!IsUnknownTo(item, user))
            return false;
        Baffled(user, item);
        return true;
    }

    /// <summary>
    /// Opens (or closes) the Technospeak screen for an outsider. False if this isn't something with a screen, or if it's
    /// disguised: a dog tag that opens a screen would give itself away.
    /// </summary>
    public bool TryShowUnreadable(EntityUid item, EntityUid user)
    {
        if (!HiddenFrom(item, user, EntityManager) || !_ui.HasUi(item, InstituteUnreadableUiKey.Key))
            return false;
        _ui.TryToggleUi(item, InstituteUnreadableUiKey.Key, user);
        return true;
    }

    private string Message(EntityUid item) => IsDisguised(item, EntityManager) ? BeyondText : UnknownText;

    private void Baffled(EntityUid user, EntityUid item)
    {
        // Once, on the client that predicted it or on the server: not twice.
        if (_net.IsClient && !_timing.IsFirstTimePredicted)
            return;
        _popup.PopupClient(Loc.GetString(Message(item)), user, user);
    }

    private void OnPickedUp(Entity<InstituteTechComponent> ent, ref GotEquippedHandEvent args)
    {
        // A disguised piece looks like the ordinary thing, so picking it up tells you nothing.
        if (!KnowsTech(args.User) && !IsDisguised(ent, EntityManager))
            Baffled(args.User, ent);
    }

    private void OnEquipAttempt(Entity<InstituteTechComponent> ent, ref BeingEquippedAttemptEvent args)
    {
        if (KnowsTech(args.EquipTarget))
            return;
        args.Reason = Message(ent);
        args.Cancel();
    }

    private void OnShotAttempt(Entity<InstituteTechComponent> ent, ref ShotAttemptedEvent args)
    {
        if (KnowsTech(args.User))
            return;
        Baffled(args.User, ent);
        args.Cancel();
    }

    // The right-click menu and worn items skip the "use in hand" check, so the window has its own.
    private void OnOpenAttempt(Entity<InstituteTechComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || KnowsTech(args.User))
            return;
        args.Cancel();
        if (!TryShowUnreadable(ent, args.User))
            Baffled(args.User, ent);
    }

    // Both are also raised on the item in the slot. Only the thing that has the slot matters here, so Institute tech
    // still comes out of an ordinary slot. No popup: the game also asks this just to build the right-click menu.
    private void OnEjectAttempt(Entity<InstituteTechComponent> ent, ref ItemSlotEjectAttemptEvent args)
    {
        if (args.SlotEntity == ent.Owner && args.User is { } user && !KnowsTech(user))
            args.Cancelled = true;
    }

    private void OnInsertAttempt(Entity<InstituteTechComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (args.SlotEntity == ent.Owner && args.User is { } user && !KnowsTech(user))
            args.Cancelled = true;
    }

    private void OnUseAttempt(Entity<HandsComponent> ent, ref UseAttemptEvent args)
    {
        if (!IsUnknownTo(args.Used, ent))
            return;
        Baffled(ent, args.Used);
        args.Cancel();
    }

    private void OnAttackAttempt(Entity<HandsComponent> ent, ref AttackAttemptEvent args)
    {
        if (args.Weapon is not { } weapon || !IsUnknownTo(weapon, ent))
            return;
        Baffled(ent, weapon);
        args.Cancel();
    }
}
