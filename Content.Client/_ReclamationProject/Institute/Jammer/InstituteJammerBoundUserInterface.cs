// #Reclamation Project - the signal jammer's window on Institute tablets (user, 2026-12-25).
using System.Numerics;
using Content.Shared._ReclamationProject.Institute.Jammer;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Institute.Jammer;

public sealed class InstituteJammerBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private static readonly Color Soft = Color.FromHex("#9fb8c8");
    private static readonly Color Running = Color.FromHex("#7CFC9A");

    private Label? _status;
    private Button? _toggle;
    private BoxContainer? _settings;
    private Label? _cell;
    private ProgressBar? _charge;
    private Button? _eject;
    private bool _on;

    protected override void Open()
    {
        base.Open();

        var window = this.CreateWindow<DefaultWindow>();
        window.Title = Loc.GetString("institute-jammer-title");
        window.MinSize = window.SetSize = new Vector2(500, 370);

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8, Margin = new Thickness(6) };
        _status = new Label();
        box.AddChild(_status);
        box.AddChild(new Label { Text = Loc.GetString("institute-jammer-hint"), FontColorOverride = Soft });

        _toggle = new Button { MinHeight = 36 };
        _toggle.OnPressed += _ => SendMessage(new InstituteJammerToggleMessage(!_on));
        box.AddChild(_toggle);

        box.AddChild(new Label { Text = Loc.GetString("institute-jammer-range") });
        _settings = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        box.AddChild(_settings);

        _cell = new Label();
        box.AddChild(_cell);
        _charge = new ProgressBar { MinValue = 0, MaxValue = 1, MinHeight = 14 };
        box.AddChild(_charge);
        _eject = new Button { Text = Loc.GetString("institute-jammer-eject"), HorizontalAlignment = Control.HAlignment.Left };
        _eject.OnPressed += _ => SendMessage(new InstituteJammerEjectMessage());
        box.AddChild(_eject);

        window.Contents.AddChild(box);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not InstituteJammerBuiState s || _status == null || _toggle == null || _settings == null || _cell == null ||
            _charge == null || _eject == null)
            return;

        _on = s.On;
        _status.Text = Loc.GetString(s.On ? "institute-jammer-status-on" : "institute-jammer-status-off");
        _status.FontColorOverride = s.On ? Running : Soft;
        _toggle.Text = Loc.GetString(s.On ? "institute-jammer-turn-off" : "institute-jammer-turn-on");
        _toggle.Disabled = !s.On && s.SecondsLeft <= 0;

        _settings.RemoveAllChildren();
        for (var i = 0; i < s.Settings.Count; i++)
        {
            var index = i;
            var button = new Button
            {
                Text = Loc.GetString("institute-jammer-setting", ("name", s.Settings[i].Name), ("range", (int) s.Settings[i].Range)),
                ToggleMode = true,
                Pressed = i == s.Setting,
                HorizontalExpand = true,
            };
            button.OnPressed += _ => SendMessage(new InstituteJammerSettingMessage(index));
            _settings.AddChild(button);
        }

        _charge.Visible = _eject.Visible = s.Charge != null;
        _charge.Value = s.Charge ?? 0f;
        _cell.Text = s.Charge is { } charge
            ? Loc.GetString("institute-jammer-cell", ("percent", (int) (charge * 100)), ("minutes", s.SecondsLeft / 60), ("seconds", s.SecondsLeft % 60))
            : Loc.GetString("institute-jammer-cell-none");
    }
}
