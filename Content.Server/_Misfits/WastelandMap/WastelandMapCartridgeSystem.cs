// #Misfits Change - Pip-Boy tactical map cartridge system
using System.Collections.Generic;
using Content.Server._ReclamationProject.Operators;
using Content.Server._Misfits.PipBoy;
using Content.Server.CartridgeLoader;
using Content.Shared._Misfits.PipBoy;
using Content.Shared.CartridgeLoader;
using Content.Shared.DeltaV.NanoChat;
using Content.Shared.PDA;
using Content.Shared._Misfits.WastelandMap;
using Content.Shared.Tag;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Server._Misfits.WastelandMap;

public sealed class WastelandMapCartridgeSystem : EntitySystem
{
    [Dependency] private readonly OperatorMapSystem _operatorMap = default!;
    [Dependency] private readonly CartridgeLoaderSystem _cartridgeLoader = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly WastelandMapSystem _wastelandMap = default!;
    [Dependency] private readonly TagSystem _tag = default!;
    [Dependency] private readonly PipBoyNetworkSystem _pipBoy = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!; // #Reclamation Project

    // Track which (cartridge, loader) pairs have had their UIFragment set up by the client.
    // We must NOT send WastelandMapBoundUserInterfaceState until after CartridgeUiReadyEvent
    // fires, because UpdateCartridgeUiState uses the same PDA UI key as CartridgeLoaderUiState.
    // If both are sent in the same server tick, the BUI system only transmits the last one,
    // causing the client to never receive CartridgeLoaderUiState and never attach the fragment.
    private readonly HashSet<(EntityUid Cartridge, EntityUid Loader)> _readyPairs = new();

