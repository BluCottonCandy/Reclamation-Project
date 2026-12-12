using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared.Xenoarchaeology.Equipment;

[Serializable, NetSerializable]
public enum ArtifactAnalzyerUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class AnalysisConsoleServerSelectionMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class AnalysisConsoleScanButtonPressedMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class AnalysisConsolePrintButtonPressedMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class AnalysisConsoleExtractButtonPressedMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class AnalysisConsoleContainMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class SelectRelicNodeMessage(NetEntity relic, int from, int to) : BoundUserInterfaceMessage
{
    public readonly NetEntity Relic = relic;
    public readonly int From = from;
    public readonly int To = to;
}

[Serializable, NetSerializable]
public sealed record RelicNodeInfo(int Id, int? Parent, string Activation, string Reaction, bool Available, bool Triggered, bool Scanned, bool Extracted);

[Serializable, NetSerializable]
public enum ScribeRelicVisuals : byte { Contained }

[Serializable, NetSerializable]
public sealed class AnalysisConsoleBiasButtonPressedMessage(bool isDown) : BoundUserInterfaceMessage
{
    public bool IsDown = isDown;
}

[Serializable, NetSerializable]
public sealed class AnalysisConsoleUpdateState(
    NetEntity? artifact,
    bool analyzerConnected,
    bool serverConnected,
    bool canScan,
    bool canPrint,
    FormattedMessage? scanReport,
    bool scanning,
    bool paused,
    TimeSpan? startTime,
    TimeSpan? accumulatedRunTime,
    TimeSpan? totalTime,
    int pointAmount,
    bool isTraversalDown
)
    : BoundUserInterfaceState
{
    public NetEntity? Artifact = artifact;
    public bool AnalyzerConnected = analyzerConnected;
    public bool ServerConnected = serverConnected;
    public bool CanScan = canScan;
    public bool CanPrint = canPrint;
    public FormattedMessage? ScanReport = scanReport;
    public bool Scanning = scanning;
    public bool Paused = paused;
    public TimeSpan? StartTime = startTime;
    public TimeSpan? AccumulatedRunTime = accumulatedRunTime;
    public TimeSpan? TotalTime = totalTime;
    public int PointAmount = pointAmount;
    public bool IsTraversalDown = isTraversalDown;
    public RelicNodeInfo[] Nodes = [];
    public int? CurrentNode;
    public bool ShowContainment;
    public NetEntity? ContainmentTarget;
    public int ExtractedPoints;
    public int ContainmentThreshold;
    public bool Contained;
    public bool CanContain => ServerConnected && ContainmentTarget != null && !Contained &&
        ContainmentThreshold > 0 && ExtractedPoints >= ContainmentThreshold;
}
