using System;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Text;
using Content.Server.NPC.HTN;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;

namespace Content.Server.Entry;

[CVarDefs]
public static class SlowTickCVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("reclamation.slow_ticks", false, CVar.SERVERONLY);
}

/// <summary>
/// Temporary, server-only sampling. No history beyond the previous interval
/// and Robust's existing profiler ring. Uses real time even during game lag.
/// </summary>
internal sealed class SlowTickDiagnostics
{
    private readonly IConfigurationManager _cfg = IoCManager.Resolve<IConfigurationManager>();
    private readonly ProfManager _prof = IoCManager.Resolve<ProfManager>();
    private readonly IGameTiming _time = IoCManager.Resolve<IGameTiming>();
    private readonly INetManager _net = IoCManager.Resolve<INetManager>();
    private readonly IEntityManager _entities = IoCManager.Resolve<IEntityManager>();
    private readonly ISawmill _log = IoCManager.Resolve<ILogManager>().GetSawmill("slowtick");

    private bool _active;
    private bool _ownsProfiler;
    private long _started;
    private long _lastReport;
    private long _previous;
    private long _post;
    private long _offset;
    private TimeSpan _pause;
    private NetworkStats _traffic;
    private uint _tick;

    public void BeforeTick()
    {
        if (!_cfg.GetCVar(SlowTickCVars.Enabled))
        {
            if (_active)
                Stop();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (!_active)
        {
            _started = now;
            _active = true;
            _ownsProfiler = !_prof.IsEnabled;
            if (_ownsProfiler)
                _cfg.SetCVar(Robust.Shared.CVars.ProfEnabled, true);
        }
        else if (Stopwatch.GetElapsedTime(_started, now) >= TimeSpan.FromHours(24))
        {
            Stop();
            _cfg.SetCVar(SlowTickCVars.Enabled, false);
            return;
        }
        else
        {
            var interval = Stopwatch.GetElapsedTime(_previous, now).TotalMilliseconds;
            var budget = _time.TickPeriod.TotalMilliseconds;
            if (interval >= Math.Max(100, 2 * budget) &&
                (_lastReport == 0 || Stopwatch.GetElapsedTime(_lastReport, now).TotalSeconds >= 30))
            {
                _lastReport = now;
                Report(interval, budget);
            }
        }

        _tick = _time.CurTick.Value;
        _traffic = _net.Statistics;
        _pause = GC.GetTotalPauseDuration();
        _offset = _prof.Buffer.LogWriteOffset;
        _post = 0;
        _previous = Stopwatch.GetTimestamp();
    }

    public void AfterTick()
    {
        if (_active)
            _post = Stopwatch.GetTimestamp();
    }

    private void Stop()
    {
        _active = false;
        if (_ownsProfiler)
            _cfg.SetCVar(Robust.Shared.CVars.ProfEnabled, false);
    }

    private void Report(double interval, double budget)
    {
        var engine = _post == 0 ? -1 : Stopwatch.GetElapsedTime(_previous, _post).TotalMilliseconds;
        var gc = (GC.GetTotalPauseDuration() - _pause).TotalMilliseconds;
        var net = _net.Statistics;
        var message = FormattableString.Invariant(
            $"tick={_tick} interval={interval:F1}ms budget={budget:F1}ms preToPost={engine:F1}ms GC={gc:F1}ms entities={_entities.EntityCount} HTN={_entities.Count<HTNComponent>()} packetsIn/Out={net.ReceivedPackets - _traffic.ReceivedPackets}/{net.SentPackets - _traffic.SentPackets} bytesIn/Out={net.ReceivedBytes - _traffic.ReceivedBytes}/{net.SentBytes - _traffic.SentBytes} topUpdates={TopUpdates()}");
        if (Encoding.UTF8.GetByteCount(message) <= 1000)
            _log.Warning(message);
    }

    private string TopUpdates()
    {
        ref var ring = ref _prof.Buffer;
        var end = ring.LogWriteOffset;
        if (!_prof.IsEnabled || end < _offset || end - _offset > ring.LogBuffer.Length)
            return "unavailable";

        // Read only on a report. Never copy the ring or retain engine samples.
        Span<(int Id, float Seconds)> top = stackalloc (int, float)[3];
        top.Clear();
        for (var i = _offset; i < end; i++)
        {
            ref readonly var entry = ref ring.Log(i);
            if (entry.Type != ProfLogType.Value ||
                entry.Value.Value.Type != ProfValueType.TimeAllocSample)
                continue;

            var seconds = entry.Value.Value.TimeAllocSample.Time;
            if (seconds <= top[2].Seconds ||
                !_prof.GetString(entry.Value.StringId).EndsWith("System", StringComparison.Ordinal))
                continue;

            var slot = 2;
            while (slot > 0 && seconds > top[slot - 1].Seconds)
            {
                top[slot] = top[slot - 1];
                slot--;
            }
            top[slot] = (entry.Value.StringId, seconds);
        }

        var result = new StringBuilder();
        foreach (var sample in top)
        {
            if (sample.Seconds <= 0)
                break;
            if (result.Length > 0)
                result.Append(',');
            var name = _prof.GetString(sample.Id);
            result.Append(name, 0, Math.Min(name.Length, 60));
            result.Append(FormattableString.Invariant($"={sample.Seconds * 1000:F2}ms"));
        }
        return result.Length == 0 ? "none" : result.ToString();
    }
}