    private const float UpdateInterval = 1f;
    private float _accumulator;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WastelandMapComponent, CartridgeUiReadyEvent>(OnUiReady);
        SubscribeLocalEvent<WastelandMapComponent, CartridgeMessageEvent>(OnCartridgeMessage);
        SubscribeLocalEvent<WastelandMapComponent, CartridgeDeactivatedEvent>(OnDeactivated);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < UpdateInterval)
            return;

        _accumulator = 0f;

        if (_readyPairs.Count == 0)
            return;

        _wastelandMap.BeginBlipSweep();
        try
        {
            foreach (var (cartridge, loader) in _readyPairs)
            {
                if (!TryComp<WastelandMapComponent>(cartridge, out var map) ||
                    !TryComp<CartridgeLoaderComponent>(loader, out var loaderComp) ||
                    loaderComp.ActiveProgram != cartridge ||
                    !TryComp<UserInterfaceComponent>(loader, out var ui))
                    continue;

                // A program can stay selected after the player closes the Pip-Boy.
                // Use the first viewer's map as before, and skip the world scan if nobody is watching.
                foreach (var viewer in _ui.GetActors((loader, ui), PdaUiKey.Key))
                {
                    var feed = GetLoaderFeed(loader, map);
                    var state = _wastelandMap.BuildState(map, Transform(viewer).MapID, feed);
                    state = AppendPipBoyBlips(state, loader);
                    _cartridgeLoader.UpdateCartridgeUiState(loader, state, loader: loaderComp);
                    break;
                }
            }
        }
        finally
        {
            _wastelandMap.EndBlipSweep();
        }
    }

    private void OnUiReady(EntityUid uid, WastelandMapComponent component, CartridgeUiReadyEvent args)
    {
        // Mark this pair as ready so the Update loop can safely push state from here on.
        _readyPairs.Add((uid, args.Loader));

        var feed = GetLoaderFeed(args.Loader, component);
        var state = _wastelandMap.BuildState(component, GetViewerMapId(args.Loader), feed);

        // #Misfits Add - Inject PipBoy contact/group blips into the tactical map
        state = AppendPipBoyBlips(state, args.Loader);

        _cartridgeLoader.UpdateCartridgeUiState(args.Loader, state);
    }

    private void OnDeactivated(EntityUid uid, WastelandMapComponent component, CartridgeDeactivatedEvent args)
    {
        // Clean up so we don't update a no-longer-active program.
        _readyPairs.RemoveWhere(p => p.Cartridge == uid);
    }

    private void OnCartridgeMessage(EntityUid uid, WastelandMapComponent component, CartridgeMessageEvent args)
    {
        var loaderUid = GetEntity(args.LoaderUid);
        if (!TryComp<CartridgeLoaderComponent>(loaderUid, out var loader))
            return;

        var actor = args.Actor;
        var feed = GetLoaderFeed(loaderUid, component);
        var mapId = GetViewerMapId(loaderUid);
        var changed = args switch
        {
            WastelandMapCartridgeAddAnnotationMessageEvent add => _wastelandMap.TryAddAnnotation(actor, component, mapId, add.Annotation, feed),
            WastelandMapCartridgeRemoveAnnotationMessageEvent remove => _wastelandMap.TryRemoveAnnotation(actor, component, mapId, remove.Index, feed),
            WastelandMapCartridgeClearAnnotationsMessageEvent => _wastelandMap.TryClearAnnotations(actor, component, mapId, feed),
            _ => false,
        };

        if (!changed)
            return;

        var state = _wastelandMap.BuildState(component, mapId, feed);
        _cartridgeLoader.UpdateCartridgeUiState(loaderUid, AppendPipBoyBlips(state, loaderUid), loader: loader);
    }

    // #Reclamation Project - the people looking at this PDA's map, or (if nobody has it open) whoever carries the PDA.
    private bool IsInstituteViewer(EntityUid loaderUid)
    {
        if (TryComp<UserInterfaceComponent>(loaderUid, out var ui))
        {
            foreach (var actor in _ui.GetActors((loaderUid, ui), PdaUiKey.Key))
            {
                if (_wastelandMap.IsInstituteTracked(actor))
                    return true;
            }
        }

        var current = loaderUid;
        while (_container.TryGetContainingContainer((current, null, null), out var container))
        {
            current = container.Owner;
            if (_wastelandMap.IsInstituteTracked(current))
                return true;
        }

        return false;
    }

    private MapId GetViewerMapId(EntityUid loaderUid)
    {
        if (TryComp<UserInterfaceComponent>(loaderUid, out var ui))
        {
            foreach (var actor in _ui.GetActors((loaderUid, ui), PdaUiKey.Key))
            {
                return Transform(actor).MapID;
            }
        }

        return Transform(loaderUid).MapID;
    }

    private WastelandMapTacticalFeedKind GetLoaderFeed(EntityUid loaderUid, WastelandMapComponent component)
    {
        // #Reclamation Project - every Institute person sees the Institute feed, whatever ID card is in the PDA
        // (undercover synths, agents in other jobs, activated synths).
        if (IsInstituteViewer(loaderUid))
            return WastelandMapTacticalFeedKind.Institute;

        if (!TryComp<PdaComponent>(loaderUid, out var pda) || pda.ContainedId is not { } containedId)
            return _wastelandMap.GetEffectiveFeed(component);

        if (_tag.HasTag(containedId, "IdCardBrotherhood"))
            return WastelandMapTacticalFeedKind.Brotherhood;

        if (_tag.HasTag(containedId, "IdCardVault"))
            return WastelandMapTacticalFeedKind.Vault;

        if (_tag.HasTag(containedId, "IdCardNCR"))
            return WastelandMapTacticalFeedKind.NCR;

        if (_tag.HasTag(containedId, "IdCardEnclave")) // #Misfits Change
            return WastelandMapTacticalFeedKind.Enclave;

        if (_tag.HasTag(containedId, "IdCardInstitute")) // #Reclamation Project
            return WastelandMapTacticalFeedKind.Institute;

        return _wastelandMap.GetEffectiveFeed(component);
    }

    /// <summary>
    /// #Misfits Add - Appends PipBoy contact and group location blips to the tactical map state.
    /// If the PDA has a NanoChatCard with PipBoyNetworkComponent, tracked contacts and group members
    /// appear as blips on the wasteland map.
    /// </summary>
    private WastelandMapBoundUserInterfaceState AppendPipBoyBlips(WastelandMapBoundUserInterfaceState state, EntityUid loaderUid)
    {
        if (!TryComp<PdaComponent>(loaderUid, out var pda) || pda.ContainedId is not { } containedId)
            return state;

        var extraBlips = new List<WastelandMapTrackedBlip>();
        AppendContactBlips(containedId, extraBlips);
        // Operator tags work independently of NanoChat registration and player-created groups.
        if (HasComp<OperatorMapTagComponent>(containedId) && TryComp<UserInterfaceComponent>(loaderUid, out var ui))
        {
            // Cartridge state is shared by everyone looking at this device.
            EntityUid? viewer = null;
            foreach (var actor in _ui.GetActors((loaderUid, ui), PdaUiKey.Key))
            {
                if (viewer != null)
                    return MergeBlips(state, extraBlips);
                viewer = actor;
            }

            if (viewer is { } user)
                _operatorMap.AppendBlips(loaderUid, containedId, user, state, extraBlips);
        }

        return MergeBlips(state, extraBlips);
    }

    private static WastelandMapBoundUserInterfaceState MergeBlips(WastelandMapBoundUserInterfaceState state,
        List<WastelandMapTrackedBlip> extraBlips)
    {
        if (extraBlips.Count == 0)
            return state;

        // Merge existing blips with PipBoy blips
        var merged = new WastelandMapTrackedBlip[state.TrackedBlips.Length + extraBlips.Count];
        state.TrackedBlips.CopyTo(merged, 0);
        extraBlips.CopyTo(merged, state.TrackedBlips.Length);

        return new WastelandMapBoundUserInterfaceState(
            state.MapTitle,
            state.MapTexturePath,
            state.CompactHud,
            state.BoundsLeft,
            state.BoundsBottom,
            state.BoundsRight,
            state.BoundsTop,
            merged,
            state.SharedAnnotations,
            state.Overwatch,
            state.Communications);
    }

    private void AppendContactBlips(EntityUid containedId, List<WastelandMapTrackedBlip> extraBlips)
    {
        if (!TryComp<PipBoyNetworkComponent>(containedId, out var net) ||
            !TryComp<NanoChatCardComponent>(containedId, out var card) ||
            card.Number == null ||
            net.IsLocked)
        {
            return;
        }

        // Contact locations
        var contactLocs = _pipBoy.GetContactLocations((containedId, net));
        foreach (var loc in contactLocs)
        {
            extraBlips.Add(new WastelandMapTrackedBlip(loc.X, loc.Y,
                $"{loc.Name} #{loc.Number:D4}", WastelandMapTrackedBlipKind.PipBoyContact));
        }

        // Group member locations (for all groups the user has map tracking enabled)
        foreach (var (groupId, membership) in net.Groups)
        {
            if (!membership.MapTrackingEnabled)
                continue;

            var groupLocs = _pipBoy.GetGroupLocations(groupId, card.Number.Value);
            foreach (var loc in groupLocs)
            {
                extraBlips.Add(new WastelandMapTrackedBlip(loc.X, loc.Y,
                    loc.Name, WastelandMapTrackedBlipKind.PipBoyGroupMember));
            }
        }
    }
}
