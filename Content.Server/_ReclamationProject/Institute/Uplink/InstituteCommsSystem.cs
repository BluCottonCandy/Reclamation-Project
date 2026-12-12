// #Reclamation Project - Institute comms built into the uplink implant. While implanted, the body hears and talks on
// the Institute channel (":i"), and gets an "Institute comms" button in the K menu that opens a small window:
// a message box with Send, and a Listening switch. Only the Institute implant grants it.
using Content.Server.Radio.Components;
using Content.Server.Radio.EntitySystems;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Actions;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.Institute.Uplink;

/// <summary>On the Institute uplink implant: the built-in comms.</summary>
[RegisterComponent]
public sealed partial class InstituteCommsComponent : Component
{
    [DataField]
    public string Channel = "InstituteRadio";

    [DataField]
    public string ActionProto = "ActionOpenInstituteComms";

    [DataField] public EntityUid? Action;
    [DataField] public EntityUid? Body;
    [DataField] public bool Listening = true;

    // What this implant added to the body, so removing it takes back only that.
    [DataField] public bool AddedReceiver;
    [DataField] public bool AddedTransmitter;
    [DataField] public bool AddedActive;
}

public sealed class InstituteCommsSystem : EntitySystem
{
    public const int MaxLength = 256;

    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly RadioSystem _radio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteCommsComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<InstituteCommsComponent, EntGotRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<InstituteCommsComponent, OpenInstituteCommsEvent>(OnOpen);
        SubscribeLocalEvent<InstituteCommsComponent, InstituteCommsSendMessage>(OnSend);
        SubscribeLocalEvent<InstituteCommsComponent, InstituteCommsListenMessage>(OnListen);
    }

    private void OnImplanted(Entity<InstituteCommsComponent> ent, ref ImplantImplantedEvent args)
    {
        if (args.Implanted is not { } body)
            return;

        ent.Comp.Body = body;
        if (!HasComp<IntrinsicRadioReceiverComponent>(body))
        {
            AddComp<IntrinsicRadioReceiverComponent>(body);
            ent.Comp.AddedReceiver = true;
        }

        if (!TryComp<IntrinsicRadioTransmitterComponent>(body, out var transmitter))
        {
            transmitter = AddComp<IntrinsicRadioTransmitterComponent>(body);
            transmitter.Channels.Clear();
            ent.Comp.AddedTransmitter = true;
        }
        transmitter.Channels.Add(ent.Comp.Channel);

        if (!HasComp<ActiveRadioComponent>(body))
            ent.Comp.AddedActive = true;
        SetListening(ent, ent.Comp.Listening);

        _ui.SetUi(ent.Owner, InstituteCommsUiKey.Key, new InterfaceData("InstituteCommsBoundUserInterface"));
        _actions.AddAction(body, ref ent.Comp.Action, ent.Comp.ActionProto, ent);
    }

    private void OnRemoved(Entity<InstituteCommsComponent> ent, ref EntGotRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ImplanterComponent.ImplantSlotId || ent.Comp.Body is not { } body)
            return;

        _ui.CloseUi(ent.Owner, InstituteCommsUiKey.Key);
        if (ent.Comp.Action is { } action)
        {
            _actions.RemoveAction(body, action);
            if (!TerminatingOrDeleted(action))
                QueueDel(action);
            ent.Comp.Action = null;
        }

        if (!TerminatingOrDeleted(body))
        {
            if (TryComp<IntrinsicRadioTransmitterComponent>(body, out var transmitter))
            {
                transmitter.Channels.Remove(ent.Comp.Channel);
                if (ent.Comp.AddedTransmitter && transmitter.Channels.Count == 0)
                    RemComp<IntrinsicRadioTransmitterComponent>(body);
            }

            if (TryComp<ActiveRadioComponent>(body, out var active))
            {
                active.Channels.Remove(ent.Comp.Channel);
                if (ent.Comp.AddedActive && active.Channels.Count == 0)
                    RemComp<ActiveRadioComponent>(body);
            }

            if (ent.Comp.AddedReceiver && !HasComp<ActiveRadioComponent>(body))
                RemComp<IntrinsicRadioReceiverComponent>(body);
        }

        ent.Comp.Body = null;
        ent.Comp.AddedReceiver = ent.Comp.AddedTransmitter = ent.Comp.AddedActive = false;
    }

    private void OnOpen(Entity<InstituteCommsComponent> ent, ref OpenInstituteCommsEvent args)
    {
        if (args.Handled || ent.Comp.Body != args.Performer)
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, InstituteCommsUiKey.Key, args.Performer);
        UpdateUi(ent);
    }

    private void OnSend(Entity<InstituteCommsComponent> ent, ref InstituteCommsSendMessage args)
    {
        if (ent.Comp.Body is not { } body || args.Actor != body)
            return;

        var text = args.Text.Trim();
        if (text.Length == 0)
            return;
        if (text.Length > MaxLength)
            text = text[..MaxLength];

        _radio.SendRadioMessage(body, text, ent.Comp.Channel, ent.Owner);
    }

    private void OnListen(Entity<InstituteCommsComponent> ent, ref InstituteCommsListenMessage args)
    {
        if (ent.Comp.Body is not { } body || args.Actor != body)
            return;

        SetListening(ent, args.Listening);
        UpdateUi(ent);
    }

    /// <summary>Hear the Institute channel or not. Talking on it (":i" or the window) works either way.</summary>
    public void SetListening(Entity<InstituteCommsComponent> ent, bool listening)
    {
        ent.Comp.Listening = listening;
        if (ent.Comp.Body is not { } body)
            return;

        var active = EnsureComp<ActiveRadioComponent>(body);
        if (listening)
            active.Channels.Add(ent.Comp.Channel);
        else
            active.Channels.Remove(ent.Comp.Channel);
    }

    private void UpdateUi(Entity<InstituteCommsComponent> ent)
    {
        _ui.SetUiState(ent.Owner, InstituteCommsUiKey.Key, new InstituteCommsBoundUiState(ent.Comp.Listening));
    }
}
