using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._ReclamationProject.Bombs;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;
using G = Content.Shared._ReclamationProject.Bombs.BombGeometry;

namespace Content.Client._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - defusing window: clock, step, mistakes, the bomb's inside and the buttons for the step.</summary>
public sealed class BombDefuseWindow : FancyWindow
{
    public readonly BombDefuseCanvas Canvas = new();
    public event Action<int, bool>? OnWire;
    public event Action<int[]>? OnCode;

    private readonly Label _clock = new() { MinWidth = 90, StyleClasses = { "LabelHeading" } };
    private readonly Label _step = new() { HorizontalExpand = true };
    private readonly Label _mistakes = new();
    private readonly RichTextLabel _message = new() { MinHeight = 44, MaxWidth = 640, HorizontalAlignment = HAlignment.Left };
    private readonly Button _tester = new() { ToggleMode = true, Text = Loc.GetString("bomb-defuse-tester"), HorizontalAlignment = HAlignment.Left };
    private readonly BoxContainer _keys = new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
    private float _left;
    private float _speed = 1f;
    private int _shown = -1;

    public BombDefuseWindow()
    {
        Title = Loc.GetString("bomb-defuse-title");
        MinSize = new Vector2(680, 470);
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(8), SeparationOverride = 6 };
        var top = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 12 };
        top.AddChild(_clock);
        top.AddChild(_step);
        top.AddChild(_mistakes);
        root.AddChild(top);
        root.AddChild(_message);
        root.AddChild(Canvas);
        root.AddChild(_tester);

        for (var i = 1; i <= G.CodeDigits; i++)
        {
            var digit = i;
            var key = new Button { Text = digit.ToString(), MinWidth = 40 };
            key.OnPressed += _ => Type(digit);
            _keys.AddChild(key);
        }

        var delete = new Button { Text = Loc.GetString("bomb-defuse-code-delete") };
        delete.OnPressed += _ =>
        {
            if (Canvas.Typed.Count > 0)
                Canvas.Typed.RemoveAt(Canvas.Typed.Count - 1);
        };
        var enter = new Button { Text = Loc.GetString("bomb-defuse-code-enter") };
        enter.OnPressed += _ =>
        {
            if (Canvas.Typed.Count != G.CodeLength || Canvas.Locked)
                return;
            OnCode?.Invoke(Canvas.Typed.ToArray());
            Canvas.Typed.Clear();
        };
        _keys.AddChild(delete);
        _keys.AddChild(enter);
        root.AddChild(_keys);
        ContentsContainer.AddChild(root);

        _tester.OnToggled += args =>
        {
            if (args.Pressed)
                _message.SetMessage(Loc.GetString("bomb-defuse-tester-on"));
        };
        Canvas.OnWire += wire =>
        {
            OnWire?.Invoke(wire, _tester.Pressed);
            _tester.Pressed = false;
        };
    }

    private void Type(int digit)
    {
        if (Canvas.Typed.Count < G.CodeLength && !Canvas.Typed.Contains(digit))
            Canvas.Typed.Add(digit);
    }

    public void UpdateState(BombDefuseBuiState state)
    {
        _left = state.Remaining;
        _speed = state.Speed;
        _step.Text = Loc.GetString("bomb-defuse-step", ("step", state.Number), ("total", BombDefuseComponent.Steps));
        _mistakes.Text = Loc.GetString("bomb-defuse-mistakes", ("count", state.Mistakes));
        _mistakes.FontColorOverride = state.Mistakes == 0 ? null : Color.FromHex("#e24b4a");
        _message.SetMessage(state.Message);
        _tester.Visible = state.Step == 1;
        _keys.Visible = state.Step == 2;
        Canvas.UpdateState(state);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!Canvas.Faking) // the clock stands still while it pretends to be defused
            _left = Math.Max(0, _left - args.DeltaSeconds * _speed);
        var seconds = (int) MathF.Ceiling(_left);
        if (seconds == _shown)
            return;
        _shown = seconds;
        _clock.Text = $"{seconds / 60:00}:{seconds % 60:00}";
        _clock.FontColorOverride = seconds < 30 ? Color.FromHex("#e24b4a") : null;
    }
}

[UsedImplicitly]
public sealed class BombDefuseBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private BombDefuseWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<BombDefuseWindow>();
        _window.OnWire += (wire, test) => SendMessage(new BombWireMessage(wire, test));
        _window.OnCode += digits => SendMessage(new BombCodeMessage(digits));
        _window.Canvas.OnPart += (part, cut) => SendMessage(new BombPartMessage(part, cut));
        _window.Canvas.OnSwitch += index => SendMessage(new BombSwitchMessage(index));
        _window.Canvas.OnBolt += bolt => SendMessage(new BombBoltMessage(bolt));
        _window.Canvas.OnCore += wire => SendMessage(new BombCoreMessage(wire));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is BombDefuseBuiState bomb)
            _window?.UpdateState(bomb);
    }
}
