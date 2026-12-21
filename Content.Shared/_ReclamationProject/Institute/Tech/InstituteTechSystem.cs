// #Reclamation Project - Institute technology that outsiders can't make sense of (user, 2026-12-21).
// Who knows it: the Institute races (Gen 3 Synth, Courser, Institute Human, Augmented Human, Director) and anyone in
// the Institute faction (every Institute job puts you in it). Everyone else:
//   - sees "???" as its name (examine, right-click menu, popups); examining says only "You have no idea what this is.";
//   - gets that line when they pick it up;
//   - can't shoot it, swing it, use it in hand, use it on things, activate it or wear it.
// Chameleon gear: while it's disguised as something else, outsiders see the disguise (name, look, description) and get
// no warning on pickup, but trying to use or wear it says it's beyond them. They can't open its chameleon menu, so
// they can never turn it back. Not disguised = "???" like the rest.
using Content.Shared.Clothing.Components;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory.Events;
using Content.Shared.NPC.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._ReclamationProject.Institute.Tech;

public sealed class InstituteTechSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;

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
        SubscribeLocalEvent<HandsComponent, UseAttemptEvent>(OnUseAttempt);
        SubscribeLocalEvent<HandsComponent, AttackAttemptEvent>(OnAttackAttempt);
    }

    /// <summary>Does this person understand Institute technology.</summary>
    public static bool KnowsTech(EntityUid user, IEntityManager entMan)
    {
        if (entMan.TryGetComponent<HumanoidAppearanceComponent>(user, out var humanoid) && InstituteRaces.Contains(humanoid.Species.Id))
            return true;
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
        return own != null && shown.Id != own;
    }

    /// <summary>Show this person "???" for this item: Institute tech, they don't know it, and it isn't disguised.</summary>
    public static bool HiddenFrom(EntityUid item, EntityUid viewer, IEntityManager entMan)
    {
        return entMan.HasComponent<InstituteTechComponent>(item) && !KnowsTech(viewer, entMan) && !IsDisguised(item, entMan);
    }

    public bool KnowsTech(EntityUid user) => KnowsTech(user, EntityManager);

    /// <summary>Is this Institute tech that this person can't make sense of (disguised or not).</summary>
    public bool IsUnknownTo(EntityUid item, EntityUid user) => HasComp<InstituteTechComponent>(item) && !KnowsTech(user);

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
