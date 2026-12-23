// #Reclamation Project - the Director's kill switch window (user, 2026-12-21): pick a synth, Courser or Augmented
// Human, pick a relay pad, press Shut down twice.
using System.Numerics;
using Content.Shared._ReclamationProject.Institute.Director;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Institute.Director;

public sealed class DirectorKillSwitchBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private DefaultWindow? _window;
    private BoxContainer? _targets;
    private OptionButton? _pads;
    private Label? _noPads;
    private Label? _selected;
    private Button? _shutDown;
    private Button? _turnOn;
    private bool _targetDown;
    private bool _targetBring;

    private NetEntity? _target;
    private readonly List<NetEntity> _padIds = new();
    private bool _armed;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("director-killswitch-title");
        _window.MinSize = new Vector2(420, 360);
        _window.SetSize = new Vector2(460, 460);

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, Margin = new Thickness(6) };

        var top = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        top.AddChild(new Label { Text = Loc.GetString("director-killswitch-pick"), HorizontalExpand = true });
        var refresh = new Button { Text = Loc.GetString("director-killswitch-refresh") };
        refresh.OnPressed += _ => SendMessage(new DirectorKillSwitchRefreshMessage());
        top.AddChild(refresh);
        box.AddChild(top);

        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false, MinHeight = 160 };
        _targets = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
        scroll.AddChild(_targets);
        box.AddChild(scroll);

        _selected = new Label { FontColorOverride = Color.FromHex("#9fb8c8") };
        box.AddChild(_selected);

        var padRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        padRow.AddChild(new Label { Text = Loc.GetString("director-killswitch-pad") });
        _pads = new OptionButton { HorizontalExpand = true };
        _pads.OnItemSelected += args =>
        {
            _pads.SelectId(args.Id);
            Disarm();
        };
        padRow.AddChild(_pads);
        box.AddChild(padRow);
        _noPads = new Label { Text = Loc.GetString("institute-killswitch-no-pads"), FontColorOverride = Color.FromHex("#d08a5a"), Visible = false };
        box.AddChild(_noPads);

        _shutDown = new Button { Text = Loc.GetString("institute-killswitch-button"), Disabled = true };
        _shutDown.OnPressed += _ => Press();
        box.AddChild(_shutDown);

        _turnOn = new Button { Text = Loc.GetString("institute-killswitch-on"), Disabled = true };
        _turnOn.OnPressed += _ =>
        {
            if (_target is { } target)
                SendMessage(new DirectorTurnOnMessage(target));
        };
        box.AddChild(_turnOn);

        _window.Contents.AddChild(box);
    }

    private void Disarm()
    {
        _armed = false;
        if (_shutDown != null)
            _shutDown.Text = Loc.GetString(_targetBring ? "director-bring-button" : "institute-killswitch-button");
        UpdateButton();
    }

    private void UpdateButton()
    {
        if (_shutDown != null && _pads != null)
            _shutDown.Disabled = _target == null || _padIds.Count == 0 || _pads.SelectedId < 0;
        if (_turnOn != null)
            _turnOn.Disabled = _target == null || !_targetDown;
    }

    private void Press()
    {
        if (_target is not { } target || _pads == null || _pads.SelectedId < 0 || _pads.SelectedId >= _padIds.Count)
            return;

        // Two clicks so it can't go off by accident.
        if (!_armed)
        {
            _armed = true;
            if (_shutDown != null)
                _shutDown.Text = Loc.GetString("institute-killswitch-confirm");
            return;
        }

        SendMessage(new DirectorKillSwitchMessage(target, _padIds[_pads.SelectedId]));
        Disarm(); // stays selected, so Turn on is one click away
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not DirectorKillSwitchBoundUiState s || _targets == null || _pads == null)
            return;

        // Targets: one button each. The picked one stays picked if it's still there.
        _targets.RemoveAllChildren();
        var stillThere = false;
        _targetDown = false;
        foreach (var t in s.Targets)
        {
            var target = t.Target;
            var button = new Button
            {
                Text = t.ShutDown ? Loc.GetString("director-killswitch-down", ("name", t.Name), ("race", t.Race)) : $"{t.Name}  ({t.Race})",
                ToggleMode = true,
                Pressed = _target == target,
                HorizontalExpand = true,
            };
            button.Label.HorizontalAlignment = Control.HAlignment.Left;
            button.OnPressed += _ =>
            {
                _target = target;
                _targetBring = t.Bring;
                Disarm();
                SendMessage(new DirectorKillSwitchRefreshMessage());
            };
            _targets.AddChild(button);
            stillThere |= _target == target;
            _targetDown |= _target == target && t.ShutDown;
            if (_target == target && _selected != null)
                _selected.Text = Loc.GetString("director-killswitch-selected", ("name", t.Name));
        }
        if (s.Targets.Count == 0)
            _targets.AddChild(new Label { Text = Loc.GetString("director-killswitch-none"), FontColorOverride = Color.FromHex("#6f8796") });
        if (!stillThere)
        {
            _target = null;
            _targetBring = false;
            Disarm();
            if (_selected != null)
                _selected.Text = Loc.GetString("director-killswitch-nobody");
        }

        // Pads: keep the chosen one selected.
        var keep = _pads.SelectedId >= 0 && _pads.SelectedId < _padIds.Count ? _padIds[_pads.SelectedId] : (NetEntity?) null;
        _pads.Clear();
        _padIds.Clear();
        foreach (var pad in s.Pads)
        {
            var label = string.IsNullOrEmpty(pad.Where) ? pad.Name : $"{pad.Name} - {pad.Where}";
            _pads.AddItem(label, _padIds.Count);
            _padIds.Add(pad.Pad);
        }
        if (_padIds.Count > 0)
            _pads.SelectId(keep is { } k && _padIds.IndexOf(k) is var i and >= 0 ? i : 0);
        _pads.Visible = _padIds.Count > 0;
        if (_noPads != null)
            _noPads.Visible = _padIds.Count == 0;

        UpdateButton();
    }
}
