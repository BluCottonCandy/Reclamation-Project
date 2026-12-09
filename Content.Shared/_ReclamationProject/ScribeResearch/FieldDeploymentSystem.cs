using Content.Shared.Access.Systems;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.ScribeResearch;

[RegisterComponent, NetworkedComponent]
public sealed partial class FieldDeploymentComponent : Component
{
    [DataField(required: true)] public EntProtoId OtherForm;
    [DataField] public bool Packed;
    [DataField] public bool CanDeployInHand;
    [DataField] public string? EmptySlotToFold;
    [DataField] public bool RequiresAccessToFold;
    [DataField] public float Seconds = 3;
    [DataField] public int? StoredRounds;
    [DataField] public DamageSpecifier? StoredDamage;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class FieldModuleCaseComponent : Component
{
    [DataField(required: true)] public HashSet<string> BlockedCrateBases = new();
}

[Serializable, NetSerializable]
public sealed partial class FieldDeploymentDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Raised on the outgoing field module before it is removed, so its contents can move with it.</summary>
[ByRefEvent]
public readonly record struct FieldModuleChangedFormEvent(EntityUid NewForm);

/// <summary>Allows modules with a larger footprint to validate it before and after the deployment delay.</summary>
public sealed class FieldPlacementAttemptEvent(EntityUid user) : CancellableEntityEventArgs
{
    public readonly EntityUid User = user;
    public Vector2i? DeploymentTile;
    public string Popup = "flatpack-unpack-no-room";
}

public sealed class FieldDeploymentSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedGunSystem _guns = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly INetManager _net = default!;

    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<FieldModuleCaseComponent, ContainerGettingInsertedAttemptEvent>(OnStowCase);
        SubscribeLocalEvent<FieldDeploymentComponent, InteractHandEvent>(OnClick, before: [typeof(SharedItemSystem)]);
        SubscribeLocalEvent<FieldDeploymentComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<FieldDeploymentComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<FieldDeploymentComponent, FieldDeploymentDoAfterEvent>(OnFinished);
    }

    private void OnStowCase(EntityUid uid, FieldModuleCaseComponent component, ContainerGettingInsertedAttemptEvent args)
    {
        if (MetaData(args.Container.Owner).EntityPrototype is not {} destination)
            return;

        foreach (var (id, _) in _prototypes.EnumerateAllParents<EntityPrototype>(destination.ID, includeSelf: true))
        {
            if (!component.BlockedCrateBases.Contains(id))
                continue;

            args.Cancel();
            return;
        }
    }

    private void OnClick(EntityUid uid, FieldDeploymentComponent component, InteractHandEvent args)
    {
        Entity<FieldDeploymentComponent> ent = (uid, component);
        if (args.Handled || !ent.Comp.Packed || !OnFloor(ent))
            return;

        args.Handled = true;
        Begin(ent, args.User);
    }

    private void OnUseInHand(EntityUid uid, FieldDeploymentComponent component, UseInHandEvent args)
    {
        if (args.Handled || !component.Packed || !component.CanDeployInHand || !_hands.IsHolding(args.User, uid))
            return;

        args.Handled = true;
        Begin((uid, component), args.User);
    }

    private bool CanDeployFromHere(Entity<FieldDeploymentComponent> ent, EntityUid user)
    {
        if (!ent.Comp.Packed && ent.Comp.RequiresAccessToFold && !HasFoldingCredentials(ent, user))
            return false;
        return OnFloor(ent) || ent.Comp.Packed && ent.Comp.CanDeployInHand && _hands.IsHolding(user, ent);
    }

    private bool HasFoldingCredentials(EntityUid door, EntityUid user)
    {
        // Opening may be unrestricted when the reader is bypassed. Packing the door
        // still requires credentials from its own reader or its installed electronics.
        if (!_access.GetMainAccessReader(door, out var reader) || reader.ContainerAccessProvider != null)
            return false;

        var items = _access.FindPotentialAccessItems(user);
        if (reader.AccessLists.Count > 0 && reader.AccessLists.TrueForAll(group => group.Count > 0) &&
            _access.AreAccessTagsAllowed(_access.FindAccessTags(user, items), reader))
            return true;

        return reader.AccessKeys.Count > 0 && _access.FindStationRecordKeys(user, out var keys, items) &&
            _access.AreStationRecordKeysAllowed(keys, reader);
    }

    private void OnVerbs(EntityUid uid, FieldDeploymentComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        Entity<FieldDeploymentComponent> ent = (uid, component);
        if (!args.CanAccess || !args.CanInteract || args.Hands == null || !CanDeployFromHere(ent, args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(ent.Comp.Packed ? "bos-scribe-deploy-module" : "bos-scribe-fold-module"),
            Act = () => Begin(ent, user),
        });
    }

    private bool OnFloor(EntityUid uid)
    {
        var transform = Transform(uid);
        return transform.GridUid is {} grid && transform.ParentUid == grid && !_containers.IsEntityInContainer(uid);
    }

    private void Begin(Entity<FieldDeploymentComponent> ent, EntityUid user)
    {
        if (_net.IsClient || !CanDeployFromHere(ent, user) || !TryPlacement(ent, user, out _))
            return;

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(ent.Comp.Seconds),
            new FieldDeploymentDoAfterEvent(), ent, target: ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            DistanceThreshold = 2f,
        });
    }

    private bool TryPlacement(Entity<FieldDeploymentComponent> ent, EntityUid user, out EntityCoordinates position)
    {
        var transform = Transform(ent);
        position = transform.Coordinates;
        var attempt = new FieldPlacementAttemptEvent(user);
        RaiseLocalEvent(ent.Owner, attempt);
        if (attempt.Cancelled)
        {
            _popup.PopupEntity(Loc.GetString(attempt.Popup), ent, user);
            return false;
        }
        if (!ent.Comp.Packed)
        {
            if (ent.Comp.EmptySlotToFold is {} slot && _containers.TryGetContainer(ent, slot, out var contents)
                && contents.ContainedEntities.Count != 0)
            {
                _popup.PopupEntity(Loc.GetString("bos-scribe-remove-cell-before-folding"), ent, user);
                return false;
            }
            return true;
        }
        if (transform.GridUid is not {} grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        var tile = attempt.DeploymentTile ?? _map.TileIndicesFor(grid, mapGrid, transform.Coordinates);
        if (_map.GetTileRef(grid, mapGrid, tile).Tile.IsEmpty)
            return false;

        position = _map.GridTileToLocal(grid, mapGrid, tile);
        foreach (var other in _lookup.GetEntitiesIntersecting(position, LookupFlags.Dynamic | LookupFlags.Static))
        {
            if (other == ent.Owner || !TryComp<PhysicsComponent>(other, out var physics) || !physics.CanCollide || !physics.Hard)
                continue;
            _popup.PopupEntity(Loc.GetString("flatpack-unpack-no-room"), ent, user);
            return false;
        }
        return true;
    }

    private void OnFinished(EntityUid uid, FieldDeploymentComponent component, FieldDeploymentDoAfterEvent args)
    {
        Entity<FieldDeploymentComponent> ent = (uid, component);
        if (_net.IsClient || args.Cancelled || args.Handled || EntityManager.IsQueuedForDeletion(ent) || !CanDeployFromHere(ent, args.User) ||
            !_interaction.InRangeUnobstructed(args.User, ent.Owner) || !TryPlacement(ent, args.User, out var position))
            return;

        if (!ent.Comp.Packed && TryComp<BasicEntityAmmoProviderComponent>(ent, out var feed) && feed.Count == 0)
            return;

        args.Handled = true;
        var other = Spawn(ent.Comp.OtherForm, position);
        if (ent.Comp.Packed)
        {
            if (ent.Comp.StoredRounds is {} count)
                _guns.UpdateBasicEntityAmmoCount(other, count);
            if (ent.Comp.StoredDamage != null && TryComp<DamageableComponent>(other, out var body))
                _damage.SetDamage(other, body, ent.Comp.StoredDamage);
        }
        else
        {
            var packed = Comp<FieldDeploymentComponent>(other);
            if (TryComp<BasicEntityAmmoProviderComponent>(ent, out var ammo))
                packed.StoredRounds = ammo.Count;
            if (TryComp<DamageableComponent>(ent, out var body))
                packed.StoredDamage = new DamageSpecifier(body.Damage);
        }

        var changed = new FieldModuleChangedFormEvent(other);
        RaiseLocalEvent(ent.Owner, ref changed);
        QueueDel(ent);
    }
}
