using System.Linq;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Server.Paper;
using Content.Shared.Foldable;
using Content.Shared.Access.Systems;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Content.Server.Power.Components;
using Content.Server.Research.Systems;
using Content.Shared.UserInterface;
using Content.Server.Xenoarchaeology.Equipment.Components;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Server.Xenoarchaeology.XenoArtifacts.Events;
using Content.Shared.Audio;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Placeable;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Research.Components;
using Content.Shared.Xenoarchaeology.Equipment;
using Content.Shared.Xenoarchaeology.XenoArtifacts;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared.Psionics.Glimmer; //Nyano - Summary:.

namespace Content.Server.Xenoarchaeology.Equipment.Systems;

/// <summary>
/// This system is used for managing the artifact analyzer as well as the analysis console.
/// It also hanadles scanning and ui updates for both systems.
/// </summary>
public sealed class ArtifactAnalyzerSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedAmbientSoundSystem _ambientSound = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly SharedDeviceLinkSystem _deviceLinks = default!;
    [Dependency] private readonly ArtifactSystem _artifact = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly ResearchSystem _research = default!;
    [Dependency] private readonly MetaDataSystem _metaSystem = default!;
    [Dependency] private readonly TraversalDistorterSystem _traversalDistorter = default!;
    [Dependency] private readonly GlimmerSystem _glimmerSystem = default!;

    /// <inheritdoc/>
    public override void Initialize()
    {
        SubscribeLocalEvent<ActiveScannedArtifactComponent, ArtifactActivatedEvent>(OnArtifactActivated);

        SubscribeLocalEvent<ActiveArtifactAnalyzerComponent, ComponentStartup>(OnAnalyzeStart);
        SubscribeLocalEvent<ActiveArtifactAnalyzerComponent, ComponentShutdown>(OnAnalyzeEnd);
        SubscribeLocalEvent<ActiveArtifactAnalyzerComponent, PowerChangedEvent>(OnPowerChanged);

        SubscribeLocalEvent<ArtifactAnalyzerComponent, ItemPlacedEvent>(OnItemPlaced);
        SubscribeLocalEvent<ArtifactAnalyzerComponent, ItemRemovedEvent>(OnItemRemoved);

        SubscribeLocalEvent<FieldScannerPairingComponent, InteractUsingEvent>(OnPairHandheld);
        SubscribeLocalEvent<ArtifactAnalyzerComponent, FoldedEvent>(OnScannerFolded);
        SubscribeLocalEvent<ArtifactAnalyzerComponent, AnchorStateChangedEvent>(OnScannerAnchorChanged);
        SubscribeLocalEvent<AnalysisConsoleComponent, GetVerbsEvent<Verb>>(OnResearchVerb);
        SubscribeLocalEvent<ArtifactAnalyzerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<AnalysisConsoleComponent, LinkAttemptEvent>(OnLinkAttempt);
        SubscribeLocalEvent<AnalysisConsoleComponent, NewLinkEvent>(OnNewLink);
        SubscribeLocalEvent<AnalysisConsoleComponent, PortDisconnectedEvent>(OnPortDisconnected);

        SubscribeLocalEvent<AnalysisConsoleComponent, AnalysisConsoleServerSelectionMessage>(OnServerSelectionMessage);
        SubscribeLocalEvent<AnalysisConsoleComponent, AnalysisConsoleScanButtonPressedMessage>(OnScanButton);
        SubscribeLocalEvent<AnalysisConsoleComponent, AnalysisConsolePrintButtonPressedMessage>(OnPrintButton);
        SubscribeLocalEvent<AnalysisConsoleComponent, AnalysisConsoleExtractButtonPressedMessage>(OnExtractButton);
        SubscribeLocalEvent<ScribeRelicComponent, RelicNodeActivatedEvent>(OnRelicNodeActivated);
        SubscribeLocalEvent<AnalysisConsoleComponent, SelectRelicNodeMessage>(OnSelectNode);
        SubscribeLocalEvent<AnalysisConsoleComponent, AnalysisConsoleContainMessage>(OnContain);
        SubscribeLocalEvent<AnalysisConsoleComponent, AnalysisConsoleBiasButtonPressedMessage>(OnBiasButton);

        SubscribeLocalEvent<AnalysisConsoleComponent, ResearchClientServerSelectedMessage>((e, c, _) => UpdateUserInterface(e, c),
            after: new[] { typeof(ResearchSystem) });
        SubscribeLocalEvent<AnalysisConsoleComponent, ResearchClientServerDeselectedMessage>((e, c, _) => UpdateUserInterface(e, c),
            after: new[] { typeof(ResearchSystem) });
        SubscribeLocalEvent<AnalysisConsoleComponent, BeforeActivatableUIOpenEvent>((e, c, _) => UpdateUserInterface(e, c));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ActiveArtifactAnalyzerComponent, ArtifactAnalyzerComponent>();
        while (query.MoveNext(out var uid, out var active, out var scan))
        {
            if (active.AnalysisPaused)
                continue;

            var elapsed = active.AccumulatedRunTime + (_timing.CurTime - active.StartTime);
            if (scan.PulseInterval > TimeSpan.Zero)
            {
                var due = Math.Min(elapsed.Ticks, scan.AnalysisDuration.Ticks) / scan.PulseInterval.Ticks;
                while (active.PulsesSent < due)
                {
                    var pulse = new ArtifactScanPulseEvent(active.Artifact, ++active.PulsesSent);
                    RaiseLocalEvent(uid, ref pulse);
                }
            }

            if (elapsed < scan.AnalysisDuration)
                continue;

            FinishScan(uid, scan, active);
        }
    }

    /// <summary>
    /// Resets the current scan on the artifact analyzer
    /// </summary>
    /// <param name="uid">The analyzer being reset</param>
    /// <param name="component"></param>
    [PublicAPI]
    public void ResetAnalyzer(EntityUid uid, ArtifactAnalyzerComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        component.LastAnalyzedArtifact = null;
        component.ReadyToPrint = false;
        UpdateAnalyzerInformation(uid, component);
    }

    /// <summary>
    /// Goes through the current entities on
    /// the analyzer and returns a valid artifact
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="placer"></param>
    /// <returns></returns>
    private EntityUid? GetArtifactForAnalysis(EntityUid? uid, ItemPlacerComponent? placer = null)
    {
        if (uid == null || !Resolve(uid.Value, ref placer))
            return null;

        return placer.PlacedEntities.FirstOrNull();
    }

    /// <summary>
    /// Updates the current scan information based on
    /// the last artifact that was scanned.
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="component"></param>
    private void UpdateAnalyzerInformation(EntityUid uid, ArtifactAnalyzerComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        if (component.LastAnalyzedArtifact == null)
        {
            component.LastAnalyzerPointValue = null;
            component.LastAnalyzedNode = null;
        }
        else if (TryComp<ArtifactComponent>(component.LastAnalyzedArtifact, out var artifact))
        {
            var lastNode = artifact.CurrentNodeId == null
                ? null
                : (ArtifactNode?) _artifact.GetNodeFromId(artifact.CurrentNodeId.Value, artifact).Clone();
            component.LastAnalyzedNode = lastNode;
            component.LastAnalyzerPointValue = _artifact.GetResearchPointValue(component.LastAnalyzedArtifact.Value, artifact);
        }
    }

    private void OnResearchVerb(EntityUid uid, AnalysisConsoleComponent component, GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !component.Portable)
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("bos-scribe-open-designs"),
            Act = () =>
            {
                _research.SyncClientWithServer(uid);
                _ui.OpenUi(uid, ResearchConsoleUiKey.Key, args.User);
            },
        });
    }

    private void OnPairHandheld(EntityUid uid, FieldScannerPairingComponent pairing, InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<ArtifactAnalyzerComponent>(uid, out var scanner) || !scanner.RequiresDeployment ||
            !TryComp<AnalysisConsoleComponent>(args.Used, out var console) || !console.Portable)
            return;

        args.Handled = true;
        void Notify(string message) => _popup.PopupEntity(Loc.GetString(message), uid, args.User);

        if (!_access.IsAllowed(args.User, args.Used))
        {
            Notify("bos-scribe-pair-access");
            return;
        }

        if (!Transform(uid).Anchored || !TryComp<FoldableComponent>(uid, out var foldable) || foldable.IsFolded)
        {
            Notify("bos-scribe-pair-deploy");
            return;
        }

        if (HasOtherPartner(args.Used, console, uid, scanner))
        {
            Notify("bos-scribe-pair-busy");
            return;
        }

        if (!IsScannerReady(args.Used, uid))
        {
            var ports = _deviceLinks.GetSourcePorts(args.Used);
            _deviceLinks.SaveLinks(args.User, args.Used, uid, _deviceLinks.GetDefaults(ports));
        }

        Notify(IsScannerReady(args.Used, uid) ? "bos-scribe-pair-success" : "bos-scribe-pair-failed");
    }

    private void OnScannerFolded(EntityUid uid, ArtifactAnalyzerComponent component, ref FoldedEvent args)
    {
        if (!component.RequiresDeployment)
            return;

        if (!args.IsFolded)
            _transform.AnchorEntity((uid, Transform(uid), MetaData(uid)));
        else if (Transform(uid).Anchored)
            _transform.Unanchor(uid);
    }

    private void OnScannerAnchorChanged(EntityUid uid, ArtifactAnalyzerComponent component, ref AnchorStateChangedEvent args)
    {
        if (!component.RequiresDeployment)
            return;

        if (!args.Anchored)
        {
            if (TryComp<ActiveArtifactAnalyzerComponent>(uid, out var active))
                CancelScan(active.Artifact);
            ResetAnalyzer(uid, component);
        }

        if (component.Console is { } console)
            UpdateUserInterface(console);
    }

    private bool IsScannerReady(EntityUid console, EntityUid? scanner)
    {
        if (scanner is not { } uid || !TryComp<ArtifactAnalyzerComponent>(uid, out var analyzer))
            return false;

        if (!analyzer.RequiresDeployment)
            return true;

        return analyzer.Console == console && Transform(uid).Anchored &&
            (!TryComp<FoldableComponent>(uid, out var foldable) || !foldable.IsFolded) &&
            TryComp<DeviceLinkSourceComponent>(console, out var source) &&
            _deviceLinks.GetLinks(console, uid, source).Count > 0;
    }

    private void OnMapInit(EntityUid uid, ArtifactAnalyzerComponent component, MapInitEvent args)
    {
        if (!TryComp<DeviceLinkSinkComponent>(uid, out var sink))
            return;

        foreach (var source in sink.LinkedSources)
        {
            if (!TryComp<AnalysisConsoleComponent>(source, out var analysis) ||
                component.RequiresDeployment != analysis.Portable)
                continue;
            component.Console = source;
            analysis.AnalyzerEntity = uid;
            return;
        }
    }

    private bool HasOtherPartner(EntityUid consoleId, AnalysisConsoleComponent console,
        EntityUid scannerId, ArtifactAnalyzerComponent scanner)
    {
        return console.AnalyzerEntity is { } pad && pad != scannerId && !TerminatingOrDeleted(pad) ||
               scanner.Console is { } handheld && handheld != consoleId && !TerminatingOrDeleted(handheld);
    }

    private void OnLinkAttempt(EntityUid uid, AnalysisConsoleComponent component, LinkAttemptEvent args)
    {
        if (!TryComp<ArtifactAnalyzerComponent>(args.Sink, out var analyzer) ||
            !component.Portable && !analyzer.RequiresDeployment)
            return;

        if (component.Portable != analyzer.RequiresDeployment ||
            HasOtherPartner(uid, component, args.Sink, analyzer))
            args.Cancel();
    }

    private void OnNewLink(EntityUid uid, AnalysisConsoleComponent component, NewLinkEvent args)
    {
        if (!TryComp<ArtifactAnalyzerComponent>(args.Sink, out var analyzer))
            return;

        if (args.SourcePort != component.LinkingPort ||
            analyzer.RequiresDeployment != component.Portable)
            return;

        component.AnalyzerEntity = args.Sink;
        analyzer.Console = uid;

        UpdateUserInterface(uid, component);
    }

    private void OnPortDisconnected(EntityUid uid, AnalysisConsoleComponent component, PortDisconnectedEvent args)
    {
        if (args.Port == component.LinkingPort && component.AnalyzerEntity != null)
        {
            if (TryComp<ArtifactAnalyzerComponent>(component.AnalyzerEntity, out var analyzer) && analyzer.Console == uid)
            {
                if (component.Portable && TryComp<ActiveArtifactAnalyzerComponent>(component.AnalyzerEntity, out var active))
                    CancelScan(active.Artifact);
                analyzer.Console = null;
            }
            component.AnalyzerEntity = null;
        }

        UpdateUserInterface(uid, component);
    }

    private void UpdateUserInterface(EntityUid uid, AnalysisConsoleComponent? component = null)
    {
        if (!Resolve(uid, ref component, false))
            return;

        EntityUid? artifact = null;
        FormattedMessage? msg = null;
        TimeSpan? totalTime = null;
        var canScan = false;
        var canPrint = false;
        var points = 0;
        EntityUid? containmentTarget = null;
        var earned = 0;
        var threshold = 0;
        var contained = false;
        RelicNodeInfo[] nodes = [];
        int? currentNode = null;

        var analyzerConnected = IsScannerReady(uid, component.AnalyzerEntity);
        if (analyzerConnected && TryComp<ArtifactAnalyzerComponent>(component.AnalyzerEntity, out var analyzer))
        {
            artifact = analyzer.LastAnalyzedArtifact;
            msg = GetArtifactScanMessage(analyzer);
            totalTime = analyzer.AnalysisDuration;
            if (TryComp<ItemPlacerComponent>(component.AnalyzerEntity, out var placer))
                canScan = placer.PlacedEntities.Any();
            canPrint = analyzer.ReadyToPrint;

            // the artifact that's actually on the scanner right now.
            if (GetArtifactForAnalysis(component.AnalyzerEntity, placer) is {} current &&
                TryComp<ArtifactComponent>(current, out var currentArtifact))
            {
                points = _artifact.GetResearchPointValue(current, currentArtifact);
                contained = currentArtifact.Contained;
                canScan &= !contained;
                if (component.Portable && HasComp<ScribeRelicComponent>(current))
                {
                    containmentTarget = current;
                    currentNode = currentArtifact.CurrentNodeId;
                    nodes = currentArtifact.NodeTree.Select(node =>
                    {
                        var parent = currentArtifact.NodeTree.FirstOrDefault(p => p.Depth < node.Depth && node.Edges.Contains(p.Id));
                        var trigger = _prototype.Index(node.Trigger);
                        var effect = _prototype.Index(node.Effect);
                        return new RelicNodeInfo(node.Id, parent?.Id,
                            DescribeNodePart(trigger.ID, trigger.TriggerHint), DescribeNodePart(effect.ID, effect.EffectHint),
                            _artifact.IsResearchPathOpen(node, currentArtifact) && !_artifact.IsResearchNodeSpent(node, currentArtifact),
                            node.Triggered, node.Scanned, currentArtifact.ExtractedNodes?.Contains(node.Id) == true);
                    }).ToArray();
                    earned = currentArtifact.ConsumedPoints;
                    threshold = ContainmentThreshold(current, currentArtifact);
                }
            }
        }

        var serverConnected = TryComp<ResearchClientComponent>(uid, out var client) && client.ConnectedToServer;

        var scanning = TryComp<ActiveArtifactAnalyzerComponent>(component.AnalyzerEntity, out var active);
        var paused = active != null ? active.AnalysisPaused : false;

        var biasDirection = BiasDirection.Up;

        if (TryComp<TraversalDistorterComponent>(component.AnalyzerEntity, out var trav))
            biasDirection = trav.BiasDirection;

        var state = new AnalysisConsoleUpdateState(GetNetEntity(artifact), analyzerConnected, serverConnected,
            canScan, canPrint, msg, scanning, paused, active?.StartTime, active?.AccumulatedRunTime, totalTime, points, biasDirection == BiasDirection.Down)
        {
            ShowContainment = component.Portable,
            ContainmentTarget = GetNetEntity(containmentTarget),
            ExtractedPoints = earned,
            ContainmentThreshold = threshold,
            Contained = contained,
            Nodes = nodes,
            CurrentNode = active?.ResearchNode ?? currentNode,
        };

        _ui.SetUiState(uid, ArtifactAnalzyerUiKey.Key, state);
    }

    /// <summary>
    /// opens the server selection menu.
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="component"></param>
    /// <param name="args"></param>
    private void OnServerSelectionMessage(EntityUid uid, AnalysisConsoleComponent component, AnalysisConsoleServerSelectionMessage args)
    {
        _ui.OpenUi(uid, ResearchClientUiKey.Key, args.Actor);
    }

    /// <summary>
    /// Starts scanning the artifact.
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="component"></param>
    /// <param name="args"></param>
    private void OnScanButton(EntityUid uid, AnalysisConsoleComponent component, AnalysisConsoleScanButtonPressedMessage args)
    {
        StartScan(uid, component, null);
    }

    private void StartScan(EntityUid uid, AnalysisConsoleComponent component, SelectRelicNodeMessage? selection)
    {
        if (component.AnalyzerEntity == null || !IsScannerReady(uid, component.AnalyzerEntity) ||
            HasComp<ActiveArtifactAnalyzerComponent>(component.AnalyzerEntity))
            return;

        var ent = GetArtifactForAnalysis(component.AnalyzerEntity);
        if (ent == null || HasComp<ActiveScannedArtifactComponent>(ent) ||
            TryComp<ArtifactComponent>(ent, out var artifact) && artifact.Contained)
            return;

        if (selection != null)
        {
            if (!component.Portable || GetNetEntity(ent.Value) != selection.Relic ||
                !TryComp<ArtifactComponent>(ent, out var sample) || sample.CurrentNodeId != selection.From ||
                !_artifact.CanScanResearchNode(ent.Value, sample, selection.To))
                return;
        }
        else if (component.Portable && HasComp<ScribeRelicComponent>(ent))
            return;

        var activeComp = EnsureComp<ActiveArtifactAnalyzerComponent>(component.AnalyzerEntity.Value);
        activeComp.StartTime = _timing.CurTime;
        activeComp.AccumulatedRunTime = TimeSpan.Zero;
        activeComp.Artifact = ent.Value;
        activeComp.ResearchNode = selection?.To;

        if (TryComp<ApcPowerReceiverComponent>(component.AnalyzerEntity.Value, out var powa))
            activeComp.AnalysisPaused = !powa.Powered;

        var activeArtifact = EnsureComp<ActiveScannedArtifactComponent>(ent.Value);
        activeArtifact.Scanner = component.AnalyzerEntity.Value;
        UpdateUserInterface(uid, component);
    }

    private string DescribeNodePart(string id, string? hint)
    {
        return Loc.TryGetString("bos-relic-detail-" + id, out var detail)
            ? detail
            : Loc.GetString(hint ?? "bos-relic-detail-unknown");
    }

    private void OnRelicNodeActivated(EntityUid uid, ScribeRelicComponent relic, RelicNodeActivatedEvent ev)
    {
        foreach (var scanner in _lookup.GetEntitiesInRange<ArtifactAnalyzerComponent>(Transform(uid).Coordinates, 2f))
        {
            if (scanner.Comp.Console is {} console && GetArtifactForAnalysis(scanner.Owner) == uid)
                UpdateUserInterface(console);
        }
    }

    private void OnSelectNode(EntityUid uid, AnalysisConsoleComponent console, SelectRelicNodeMessage message)
    {
        StartScan(uid, console, message);
    }

    private void OnPrintButton(EntityUid uid, AnalysisConsoleComponent component, AnalysisConsolePrintButtonPressedMessage args)
    {
        if (component.AnalyzerEntity == null || !IsScannerReady(uid, component.AnalyzerEntity))
            return;

        if (!TryComp<ArtifactAnalyzerComponent>(component.AnalyzerEntity, out var analyzer) ||
            analyzer.LastAnalyzedNode == null ||
            analyzer.LastAnalyzerPointValue == null ||
            !analyzer.ReadyToPrint)
        {
            return;
        }
        analyzer.ReadyToPrint = false;

        var report = Spawn(component.ReportEntityId, Transform(uid).Coordinates);
        _metaSystem.SetEntityName(report, Loc.GetString("analysis-report-title", ("id", analyzer.LastAnalyzedNode.Id)));

        var msg = GetArtifactScanMessage(analyzer);
        if (msg == null)
            return;

        _popup.PopupEntity(Loc.GetString("analysis-console-print-popup"), uid);
        _paper.SetContent(report, msg.ToMarkup());
        UpdateUserInterface(uid, component);
    }

    private FormattedMessage? GetArtifactScanMessage(ArtifactAnalyzerComponent component)
    {
        var msg = new FormattedMessage();
        if (component.LastAnalyzedNode == null)
            return null;

        var n = component.LastAnalyzedNode;

        msg.AddMarkup(Loc.GetString("analysis-console-info-id", ("id", n.Id)));
        msg.PushNewline();
        msg.AddMarkup(Loc.GetString("analysis-console-info-depth", ("depth", n.Depth)));
        msg.PushNewline();

        var activated = n.Triggered
            ? "analysis-console-info-triggered-true"
            : "analysis-console-info-triggered-false";
        msg.AddMarkup(Loc.GetString(activated));
        msg.PushNewline();

        msg.PushNewline();
        var needSecondNewline = false;

        var triggerProto = _prototype.Index<ArtifactTriggerPrototype>(n.Trigger);
        if (triggerProto.TriggerHint != null)
        {
            msg.AddMarkup(Loc.GetString("analysis-console-info-trigger",
                ("trigger", Loc.GetString(triggerProto.TriggerHint))) + "\n");
            needSecondNewline = true;
        }

        var effectproto = _prototype.Index<ArtifactEffectPrototype>(n.Effect);
        if (effectproto.EffectHint != null)
        {
            msg.AddMarkup(Loc.GetString("analysis-console-info-effect",
                ("effect", Loc.GetString(effectproto.EffectHint))) + "\n");
            needSecondNewline = true;
        }

        if (needSecondNewline)
            msg.PushNewline();

        msg.AddMarkup(Loc.GetString("analysis-console-info-edges", ("edges", n.Edges.Count)));
        msg.PushNewline();

        if (component.LastAnalyzerPointValue != null)
            msg.AddMarkup(Loc.GetString("analysis-console-info-value", ("value", component.LastAnalyzerPointValue)));

        return msg;
    }

    /// <summary>
    /// Extracts points from the artifact and updates the server points
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="component"></param>
    /// <param name="args"></param>
    private void OnExtractButton(EntityUid uid, AnalysisConsoleComponent component, AnalysisConsoleExtractButtonPressedMessage args)
    {
        if (component.AnalyzerEntity == null || !IsScannerReady(uid, component.AnalyzerEntity))
            return;

        if (!_research.TryGetClientServer(uid, out var server, out var serverComponent))
            return;

        var artifact = GetArtifactForAnalysis(component.AnalyzerEntity);
        if (artifact == null)
            return;

        var pointValue = _artifact.ExtractResearchPoints(artifact.Value);
        if (pointValue == 0)
            return;

        _research.ModifyServerPoints(server.Value, pointValue, serverComponent);
        if (TryComp<ActiveScannedArtifactComponent>(artifact, out var activeRelic) &&
            TryComp<ActiveArtifactAnalyzerComponent>(activeRelic.Scanner, out var scan) && scan.ResearchNode is {} target &&
            TryComp<ArtifactComponent>(artifact, out var sample) && sample.ExtractedNodes?.Contains(target) == true)
            CancelScan(artifact.Value);

        // Nyano - Summary - Begin modified code block: tie artifacts to glimmer.
        if (TryComp<ArtifactAnalyzerComponent>(component.AnalyzerEntity.Value, out var analyzer) &&
            !analyzer.RequiresDeployment)
        {
            _glimmerSystem.DeltaGlimmerInput(pointValue / analyzer.ExtractRatio);
        }
        // Nyano - End modified code block.

        _audio.PlayPvs(component.ExtractSound, component.AnalyzerEntity.Value, AudioParams.Default.WithVolume(2f));

        _popup.PopupEntity(Loc.GetString("analyzer-artifact-extract-popup"),
            component.AnalyzerEntity.Value, PopupType.Large);

        UpdateUserInterface(uid, component);
    }

    private int ContainmentThreshold(EntityUid uid, ArtifactComponent artifact)
    {
        var lifetimeValue = _artifact.GetLifetimeResearchPointValue(uid, artifact);
        return (int) ((lifetimeValue + 1) / 2);
    }

    private void OnContain(EntityUid uid, AnalysisConsoleComponent console, AnalysisConsoleContainMessage args)
    {
        if (!console.Portable || !IsScannerReady(uid, console.AnalyzerEntity) ||
            !_research.TryGetClientServer(uid, out _, out _) ||
            GetArtifactForAnalysis(console.AnalyzerEntity) is not {} current ||
            GetNetEntity(current) != args.Target || !TryComp<ScribeRelicComponent>(current, out var relic) ||
            !TryComp<ArtifactComponent>(current, out var artifact) || artifact.Contained)
            return;

        var threshold = ContainmentThreshold(current, artifact);
        if (threshold <= 0 || artifact.ConsumedPoints < threshold)
            return;

        EntityManager.System<ScribeRelicSystem>().Contain(current, artifact, relic);
        UpdateUserInterface(uid, console);
    }

    private void OnBiasButton(EntityUid uid, AnalysisConsoleComponent component, AnalysisConsoleBiasButtonPressedMessage args)
    {
        if (component.AnalyzerEntity == null || !IsScannerReady(uid, component.AnalyzerEntity))
            return;

        if (!TryComp<TraversalDistorterComponent>(component.AnalyzerEntity, out var trav))
            return;

        if (!_traversalDistorter.SetState(component.AnalyzerEntity.Value, trav, args.IsDown))
            return;

        UpdateUserInterface(uid, component);
    }

    /// <summary>
    /// Cancels scans if the artifact changes nodes (is activated) during the scan.
    /// </summary>
    private void OnArtifactActivated(EntityUid uid, ActiveScannedArtifactComponent component, ArtifactActivatedEvent args)
    {
        CancelScan(uid);
    }

    /// <summary>
    /// Stops the current scan
    /// </summary>
    [PublicAPI]
    public void CancelScan(EntityUid artifact, ActiveScannedArtifactComponent? component = null, ArtifactAnalyzerComponent? analyzer = null)
    {
        if (!Resolve(artifact, ref component, false))
            return;

        var scanner = component.Scanner;
        if (!scanner.IsValid())
        {
            // Older saves only retain the scanner's reference to its sample.
            var scans = EntityManager.AllEntityQueryEnumerator<ActiveArtifactAnalyzerComponent>();
            while (scans.MoveNext(out var uid, out var active))
            {
                if (active.Artifact != artifact)
                    continue;
                scanner = uid;
                break;
            }
        }

        RemCompDeferred(artifact, component);
        if (!Resolve(scanner, ref analyzer, false))
            return;

        _audio.PlayPvs(component.ScanFailureSound, scanner, AudioParams.Default.WithVolume(3f));
        RemComp<ActiveArtifactAnalyzerComponent>(scanner);
        if (analyzer.Console != null)
            UpdateUserInterface(analyzer.Console.Value);
    }

    /// <summary>
    /// Finishes the current scan.
    /// </summary>
    [PublicAPI]
    public void FinishScan(EntityUid uid, ArtifactAnalyzerComponent? component = null, ActiveArtifactAnalyzerComponent? active = null)
    {
        if (!Resolve(uid, ref component, ref active))
            return;

        if (active.ResearchNode is {} node &&
            (component.Console is not {} console || !IsScannerReady(console, uid) ||
             GetArtifactForAnalysis(uid) != active.Artifact || !TryComp<ArtifactComponent>(active.Artifact, out var sample) ||
             !_artifact.CompleteResearchScan(active.Artifact, sample, node)))
        {
            CancelScan(active.Artifact);
            return;
        }

        component.ReadyToPrint = true;
        _audio.PlayPvs(component.ScanFinishedSound, uid);
        component.LastAnalyzedArtifact = active.Artifact;
        UpdateAnalyzerInformation(uid, component);

        RemComp<ActiveScannedArtifactComponent>(active.Artifact);
        RemComp(uid, active);
        if (component.Console != null)
            UpdateUserInterface(component.Console.Value);
    }

    [PublicAPI]
    public void PauseScan(EntityUid uid, ArtifactAnalyzerComponent? component = null, ActiveArtifactAnalyzerComponent? active = null)
    {
        if (!Resolve(uid, ref component, ref active) || active.AnalysisPaused)
            return;

        active.AnalysisPaused = true;
        // As we pause, we store what was already completed.
        active.AccumulatedRunTime = (_timing.CurTime - active.StartTime) + active.AccumulatedRunTime;

        if (Exists(component.Console))
            UpdateUserInterface(component.Console.Value);
    }

    [PublicAPI]
    public void ResumeScan(EntityUid uid, ArtifactAnalyzerComponent? component = null, ActiveArtifactAnalyzerComponent? active = null)
    {
        if (!Resolve(uid, ref component, ref active) || !active.AnalysisPaused)
            return;

        active.StartTime = _timing.CurTime;
        active.AnalysisPaused = false;

        if (Exists(component.Console))
            UpdateUserInterface(component.Console.Value);
    }

    private void OnItemPlaced(EntityUid uid, ArtifactAnalyzerComponent component, ref ItemPlacedEvent args)
    {
        if (component.Console != null && Exists(component.Console))
            UpdateUserInterface(component.Console.Value);
    }

    private void OnItemRemoved(EntityUid uid, ArtifactAnalyzerComponent component, ref ItemRemovedEvent args)
    {
        // Scanners shouldn't give permanent remove vision to an artifact, and the scanned artifact doesn't have any
        // component to track analyzers that have scanned it for removal if the artifact gets deleted.
        // So we always clear this on removal.
        component.LastAnalyzedArtifact = null;

        // cancel the scan if the artifact moves off the analyzer
        CancelScan(args.OtherEntity);
        if (Exists(component.Console))
            UpdateUserInterface(component.Console.Value);
    }

    private void OnAnalyzeStart(EntityUid uid, ActiveArtifactAnalyzerComponent component, ComponentStartup args)
    {
        if (TryComp<ApcPowerReceiverComponent>(uid, out var powa))
            powa.NeedsPower = true;

        _ambientSound.SetAmbience(uid, true);
    }

    private void OnAnalyzeEnd(EntityUid uid, ActiveArtifactAnalyzerComponent component, ComponentShutdown args)
    {
        if (TryComp<ApcPowerReceiverComponent>(uid, out var powa))
            powa.NeedsPower = false;

        _ambientSound.SetAmbience(uid, false);
    }

    private void OnPowerChanged(EntityUid uid, ActiveArtifactAnalyzerComponent active, ref PowerChangedEvent args)
    {
        if (!args.Powered)
        {
            PauseScan(uid, null, active);
        }
        else
        {
            ResumeScan(uid, null, active);
        }
    }
}

[ByRefEvent]
public readonly record struct ArtifactScanPulseEvent(EntityUid Artifact, int Number);
