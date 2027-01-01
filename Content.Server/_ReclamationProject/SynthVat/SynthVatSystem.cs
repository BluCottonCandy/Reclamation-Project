// #Reclamation Project - Synth Vat. Anyone can run it, but only the person climbs in by themselves (that is
// how they agree). Load an endoskeleton (Gen 3 bones or Courser frame), climb in, start it. After a while the
// person's body becomes blood and sludge and a synth with their exact look, name, gear and mind steps out of
// the right pod. This round only (nothing is saved), except for a permanent chip: see SynthVatSystem.Permanent.cs.
using System.Linq;
using System.Numerics;
using Content.Server.Administration.Logs;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Humanoid;
using Content.Server.Inventory;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.SynthVat;
using Content.Shared.ActionBlocker;
using Content.Server.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.SynthVat;

public sealed partial class SynthVatSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly ServerInventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly PuddleSystem _puddle = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SynthVatComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SynthVatComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<SynthVatComponent, ContainerRelayMovementEntityEvent>(OnRelayMovement);
        SubscribeLocalEvent<SynthVatComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<SynthVatComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<SynthVatComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<SynthVatComponent, EntityTerminatingEvent>(OnTerminating);
        SubscribeLocalEvent<SynthExoskeletonArmorComponent, DamageModifyEvent>(OnExoskeletonDamage);
    }

    private void OnStartup(Entity<SynthVatComponent> ent, ref ComponentStartup args)
    {
        _container.EnsureContainer<ContainerSlot>(ent, ent.Comp.PodContainer);
        UpdateAppearance(ent);
    }

    public EntityUid? GetOccupant(Entity<SynthVatComponent> ent)
    {
        return _container.TryGetContainer(ent, ent.Comp.PodContainer, out var pod) && pod.ContainedEntities.Count > 0
            ? pod.ContainedEntities[0]
            : null;
    }

    /// <summary>#Reclamation Project - the skeleton parts loaded right now.</summary>
    public List<EntityUid> GetParts(Entity<SynthVatComponent> ent)
    {
        var parts = new List<EntityUid>();
        foreach (var slot in SynthVatComponent.PartSlots.Values)
        {
            if (_itemSlots.GetItemOrNull(ent, slot) is { } part)
                parts.Add(part);
        }

        return parts;
    }

    /// <summary>#Reclamation Project - the brain chip, if one is loaded.</summary>
    public EntityUid? GetChip(Entity<SynthVatComponent> ent)
    {
        return _itemSlots.GetItemOrNull(ent, SynthVatComponent.ChipSlot);
    }

    /// <summary>
    /// All 7 parts in and all the same kind: returns one of them (they all say the same species), else null with why.
    /// </summary>
    public SynthEndoskeletonComponent? GetEndoskeleton(Entity<SynthVatComponent> ent, out LocId reason)
    {
        reason = "synth-vat-no-endoskeleton";

        // #Reclamation Project - a brain chip on its own makes an Augmented Human. Chip + bones is a mix-up.
        if (GetChip(ent) is { } chip)
        {
            if (GetParts(ent).Count > 0)
            {
                reason = "synth-vat-chip-and-parts";
                return null;
            }

            return CompOrNull<SynthEndoskeletonComponent>(chip);
        }

        SynthEndoskeletonComponent? first = null;
        foreach (var slot in SynthVatComponent.PartSlots.Values)
        {
            if (_itemSlots.GetItemOrNull(ent, slot) is not { } part || !TryComp<SynthEndoskeletonComponent>(part, out var bone))
                return null;

            if (first == null)
                first = bone;
            else if (first.Species != bone.Species || first.Exoskeleton != bone.Exoskeleton)
            {
                reason = "synth-vat-mixed-parts";
                return null;
            }
        }

        return first;
    }

    private void SetPartsLocked(Entity<SynthVatComponent> ent, bool locked)
    {
        foreach (var slot in SynthVatComponent.PartSlots.Values)
            _itemSlots.SetLock(ent, slot, locked);
        _itemSlots.SetLock(ent, SynthVatComponent.ChipSlot, locked);
    }

    private void OnVerbs(Entity<SynthVatComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.EndTime != null)
            return;

        var user = args.User;
        var occupant = GetOccupant(ent);

        if (occupant == null && CanEnter(user))
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("synth-vat-verb-enter"),
                Priority = 2,
                Act = () => TryEnter(ent, user, start: false),
            });

            if (GetEndoskeleton(ent, out _) != null)
            {
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString("synth-vat-verb-enter-start"),
                    Priority = 1,
                    Act = () => TryEnter(ent, user, start: true),
                });
            }
        }

        if (occupant != null && occupant != user)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("synth-vat-verb-start"),
                Priority = 3,
                Act = () => TryStart(ent, user),
            });
        }
    }

    private bool CanEnter(EntityUid user)
    {
        return HasComp<HumanoidAppearanceComponent>(user)
               && _mind.TryGetMind(user, out _, out _)
               && !_mobState.IsIncapacitated(user);
    }

    /// <summary>The person climbs in by themselves: that is how they agree.</summary>
    public bool TryEnter(Entity<SynthVatComponent> ent, EntityUid user, bool start)
    {
        if (ent.Comp.EndTime != null || GetOccupant(ent) != null || !CanEnter(user))
            return false;

        if (!_container.TryGetContainer(ent, ent.Comp.PodContainer, out var pod) || !_container.Insert(user, pod))
            return false;

        if (HasPermanentChip(ent))
            WarnPermanent(user);
        else
            _popup.PopupEntity(Loc.GetString("synth-vat-entered"), user, user);
        if (start)
            TryStart(ent, user);
        return true;
    }

    public bool TryStart(Entity<SynthVatComponent> ent, EntityUid user)
    {
        if (ent.Comp.EndTime != null)
            return false;

        var occupant = GetOccupant(ent);
        if (occupant == null)
        {
            _popup.PopupEntity(Loc.GetString("synth-vat-no-one"), ent, user);
            return false;
        }

        if (GetEndoskeleton(ent, out var missing) == null)
        {
            _popup.PopupEntity(Loc.GetString(missing, ("count", GetParts(ent).Count)), ent, user);
            return false;
        }

        ent.Comp.EndTime = _timing.CurTime + ent.Comp.Duration;
        SetPartsLocked(ent, true);
        UpdateAppearance(ent);
        _popup.PopupEntity(Loc.GetString("synth-vat-started"), ent);
        _adminLog.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(user):user} started the synth vat {ToPrettyString(ent):vat} on {ToPrettyString(occupant.Value):target}");
        return true;
    }

    private void OnRelayMovement(Entity<SynthVatComponent> ent, ref ContainerRelayMovementEntityEvent args)
    {
        if (GetOccupant(ent) != args.Entity)
            return;

        if (ent.Comp.EndTime != null)
        {
            _popup.PopupEntity(Loc.GetString("synth-vat-too-late"), args.Entity, args.Entity);
            return;
        }

        if (!_blocker.CanMove(args.Entity))
            return;

        Eject(ent);
    }

    public void Eject(Entity<SynthVatComponent> ent)
    {
        if (_container.TryGetContainer(ent, ent.Comp.PodContainer, out var pod))
            _container.EmptyContainer(pod, force: true);
    }

    private void OnRemoved(Entity<SynthVatComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.PodContainer)
            return;

        // the person left (or was pulled out) before it finished: stop
        if (ent.Comp.EndTime != null)
            Cancel(ent);
        UpdateAppearance(ent);
    }

    private void OnInserted(Entity<SynthVatComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == ent.Comp.PodContainer)
            UpdateAppearance(ent);
        else if (args.Container.ID == SynthVatComponent.ChipSlot && GetOccupant(ent) is { } inside && HasPermanentChip(ent))
            WarnPermanent(inside);
    }

    private void Cancel(Entity<SynthVatComponent> ent)
    {
        ent.Comp.EndTime = null;
        SetPartsLocked(ent, false);
        UpdateAppearance(ent);
    }

    private void OnTerminating(Entity<SynthVatComponent> ent, ref EntityTerminatingEvent args)
    {
        ent.Comp.EndTime = null;
        Eject(ent);
    }

    private void OnExamined(Entity<SynthVatComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        // #Reclamation Project - a brain chip: Augmented Human.
        if (GetChip(ent) != null)
        {
            args.PushMarkup(Loc.GetString(GetParts(ent).Count > 0 ? "synth-vat-chip-and-parts" : "synth-vat-examine-chip", ("species", ChipSpecies(ent))));
            if (HasPermanentChip(ent))
                args.PushMarkup(Loc.GetString("synth-vat-examine-permanent"));
        }
        else
        {
            // #Reclamation Project - how many of the 7 parts are in, and which are still missing.
            var loaded = GetParts(ent);
            args.PushMarkup(Loc.GetString("synth-vat-examine-parts", ("count", loaded.Count)));
            var missingParts = SynthVatComponent.PartSlots
                .Where(kv => _itemSlots.GetItemOrNull(ent, kv.Value) == null)
                .Select(kv => Loc.GetString($"synth-vat-part-{kv.Key.ToString().ToLowerInvariant()}"))
                .ToList();
            if (missingParts.Count > 0)
                args.PushMarkup(Loc.GetString("synth-vat-examine-missing", ("parts", string.Join(", ", missingParts))));
            else if (GetEndoskeleton(ent, out _) == null)
                args.PushMarkup(Loc.GetString("synth-vat-mixed-parts"));
        }

        if (GetOccupant(ent) is { } occupant)
            args.PushMarkup(Loc.GetString("synth-vat-examine-occupant", ("name", Name(occupant))));

        if (ent.Comp.EndTime is { } end)
        {
            var left = Math.Max(0, (int) Math.Ceiling((end - _timing.CurTime).TotalSeconds));
            args.PushMarkup(Loc.GetString("synth-vat-examine-working", ("seconds", left)));
        }
    }

    private void UpdateAppearance(Entity<SynthVatComponent> ent)
    {
        var state = ent.Comp.EndTime != null ? SynthVatState.Working
            : GetOccupant(ent) != null ? SynthVatState.Occupied
            : SynthVatState.Idle;
        _appearance.SetData(ent, SynthVatVisuals.State, state);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<SynthVatComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.EndTime is not { } end || now < end)
                continue;

            Finish((uid, comp));
        }
    }

    /// <summary>Turns the person in the left pod into a synth that steps out of the right pod.</summary>
    public EntityUid? Finish(Entity<SynthVatComponent> ent)
    {
        var occupant = GetOccupant(ent);
        var endoComp = GetEndoskeleton(ent, out _);
        if (occupant is not { } old
            || endoComp == null
            || !_proto.TryIndex(endoComp.Species, out var species))
        {
            Cancel(ent);
            return null;
        }

        var outCoords = _transform.ToMapCoordinates(new EntityCoordinates(ent, new Vector2(1f, 0f)));
        var inCoords = new EntityCoordinates(ent, new Vector2(-1f, 0f));

        var synth = Spawn(species.Prototype, outCoords);

        // same look, name and S.P.E.C.I.A.L.
        _humanoid.CloneAppearance(old, synth);
        _humanoid.SetSpecies(synth, species.ID);
        if (TryComp<HumanoidAppearanceComponent>(synth, out var humanoid))
            _humanoid.SetSkinColor(synth, humanoid.SkinColor);
        _meta.SetEntityName(synth, Name(old));
        if (TryComp<SpecialComponent>(old, out var special))
            CopyComp(old, synth, special);

        if (endoComp.Exoskeleton)
            EnsureComp<SynthExoskeletonArmorComponent>(synth);

        // same gear
        _inventory.TransferEntityInventories(old, synth);
        foreach (var held in _hands.EnumerateHeld(old).ToList())
        {
            _hands.TryDrop(old, held, checkActionBlocker: false);
            _hands.TryPickupAnyHand(synth, held);
        }

        // same person
        if (_mind.TryGetMind(old, out var mindId, out var mind))
            _mind.TransferTo(mindId, synth, mind: mind);

        KeepCharacter(old, synth, species, endoComp.Permanent);

        // the old body becomes blood and sludge in the left pod
        string bloodReagent = TryComp<BloodstreamComponent>(old, out var blood) ? blood.BloodReagent.Id : "Blood";
        _puddle.TrySpillAt(inCoords, new Solution(bloodReagent, ent.Comp.BloodSpilled), out _, sound: false);
        Spawn(ent.Comp.Sludge, _transform.ToMapCoordinates(inCoords));

        _adminLog.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(old):target} became the synth {ToPrettyString(synth):synth} ({species.ID}) in {ToPrettyString(ent):vat}");

        ent.Comp.EndTime = null;
        SetPartsLocked(ent, false);
        foreach (var part in GetParts(ent))
            QueueDel(part); // the skeleton is used up
        if (GetChip(ent) is { } usedChip)
            QueueDel(usedChip); // so is the brain chip
        if (_container.TryGetContainer(ent, ent.Comp.PodContainer, out var pod))
            _container.Remove(old, pod, force: true);
        QueueDel(old);
        _popup.PopupEntity(Loc.GetString("synth-vat-done", ("name", Name(synth))), synth);
        UpdateAppearance(ent);
        return synth;
    }

    private void OnExoskeletonDamage(Entity<SynthExoskeletonArmorComponent> ent, ref DamageModifyEvent args)
    {
        if (_proto.TryIndex(ent.Comp.Modifiers, out var set))
            args.Damage = DamageSpecifier.ApplyModifierSet(args.Damage, set);
    }
}
