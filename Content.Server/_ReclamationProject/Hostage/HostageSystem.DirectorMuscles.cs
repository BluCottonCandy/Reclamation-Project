// #Reclamation Project - what the Director can do to a hostage (user, 2026-12-25):
//   held by the head  = knock them out (3 seconds, they sleep for 30);
//   held by the chest = throw them to the ground (1.5 seconds, they're down for 5 and drop what they hold).
// Both end the hold. Moving, getting hit or the hostage breaking free stops it, like breaking a limb.
using Content.Server.Administration.Logs;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Bed.Sleep;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Popups;
using Content.Shared.StatusEffect;
using Content.Shared.Stunnable;
using Content.Shared.Verbs;

namespace Content.Server._ReclamationProject.Hostage;

public enum HostageKnock : byte
{
    None,
    Out,
    Down,
}

public sealed partial class HostageSystem
{
    public static readonly TimeSpan KnockOutTime = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan KnockDownTime = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan KnockedOutFor = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan KnockedDownFor = TimeSpan.FromSeconds(5);

    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;

    private void InitializeDirectorMuscles()
    {
        SubscribeLocalEvent<HostageHolderComponent, HostageKnockDoAfterEvent>(OnKnockDone);
        SubscribeLocalEvent<HostageButtonsComponent, HostageKnockOutActionEvent>(OnKnockOutAction);
        SubscribeLocalEvent<HostageButtonsComponent, HostageKnockDownActionEvent>(OnKnockDownAction);
    }

    /// <summary>What this holder can do to this hostage right now: the Director's fighting or muscles, and the right grip.</summary>
    public HostageKnock KnockFor(EntityUid holder, EntityUid hostage)
    {
        if (!CanKnock(holder) || !TryComp<CyberHostageComponent>(hostage, out var marker)
            || marker.Holder != holder || !_mobState.IsAlive(hostage))
            return HostageKnock.None;

        return marker.Part switch
        {
            TargetBodyPart.Head => HostageKnock.Out,
            TargetBodyPart.Torso or TargetBodyPart.Groin => HostageKnock.Down,
            _ => HostageKnock.None,
        };
    }

    /// <summary>The Director knows how, with or without their muscles (user, 2026-12-26).</summary>
    private bool CanKnock(EntityUid holder) => HasComp<DirectorMusclesComponent>(holder)
        || TryComp<Content.Shared._ReclamationProject.CloseCombat.CloseCombatComponent>(holder, out var fight) && fight.Skill.Master;

    private void AddKnockVerb(EntityUid user, EntityUid target, ISet<Verb> verbs)
    {
        var knock = KnockFor(user, target);
        if (knock == HostageKnock.None)
            return;

        verbs.Add(new Verb
        {
            Text = Loc.GetString(knock == HostageKnock.Out ? "hostage-verb-knock-out" : "hostage-verb-knock-down"),
            Act = () => StartKnock(user, target),
            Impact = LogImpact.Medium,
            Priority = 1,
        });
    }

    private void OnKnockOutAction(Entity<HostageButtonsComponent> ent, ref HostageKnockOutActionEvent args)
    {
        if (!args.Handled)
            args.Handled = StartKnockOnHostage(ent);
    }

    private void OnKnockDownAction(Entity<HostageButtonsComponent> ent, ref HostageKnockDownActionEvent args)
    {
        if (!args.Handled)
            args.Handled = StartKnockOnHostage(ent);
    }

    private bool StartKnockOnHostage(EntityUid holder)
        => TryComp<HostageHolderComponent>(holder, out var holding) && StartKnock(holder, holding.Hostage);

    public bool StartKnock(EntityUid holder, EntityUid hostage)
    {
        var knock = KnockFor(holder, hostage);
        if (knock == HostageKnock.None)
            return false;

        var knockOut = knock == HostageKnock.Out;
        var doAfter = new DoAfterArgs(EntityManager, holder, knockOut ? KnockOutTime : KnockDownTime, new HostageKnockDoAfterEvent(), holder, hostage)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
            BlockDuplicate = true,
        };
        if (!_doAfter.TryStartDoAfter(doAfter))
            return false;

        _popup.PopupEntity(Loc.GetString(knockOut ? "hostage-knock-out-start" : "hostage-knock-down-start", ("holder", holder)),
            hostage, hostage, PopupType.LargeCaution);
        return true;
    }

    private void OnKnockDone(Entity<HostageHolderComponent> ent, ref HostageKnockDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } hostage)
            return;
        args.Handled = Knock(ent, hostage);
    }

    /// <summary>Knocks the hostage out or down, by how they're held. The hold ends. False if it can't be done to them.</summary>
    public bool Knock(EntityUid holder, EntityUid hostage)
    {
        var knock = KnockFor(holder, hostage);
        if (knock == HostageKnock.None)
            return false;

        var knockOut = knock == HostageKnock.Out;
        if (!_status.CanApplyEffect(hostage, knockOut ? "ForcedSleep" : "KnockedDown"))
        {
            _popup.PopupEntity(Loc.GetString("hostage-knock-fail", ("target", hostage)), hostage, holder, PopupType.MediumCaution);
            return false;
        }

        End(holder, hostage); // they drop where they were held
        if (knockOut)
            _status.TryAddStatusEffect<ForcedSleepingComponent>(hostage, "ForcedSleep", KnockedOutFor, true);
        else
            _stun.TryParalyze(hostage, KnockedDownFor, true);

        _popup.PopupEntity(Loc.GetString(knockOut ? "hostage-knock-out-done" : "hostage-knock-down-done", ("target", hostage)),
            hostage, holder, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString(knockOut ? "hostage-knock-out-victim" : "hostage-knock-down-victim", ("holder", holder)),
            hostage, hostage, PopupType.LargeCaution);
        _adminLog.Add(LogType.Stamina, LogImpact.Medium,
            $"{ToPrettyString(holder):user} knocked their hostage {ToPrettyString(hostage):target} {(knockOut ? "out" : "down")} with Director's Muscles");
        return true;
    }
}
