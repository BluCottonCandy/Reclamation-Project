// #Reclamation Project - the Director's private radio channel (user, 2026-12-24). See DirectorChannel.cs in Content.Shared.
using System.Linq;
using Content.Server.Chat.Systems;
using Content.Server.Language;
using Content.Server.Mind;
using Content.Server.Radio;
using Content.Server.Radio.Components;
using Content.Server.Radio.EntitySystems;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.IdentityManagement;
using Content.Shared.Language;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Institute.Director;

/// <summary>Someone talks on a radio channel in chat. Handled = it was sent without saying anything out loud.</summary>
[ByRefEvent]
public record struct SilentRadioEvent(RadioChannelPrototype Channel, string Message, LanguagePrototype Language)
{
    public bool Handled;
}

public sealed class DirectorChannelSystem : EntitySystem
{
    public const string ChannelId = "InstituteDirectorPrivate";
    public const int MaxLength = 256;

    /// <summary>The Institute can be invited anywhere. Anyone else has to be handed an earpiece.</summary>
    public const float HandRange = 3f;

    private static readonly TimeSpan InviteTime = TimeSpan.FromMinutes(2);

    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly DirectorDisguiseSystem _disguise = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly LanguageSystem _language = default!;
    [Dependency] private readonly MindSystem _minds = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly RadioSystem _radio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DirectorChannelComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DirectorChannelComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DirectorChannelComponent, OpenDirectorChannelEvent>(OnOpen);
        SubscribeLocalEvent<DirectorChannelComponent, SilentRadioEvent>(OnChat);
        SubscribeLocalEvent<DirectorChannelComponent, EntitySpokeRadioEmoteEvent>(OnEmote);
        SubscribeLocalEvent<RadioReceiveAttemptEvent>(OnReceiveAttempt);

        SubscribeLocalEvent<DirectorChannelComponent, DirectorChannelRefreshMessage>((ent, comp, _) => SendState((ent, comp)));
        SubscribeLocalEvent<DirectorChannelComponent, DirectorChannelSendMessage>((ent, comp, args) => Say((ent, comp), args.Text));
        SubscribeLocalEvent<DirectorChannelComponent, DirectorChannelAnswerMessage>((ent, comp, args) => Answer((ent, comp), args.Join));
        SubscribeLocalEvent<DirectorChannelComponent, DirectorChannelLeaveMessage>((ent, comp, _) => Leave((ent, comp)));
        SubscribeLocalEvent<DirectorChannelComponent, DirectorChannelInviteMessage>((ent, comp, args) =>
        {
            if (TryGetEntity(args.Target, out var target))
                Invite((ent, comp), target.Value);
            SendState((ent, comp));
        });
        SubscribeLocalEvent<DirectorChannelComponent, DirectorChannelRemoveMessage>((ent, comp, args) =>
        {
            if (TryGetEntity(args.Target, out var target))
                Remove((ent, comp), target.Value);
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextCheck)
            return;
        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(1);

        foreach (var ent in All(c => c.InvitedBy != null && c.InviteEnds <= _timing.CurTime))
            Answer(ent, false);
    }

