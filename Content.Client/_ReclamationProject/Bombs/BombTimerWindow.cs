using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._ReclamationProject.Bombs;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - type in a bomb's time, tick Silent, start it.</summary>
public sealed class BombTimerWindow : FancyWindow
{
    public event Action<int, bool, bool, int>? OnSet;

    private readonly LineEdit _minutes = new() { MinWidth = 60 };
    private readonly LineEdit _seconds = new() { MinWidth = 60 };
    private readonly CheckBox _silent = new() { Text = Loc.GetString("bomb-timer-silent") };
    private readonly LineEdit _tiles = new() { MinWidth = 60 };
    private readonly BoxContainer _tileRow = new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
    private readonly Label _tileNote = new();
    private int _minTiles;
    private int _maxTiles;
    private readonly Label _error = new() { FontColorOverride = Color.FromHex("#e07060") };
    private int _min = 60;
    private int _max = 3600;
    private bool _filled;

    public BombTimerWindow()
    {
        Title = Loc.GetString("bomb-timer-title");
        MinSize = new Vector2(340, 190);
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(10), SeparationOverride = 8 };
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        row.AddChild(_minutes);
        row.AddChild(new Label { Text = Loc.GetString("bomb-timer-minutes") });
        row.AddChild(_seconds);
        row.AddChild(new Label { Text = Loc.GetString("bomb-timer-seconds") });
        root.AddChild(row);

        // How big the blast is, in tiles across (user, 2026-12-27).
        _tileRow.AddChild(_tiles);
        _tileRow.AddChild(new Label { Text = Loc.GetString("bomb-timer-tiles") });
        _tileRow.Visible = false;
        root.AddChild(_tileRow);
        root.AddChild(_tileNote);
        root.AddChild(_silent);
        root.AddChild(_error);

        var buttons = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        var save = new Button { Text = Loc.GetString("bomb-timer-save") };
        save.OnPressed += _ => Send(false);
        var start = new Button { Text = Loc.GetString("bomb-timer-start"), StyleClasses = { "ButtonColorRed" } };
        start.OnPressed += _ => Send(true);
        buttons.AddChild(save);
        buttons.AddChild(start);
        root.AddChild(buttons);
        ContentsContainer.AddChild(root);

        _minutes.IsValid = _seconds.IsValid = text => text.Length <= 2 && text.All(char.IsAsciiDigit);
        _tiles.IsValid = text => text.Length <= 3 && text.All(char.IsAsciiDigit);
        _minutes.OnTextChanged += _ => _error.Text = "";
        _seconds.OnTextChanged += _ => _error.Text = "";
        _tiles.OnTextChanged += _ => ShowSize();
    }

    /// <summary>Says what that many tiles means, live, while they type it.</summary>
    private void ShowSize()
    {
        _error.Text = "";
        if (_maxTiles <= 0)
            return;

        if (!int.TryParse(_tiles.Text, out var tiles) || tiles < _minTiles || tiles > _maxTiles)
        {
            _tileNote.Text = Loc.GetString("bomb-timer-tiles-error", ("min", _minTiles), ("max", _maxTiles));
            return;
        }

        _tileNote.Text = Loc.GetString("bomb-timer-tiles-note", ("tiles", tiles), ("rooms", Math.Max(1, tiles / 7)));
    }

    private void Send(bool start)
    {
        var ok = int.TryParse(_minutes.Text.Length == 0 ? "0" : _minutes.Text, out var minutes);
        ok &= int.TryParse(_seconds.Text.Length == 0 ? "0" : _seconds.Text, out var seconds);
        var total = minutes * 60 + seconds;
        if (!ok || total < _min || total > _max)
        {
            _error.Text = Loc.GetString("bomb-timer-error", ("min", _min / 60), ("max", _max / 60));
            return;
        }

        var tiles = 0;
        if (_maxTiles > 0)
        {
            if (!int.TryParse(_tiles.Text, out tiles) || tiles < _minTiles || tiles > _maxTiles)
            {
                _error.Text = Loc.GetString("bomb-timer-tiles-error", ("min", _minTiles), ("max", _maxTiles));
                return;
            }
        }

        OnSet?.Invoke(total, _silent.Pressed, start, tiles);
    }

    public void UpdateState(BombTimerBuiState state)
    {
        _min = state.Min;
        _max = state.Max;
        _minTiles = state.MinTiles;
        _maxTiles = state.MaxTiles;
        _tileRow.Visible = _tileNote.Visible = state.MaxTiles > 0;
        // Don't wipe what someone is typing.
        if (_filled)
            return;
        _filled = true;
        _minutes.Text = (state.Seconds / 60).ToString();
        _seconds.Text = (state.Seconds % 60).ToString("00");
        _silent.Pressed = state.Silent;
        _tiles.Text = state.Tiles.ToString();
        ShowSize();
    }
}

[UsedImplicitly]
public sealed class BombTimerBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private BombTimerWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<BombTimerWindow>();
        _window.OnSet += (seconds, silent, start, tiles) => SendMessage(new BombTimerSetMessage(seconds, silent, start, tiles));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is BombTimerBuiState timer)
            _window?.UpdateState(timer);
    }
}
