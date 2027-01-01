// #Reclamation Project - the window of the Director's private radio channel (user, 2026-12-24): answer an invite, talk
// silently, see who's on it. The Director also invites and removes people here.
using System.Numerics;
using Content.Shared._ReclamationProject.Institute.Director;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Institute.Director;

public sealed class DirectorChannelBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private static readonly Color Soft = Color.FromHex("#9fb8c8");

    private DefaultWindow? _window;
    private BoxContainer? _inviteBox;
    private Label? _inviteText;
    private BoxContainer? _channelBox;
    private Label? _whose;
    private BoxContainer? _members;
    private BoxContainer? _othersBox;
    private BoxContainer? _others;
    private Button? _leave;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("director-channel-title");
        _window.MinSize = new Vector2(400, 200);
        _window.SetSize = new Vector2(440, 520);

        var box = Column(8);
        box.Margin = new Thickness(6);

        // Somebody asks them to join.
        _inviteBox = Column(6);
        _inviteBox.Visible = false;
        _inviteText = new Label();
        _inviteBox.AddChild(_inviteText);
        var answers = Row();
        answers.AddChild(ButtonOf("director-channel-accept", new DirectorChannelAnswerMessage(true)));
        answers.AddChild(ButtonOf("director-channel-decline", new DirectorChannelAnswerMessage(false)));
        _inviteBox.AddChild(answers);
        box.AddChild(_inviteBox);

        _channelBox = Column(6);
        _channelBox.VerticalExpand = true;
        _channelBox.Visible = false;

        _whose = new Label();
        _channelBox.AddChild(_whose);
        _channelBox.AddChild(new Label { Text = Loc.GetString("director-channel-hint"), FontColorOverride = Soft });

        var talk = Row();
        var text = new LineEdit { PlaceHolder = Loc.GetString("director-channel-placeholder"), HorizontalExpand = true };
        void Send()
        {
            if (text.Text.Trim().Length == 0)
                return;
            SendMessage(new DirectorChannelSendMessage(text.Text));
            text.Text = string.Empty;
        }
        text.OnTextEntered += _ => Send();
        var send = new Button { Text = Loc.GetString("director-channel-send") };
        send.OnPressed += _ => Send();
        talk.AddChild(text);
        talk.AddChild(send);
        _channelBox.AddChild(talk);

        _channelBox.AddChild(new Label { Text = Loc.GetString("director-channel-members") });
        _members = List(_channelBox);

        _othersBox = Column(6);
        _othersBox.VerticalExpand = true;
        var top = Row();
        top.AddChild(new Label { Text = Loc.GetString("director-channel-others"), HorizontalExpand = true });
        top.AddChild(ButtonOf("director-channel-refresh", new DirectorChannelRefreshMessage()));
        _othersBox.AddChild(top);
        _othersBox.AddChild(new Label { Text = Loc.GetString("director-channel-others-hint"), FontColorOverride = Soft });
        _others = List(_othersBox);
        _channelBox.AddChild(_othersBox);

        _leave = ButtonOf("director-channel-leave", new DirectorChannelLeaveMessage());
        _channelBox.AddChild(_leave);
        box.AddChild(_channelBox);

        _window.Contents.AddChild(box);
    }

    private static BoxContainer Column(int gap) => new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = gap };

    private static BoxContainer Row() => new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };

    private static BoxContainer List(BoxContainer parent)
    {
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false, MinHeight = 90 };
        var list = Column(2);
        list.HorizontalExpand = true;
        scroll.AddChild(list);
        parent.AddChild(scroll);
        return list;
    }

    private Button ButtonOf(string text, BoundUserInterfaceMessage message)
    {
        var button = new Button { Text = Loc.GetString(text) };
        button.OnPressed += _ => SendMessage(message);
        return button;
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not DirectorChannelBoundUiState s || _inviteBox == null || _inviteText == null || _channelBox == null ||
            _whose == null || _members == null || _othersBox == null || _others == null || _leave == null)
            return;

        _inviteBox.Visible = s.InvitedBy != null;
        _inviteText.Text = Loc.GetString(s.On && !s.Own ? "director-channel-invite-switch" : "director-channel-invite", ("name", s.InvitedBy ?? string.Empty));
        _channelBox.Visible = s.On;
        _whose.Text = s.Own ? Loc.GetString("director-channel-own") : Loc.GetString("director-channel-whose", ("name", s.Leader));
        _othersBox.Visible = s.Own;
        _leave.Visible = !s.Own;

        Fill(_members, s.Members, "director-channel-nobody", s.Own ? "director-channel-remove" : null, p => new DirectorChannelRemoveMessage(p));
        Fill(_others, s.Others, "director-channel-others-nobody", "director-channel-invite-button", p => new DirectorChannelInviteMessage(p));
    }

    private void Fill(BoxContainer list, List<DirectorChannelPerson> people, string nobody, string? button, Func<NetEntity, BoundUserInterfaceMessage> message)
    {
        list.RemoveAllChildren();
        foreach (var person in people)
        {
            var row = Row();
            row.AddChild(new Label { Text = person.Name, HorizontalExpand = true, ClipText = true });
            if (button != null)
                row.AddChild(ButtonOf(button, message(person.Entity)));
            list.AddChild(row);
        }
        if (people.Count == 0)
            list.AddChild(new Label { Text = Loc.GetString(nobody), FontColorOverride = Soft });
    }
}
