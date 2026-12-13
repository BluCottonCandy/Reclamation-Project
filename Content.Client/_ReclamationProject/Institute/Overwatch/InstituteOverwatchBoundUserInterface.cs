// #Reclamation Project - the Institute Overwatch window:
//   left:  everyone you can watch (you first, then every Gen 3 Synth, Courser and Augmented Human; never the
//          Director), plus "Everyone".
//   right: a live camera view of the person you picked, and the log of what they hear, with a filter for who was
//          talking. The log only covers the time the window has been open.
using System.Linq;
using System.Numerics;
using Content.Client.Eye;
using Content.Client.Viewport;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Graphics;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._ReclamationProject.Institute.Overwatch;

public sealed class InstituteOverwatchBoundUserInterface : BoundUserInterface
{
    private readonly EyeLerpingSystem _eyeLerping;

    private DefaultWindow? _window;
    private ItemList? _targets;
    private OptionButton? _speakerFilter;
    private OutputPanel? _log;
    private Label? _empty;
    private Label? _cameraLabel;
    private ScalingViewport? _camera;
    private readonly FixedEye _noEye = new();

    private InstituteOverwatchBoundUiState? _state;
    private EntityUid? _eyeOwner;
    private bool _updatingList;

    // Speaker filter: null = anyone talking, else that speaker's voice name.
    private string? _speaker;
    private readonly List<string?> _speakerOptions = new();

