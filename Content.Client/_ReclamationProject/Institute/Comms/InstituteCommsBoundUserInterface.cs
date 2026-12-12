// #Reclamation Project - the Institute comms window: a message box with Send, and a Listening switch.
using Content.Shared._ReclamationProject.Institute.Uplink;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Institute.Comms;

public sealed class InstituteCommsBoundUserInterface : BoundUserInterface
{
    private DefaultWindow? _window;
    private LineEdit? _input;
    private CheckBox? _listen;

    public InstituteCommsBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("institute-comms-title");
        _window.MinSize = new System.Numerics.Vector2(360, 130);

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, Margin = new Thickness(6) };
        box.AddChild(new Label { Text = Loc.GetString("institute-comms-hint"), FontColorOverride = Color.FromHex("#9fb8c8") });

        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        _input = new LineEdit { HorizontalExpand = true, PlaceHolder = Loc.GetString("institute-comms-placeholder") };
        var send = new Button { Text = Loc.GetString("institute-comms-send") };
        _input.OnTextEntered += _ => Send();
        send.OnPressed += _ => Send();
        row.AddChild(_input);
        row.AddChild(send);
        box.AddChild(row);

        _listen = new CheckBox { Text = Loc.GetString("institute-comms-listening"), Pressed = true };
        _listen.OnToggled += args => SendMessage(new InstituteCommsListenMessage(args.Pressed));
        box.AddChild(_listen);

        _window.Contents.AddChild(box);
        _input.GrabKeyboardFocus();
    }

    private void Send()
    {
        if (_input == null || string.IsNullOrWhiteSpace(_input.Text))
            return;

        SendMessage(new InstituteCommsSendMessage(_input.Text));
        _input.Clear();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is InstituteCommsBoundUiState s && _listen != null)
            _listen.Pressed = s.Listening;
    }
}
