using System.Linq;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.Institute.Nanites;
using Content.Server.Administration.Logs;
using Content.Shared._ReclamationProject.Institute.Nanites;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Database;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Institute.Uplink;

// #Reclamation Project - healing nanite control (user, 2026-12-23): the Director and the Division Heads switch the healing
// nanites of Institute members off and on from the network window. Only of people below them, and only somebody of the same
// rank or higher can switch them back on.
public sealed partial class InstituteUplinkSystem
{
    [Dependency] private readonly IAdminLogManager _naniteLog = default!;
    [Dependency] private readonly InstituteOverwatchSystem _overwatch = default!;
    [Dependency] private readonly NaniteRepairSystem _nanites = default!;
    [Dependency] private readonly DirectorDisguiseSystem _disguise = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;

    private const int DirectorRank = 4;
    private const int HeadRank = 1;

    private static int RankOf(string? job) => job switch
    {
        Director => DirectorRank,
        Secretary => 3,
        Adjudicator => 2,
        DivisionHead => HeadRank,
        _ => 0,
    };

    /// <summary>Place in the chain of command. The Director race is a Director in any job.</summary>
    public int InstituteRank(EntityUid body)
    {
        if (_overwatch.IsDirector(body))
            return DirectorRank;
        return _minds.TryGetMind(body, out var mind, out _) && TryComp<InstituteMemberComponent>(mind, out var member)
            ? RankOf(member.Job.Id)
            : 0;
    }

    /// <summary>The Director and Division Heads. The Secretary and the Adjudicator don't have this control.</summary>
    public bool ControlsNanites(EntityUid body) => InstituteRank(body) is DirectorRank or HeadRank;

    /// <summary>An Institute member with nanites who ranks below the viewer.</summary>
    private bool IsNaniteSubject(EntityUid viewer, EntityUid target)
    {
        return viewer != target && ControlsNanites(viewer) && HasComp<NaniteRepairComponent>(target) &&
               _tech.KnowsTech(target) && InstituteRank(target) < InstituteRank(viewer);
    }

    public bool SetNanites(EntityUid viewer, EntityUid target, bool on)
    {
        if (!IsNaniteSubject(viewer, target) || !TryComp<NaniteRepairComponent>(target, out var nanites) ||
            nanites.Enabled == on || on && nanites.OffRank > InstituteRank(viewer))
            return false;

        _nanites.SetEnabled((target, nanites), on, InstituteRank(viewer));
        _naniteLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(viewer):player} switched {(on ? "on" : "off")} the healing nanites of {ToPrettyString(target):target}");
        return true;
    }

    private void OnSetNanites(InstituteSetNanitesEvent msg, EntitySessionEventArgs args)
    {
        if (!TryGetViewer(args.SenderSession, out _, out _) || args.SenderSession.AttachedEntity is not { } viewer ||
            !ControlsNanites(viewer))
            return;

        var targets = new List<EntityUid>();
        if (msg.Target == null)
            targets = NaniteSubjects(viewer);
        else if (TryGetEntity(msg.Target, out var one))
            targets.Add(one.Value);

        var changed = targets.Where(t => SetNanites(viewer, t, msg.On)).ToList();
        SendState(args.SenderSession, changed.Count == 0
            ? Loc.GetString("institute-nanites-none-changed")
            : Loc.GetString(msg.On ? "institute-nanites-done-on" : "institute-nanites-done-off",
                ("who", changed.Count == 1 ? _disguise.InstituteName(changed[0]) : Loc.GetString("institute-nanites-people", ("count", changed.Count)))));
    }

    /// <summary>Everyone below the viewer who has nanites and a player.</summary>
    public List<EntityUid> NaniteSubjects(EntityUid viewer)
    {
        var list = new List<EntityUid>();
        var query = EntityQueryEnumerator<NaniteRepairComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_minds.TryGetMind(uid, out _, out _) && IsNaniteSubject(viewer, uid))
                list.Add(uid);
        }
        return list;
    }

    private void FillNaniteState(InstituteNetworkStateEvent state, ICommonSession session)
    {
        if (session.AttachedEntity is not { } viewer || !ControlsNanites(viewer))
            return;

        state.CanControlNanites = true;
        var rank = InstituteRank(viewer);
        foreach (var uid in NaniteSubjects(viewer))
        {
            var nanites = Comp<NaniteRepairComponent>(uid);
            _minds.TryGetMind(uid, out var mind, out _);
            state.Nanites.Add(new InstituteNaniteEntry
            {
                Body = GetNetEntity(uid),
                Name = _disguise.InstituteName(uid),
                Job = _jobs.MindTryGetJobName(mind),
                On = nanites.Enabled,
                Locked = !nanites.Enabled && nanites.OffRank > rank,
                Emp = nanites.Enabled && !NaniteRepairSystem.Works(nanites),
            });
        }
        state.Nanites = state.Nanites.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