    public InstituteOverwatchBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
        _eyeLerping = EntMan.System<EyeLerpingSystem>();
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("institute-overwatch-title");
        _window.MinSize = new Vector2(820, 560);
        _window.SetSize = new Vector2(940, 640);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8, Margin = new Thickness(6) };

        // Left: who to watch.
        var left = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, MinWidth = 220 };
        left.AddChild(new Label { Text = Loc.GetString("institute-overwatch-watch"), FontColorOverride = Color.FromHex("#9fb8c8") });
        _targets = new ItemList { VerticalExpand = true, SelectMode = ItemList.ItemListSelectMode.Single };
        _targets.OnItemSelected += OnTargetSelected;
        left.AddChild(_targets);
        root.AddChild(left);

        // Right: camera + log.
        var right = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
        right.AddChild(new Label { Text = Loc.GetString("institute-overwatch-hint"), FontColorOverride = Color.FromHex("#6f8796") });
        _cameraLabel = new Label { FontColorOverride = Color.FromHex("#9fb8c8") };
        right.AddChild(_cameraLabel);
        var cameraBox = new CameraBox(this)
        {
            MinSize = new Vector2(320, 280),
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#0b0f12") },
        };
        _camera = new ScalingViewport
        {
            HorizontalExpand = true,
            VerticalExpand = true,
            MinSize = new Vector2(320, 280),
            ViewportSize = new Vector2i(480, 420),
            MouseFilter = Control.MouseFilterMode.Ignore,
            Eye = _noEye,
            Visible = false,
        };
        cameraBox.AddChild(_camera);
        right.AddChild(cameraBox);

        var filterRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        filterRow.AddChild(new Label { Text = Loc.GetString("institute-overwatch-filter"), FontColorOverride = Color.FromHex("#9fb8c8") });
        _speakerFilter = new OptionButton { HorizontalExpand = true };
        _speakerFilter.OnItemSelected += args =>
        {
            _speakerFilter.SelectId(args.Id);
            _speaker = args.Id < _speakerOptions.Count ? _speakerOptions[args.Id] : null;
            RedrawLog();
        };
        filterRow.AddChild(_speakerFilter);
        right.AddChild(filterRow);

        _empty = new Label { Text = Loc.GetString("institute-overwatch-empty"), FontColorOverride = Color.FromHex("#6f8796") };
        right.AddChild(_empty);
        _log = new OutputPanel { VerticalExpand = true, HorizontalExpand = true, MinSize = new Vector2(0, 160) };
        right.AddChild(_log);
        root.AddChild(right);

        _window.Contents.AddChild(root);
    }

    private void OnTargetSelected(ItemList.ItemListSelectedEventArgs args)
    {
        if (_updatingList)
            return;

        var meta = args.ItemList[args.ItemIndex].Metadata;
        SendMessage(new InstituteOverwatchWatchMessage(meta as NetEntity?));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not InstituteOverwatchBoundUiState s)
            return;

        _state = s;
        RebuildTargets(s);
        RebuildSpeakers(s);
        RedrawLog();
        UpdateCamera();
    }

    private void RebuildTargets(InstituteOverwatchBoundUiState s)
    {
        if (_targets == null)
            return;

        _updatingList = true;
        _targets.Clear();
        var everyone = _targets.AddItem(Loc.GetString("institute-overwatch-everyone"));
        everyone.Metadata = null;
        everyone.Selected = s.Watching == null;
        foreach (var target in s.Targets)
        {
            var item = _targets.AddItem(target.Name);
            item.Metadata = target.Entity;
            item.Selected = s.Watching == target.Entity;
        }
        _updatingList = false;

        if (_cameraLabel != null)
        {
            var watched = s.Targets.FirstOrDefault(t => t.Entity == s.Watching);
            _cameraLabel.Text = watched == null
                ? Loc.GetString("institute-overwatch-camera-none")
                : Loc.GetString("institute-overwatch-camera", ("name", watched.Name));
        }
    }

    private void RebuildSpeakers(InstituteOverwatchBoundUiState s)
    {
        if (_speakerFilter == null)
            return;

        var names = s.Lines.Select(l => l.SpeakerName).Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(n => n).ToList();
        if (_speaker != null && !names.Contains(_speaker))
            names.Insert(0, _speaker); // keep the current filter even if their lines scrolled away

        _speakerFilter.Clear();
        _speakerOptions.Clear();
        _speakerFilter.AddItem(Loc.GetString("institute-overwatch-filter-all"), 0);
        _speakerOptions.Add(null);
        var selected = 0;
        foreach (var name in names)
        {
            var id = _speakerOptions.Count;
            _speakerFilter.AddItem(name, id);
            _speakerOptions.Add(name);
            if (name == _speaker)
                selected = id;
        }
        _speakerFilter.SelectId(selected);
    }

    private void RedrawLog()
    {
        if (_log == null || _state == null)
            return;

        _log.Clear();
        var shown = 0;
        foreach (var line in _state.Lines)
        {
            if (_speaker != null && line.SpeakerName != _speaker)
                continue;
            _log.AddMessage(FormattedMessage.FromUnformatted(line.Text));
            shown++;
        }

        if (_empty != null)
            _empty.Visible = shown == 0;
    }

    /// <summary>Points the camera at the watched person once their body has reached this game.</summary>
    private void UpdateCamera()
    {
        if (_camera == null)
            return;

        EntityUid? target = _state?.Watching is { } net ? EntMan.GetEntity(net) : null;
        if (target is { } t && !EntMan.EntityExists(t))
            target = null;

        if (target != _eyeOwner)
        {
            if (_eyeOwner is { } old)
                _eyeLerping.RemoveEye(old);
            _eyeOwner = null;
            if (target is { } add && EntMan.HasComponent<EyeComponent>(add))
            {
                _eyeLerping.AddEye(add);
                _eyeOwner = add;
            }
        }

        _camera.Eye = _eyeOwner is { } owner && EntMan.TryGetComponent<EyeComponent>(owner, out var eye) && eye.Eye != null
            ? eye.Eye
            : _noEye;
        _camera.Visible = _eyeOwner != null;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (_eyeOwner is { } old)
        {
            _eyeLerping.RemoveEye(old);
            _eyeOwner = null;
        }
    }

    /// <summary>Keeps checking for the watched body: it can reach this game a moment after the window state does.</summary>
    private sealed class CameraBox(InstituteOverwatchBoundUserInterface bui) : PanelContainer
    {
        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            if (bui._state?.Watching != null && bui._eyeOwner == null)
                bui.UpdateCamera();
        }
    }
}