    private void OnMapInit(Entity<DirectorChannelComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.Action, ent.Comp.ActionProto);
        _ui.SetUi(ent.Owner, DirectorChannelUiKey.Key, new InterfaceData("DirectorChannelBoundUserInterface"));
        if (ent.Comp.Leads)
            Join(ent, ent.Owner);
    }

    private void OnShutdown(Entity<DirectorChannelComponent> ent, ref ComponentShutdown args)
    {
        // Without its Director a channel is gone.
        foreach (var other in All(c => c.Channel == ent.Owner || c.InvitedBy == ent.Owner))
        {
            if (other.Owner == ent.Owner || TerminatingOrDeleted(other))
                continue;
            if (other.Comp.InvitedBy == ent.Owner)
                other.Comp.InvitedBy = null;
            if (other.Comp.Channel == ent.Owner)
            {
                Tell(other, "director-channel-gone");
                other.Comp.Channel = null;
            }
            Settle(other);
        }

        if (TerminatingOrDeleted(ent))
            return;

        _actions.RemoveAction(ent.Owner, ent.Comp.Action);
        if (ent.Comp.Action is { } action && !TerminatingOrDeleted(action))
            QueueDel(action);
        _ui.CloseUi(ent.Owner, DirectorChannelUiKey.Key);
        TakeRadio(ent);
    }

    private void OnOpen(Entity<DirectorChannelComponent> ent, ref OpenDirectorChannelEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, DirectorChannelUiKey.Key, ent.Owner);
        SendState(ent);
    }

    #region Radio

    private void GiveRadio(Entity<DirectorChannelComponent> ent)
    {
        if (!HasComp<IntrinsicRadioReceiverComponent>(ent))
        {
            AddComp<IntrinsicRadioReceiverComponent>(ent);
            ent.Comp.AddedReceiver = true;
        }
        if (!HasComp<ActiveRadioComponent>(ent))
        {
            AddComp<ActiveRadioComponent>(ent);
            ent.Comp.AddedActive = true;
        }
        Comp<ActiveRadioComponent>(ent).Channels.Add(ChannelId);
    }

    private void TakeRadio(Entity<DirectorChannelComponent> ent)
    {
        if (TryComp<ActiveRadioComponent>(ent, out var active))
        {
            active.Channels.Remove(ChannelId);
            if (ent.Comp.AddedActive && active.Channels.Count == 0 && !active.ReceiveAllChannels)
                RemComp<ActiveRadioComponent>(ent);
        }
        // Another built-in radio, like the Institute's, may be counting on it by now.
        if (ent.Comp.AddedReceiver && !HasComp<ActiveRadioComponent>(ent) && !HasComp<IntrinsicRadioTransmitterComponent>(ent))
            RemComp<IntrinsicRadioReceiverComponent>(ent);
        ent.Comp.AddedReceiver = ent.Comp.AddedActive = false;
    }

    /// <summary>
    /// Only people on the same Director's channel hear it. That keeps out everything that hears all channels, except
    /// ghosts (staff listen that way).
    /// </summary>
    private void OnReceiveAttempt(ref RadioReceiveAttemptEvent args)
    {
        if (args.Channel.ID != ChannelId || HasComp<GhostComponent>(args.RadioReceiver))
            return;

        if (!TryComp<DirectorChannelComponent>(args.RadioSource, out var from) || from.Channel is not { } channel ||
            CompOrNull<DirectorChannelComponent>(args.RadioReceiver)?.Channel != channel)
            args.Cancelled = true;
    }

    /// <summary>":d" in chat.</summary>
    private void OnChat(Entity<DirectorChannelComponent> ent, ref SilentRadioEvent args)
    {
        if (args.Channel.ID != ChannelId || ent.Comp.Channel == null)
            return;

        args.Handled = true;
        Say(ent, args.Message, args.Language);
    }

    private void OnEmote(Entity<DirectorChannelComponent> ent, ref EntitySpokeRadioEmoteEvent args)
    {
        if (args.Channel?.ID != ChannelId || ent.Comp.Channel == null)
            return;

        _radio.SendRadioEmote(ent, args.EmoteText, args.Channel, ent, args.Language);
        args.Channel = null;
    }

    public bool Say(Entity<DirectorChannelComponent> ent, string text, LanguagePrototype? language = null)
    {
        text = text.Trim();
        if (ent.Comp.Channel == null || text.Length == 0 || !_blocker.CanSpeak(ent))
            return false;
        if (text.Length > MaxLength)
            text = text[..MaxLength];

        language ??= _language.GetLanguage(ent.Owner);
        text = _chat.TransformSpeech(ent, text, language);
        if (text.Length == 0)
            return false;

        _radio.SendRadioMessage(ent, text, ChannelId, ent, language: language);
        return true;
    }

    #endregion

    #region Members

    private List<Entity<DirectorChannelComponent>> All(Func<DirectorChannelComponent, bool> which)
    {
        var list = new List<Entity<DirectorChannelComponent>>();
        var query = AllEntityQuery<DirectorChannelComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (which(comp))
                list.Add((uid, comp));
        }
        return list;
    }

    private void Tell(EntityUid uid, string text, string? name = null) =>
        _popup.PopupEntity(Loc.GetString(text, ("name", name ?? string.Empty)), uid, uid, PopupType.Medium);

    /// <summary>
    /// What a viewer calls somebody. The Institute knows its own people, disguised or not. Anyone else is only the name on
    /// their ID or how they look, so nobody's real name leaks out.
    /// </summary>
    public string NameFor(EntityUid viewer, EntityUid uid) =>
        InstituteTechSystem.KnowsTech(viewer, EntityManager) && InstituteTechSystem.KnowsTech(uid, EntityManager)
            ? _disguise.InstituteName(uid)
            : Identity.Name(uid, EntityManager, viewer);

    public bool CanInvite(Entity<DirectorChannelComponent> leader, EntityUid target)
    {
        if (target == leader.Owner || !OnOwnChannel(leader) || TerminatingOrDeleted(target) || HasComp<GhostComponent>(target) ||
            !TryComp<MobStateComponent>(target, out var state) || _mobs.IsDead(target, state) || !_minds.TryGetMind(target, out _, out _) ||
            CompOrNull<DirectorChannelComponent>(target)?.Channel == leader.Owner)
            return false;

        return InstituteTechSystem.KnowsTech(target, EntityManager) || _examine.InRangeUnOccluded(leader.Owner, target, HandRange);
    }

    private static bool OnOwnChannel(Entity<DirectorChannelComponent> ent) => ent.Comp.Leads && ent.Comp.Channel == ent.Owner;

    public List<DirectorChannelPerson> Invitable(Entity<DirectorChannelComponent> leader)
    {
        var list = new List<DirectorChannelPerson>();
        if (!OnOwnChannel(leader))
            return list;

        var query = EntityQueryEnumerator<MindContainerComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (CanInvite(leader, uid))
                list.Add(new DirectorChannelPerson(GetNetEntity(uid), NameFor(leader, uid)));
        }
        return list.OrderBy(p => p.Name).ToList();
    }

    public bool Invite(Entity<DirectorChannelComponent> leader, EntityUid target)
    {
        if (!CanInvite(leader, target))
            return false;

        var comp = EnsureComp<DirectorChannelComponent>(target);
        comp.InvitedBy = leader.Owner;
        comp.InviteEnds = _timing.CurTime + InviteTime;
        Tell(target, "director-channel-invited", NameFor(target, leader));
        Tell(leader, "director-channel-invite-sent", NameFor(leader, target));
        _ui.OpenUi(target, DirectorChannelUiKey.Key, target);
        SendState((target, comp));
        return true;
    }

    public bool Answer(Entity<DirectorChannelComponent> ent, bool join)
    {
        if (ent.Comp.InvitedBy is not { } inviter)
            return false;

        ent.Comp.InvitedBy = null;
        var open = TryComp<DirectorChannelComponent>(inviter, out var leader) && OnOwnChannel((inviter, leader));
        if (!join || !open)
        {
            if (join)
                Tell(ent, "director-channel-gone");
            else if (open)
                Tell(inviter, "director-channel-refused", NameFor(inviter, ent));
            Settle(ent);
            return false;
        }

        var before = ent.Comp.Channel;
        Join(ent, inviter);
        if (before is { } old && old != inviter)
            Refresh(old);
        foreach (var other in All(c => c.Channel == inviter))
        {
            if (other.Owner != ent.Owner)
                Tell(other, "director-channel-joined", NameFor(other, ent));
        }
        Tell(ent, "director-channel-welcome");
        return true;
    }

    private void Join(Entity<DirectorChannelComponent> ent, EntityUid leader)
    {
        ent.Comp.Channel = leader;
        GiveRadio(ent);
        Refresh(leader);
    }

    /// <summary>The Director takes somebody off their channel.</summary>
    public bool Remove(Entity<DirectorChannelComponent> leader, EntityUid target)
    {
        if (target == leader.Owner || !OnOwnChannel(leader) || !TryComp<DirectorChannelComponent>(target, out var comp) ||
            comp.Channel != leader.Owner)
            return false;

        comp.Channel = null;
        Tell(target, "director-channel-removed");
        Settle((target, comp));
        Refresh(leader);
        return true;
    }

    public bool Leave(Entity<DirectorChannelComponent> ent)
    {
        if (ent.Comp.Channel is not { } leader || leader == ent.Owner)
            return false;

        ent.Comp.Channel = null;
        Tell(ent, "director-channel-left");
        Tell(leader, "director-channel-left-other", NameFor(leader, ent));
        Settle(ent);
        Refresh(leader);
        return true;
    }

    /// <summary>After losing a channel or an invite: a Director goes back to their own channel, anyone else loses the button.</summary>
    private void Settle(Entity<DirectorChannelComponent> ent)
    {
        if (ent.Comp.Channel == null && ent.Comp.Leads)
            Join(ent, ent.Owner);
        else if (ent.Comp.Channel == null && ent.Comp.InvitedBy == null)
            RemComp<DirectorChannelComponent>(ent);
        else
            SendState(ent);
    }

    #endregion

    /// <summary>Update the window of everybody on this channel.</summary>
    private void Refresh(EntityUid leader)
    {
        foreach (var ent in All(c => c.Channel == leader))
            SendState(ent);
    }

    private void SendState(Entity<DirectorChannelComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, DirectorChannelUiKey.Key))
            return;

        var members = new List<DirectorChannelPerson>();
        var leader = string.Empty;
        if (ent.Comp.Channel is { } channel && !TerminatingOrDeleted(channel))
        {
            leader = NameFor(ent, channel);
            members = All(c => c.Channel == channel).Where(m => m.Owner != channel)
                .Select(m => new DirectorChannelPerson(GetNetEntity(m), NameFor(ent, m))).OrderBy(p => p.Name).ToList();
        }

        _ui.SetUiState(ent.Owner, DirectorChannelUiKey.Key, new DirectorChannelBoundUiState(
            ent.Comp.InvitedBy is { } inviter && !TerminatingOrDeleted(inviter) ? NameFor(ent, inviter) : null,
            ent.Comp.Channel != null, OnOwnChannel(ent), leader, members, Invitable(ent)));
    }
}
