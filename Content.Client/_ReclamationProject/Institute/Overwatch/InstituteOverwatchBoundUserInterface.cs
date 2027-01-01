// #Reclamation Project - the Institute Overwatch window:
//   left:  everyone you can watch (you first, then every Gen 3 Synth, Courser and Augmented Human; never the
//          Director), plus "Everyone".
//   right: a live camera view of the person you picked, and the log of what they hear, with a filter for who was
//          talking. The log only covers the time the window has been open.
//   Only the Director, Division Heads, the Elite Courser and the SRB Handler read the log freely; anyone else writes why
//   they need it and sends that to the Director and Heads. The Director and Heads get an "Access requests" panel under
//   the list (with each reason) to approve, deny or take access back.
//   People tracked only through an Advanced augment get their own "Augment signals" section.
//   Director only: picking a Gen 3 Synth, Courser or Augmented Human shows a kill switch row under the camera
//   (pick a pad, click Shut down twice).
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
    private readonly List<string> _shownLines = new();
    private Label? _empty;
    private Label? _cameraLabel;
    private Label? _hint;
    private BoxContainer? _filterRow;
    private BoxContainer? _locked;
    private Label? _lockedLabel;
    private Button? _requestButton;
    private LineEdit? _reason;
    private BoxContainer? _accessPanel;
    private Control? _watchPanel;
    private Control? _cameraPanel;
    private BoxContainer? _killRow;
    private OptionButton? _killPads;
    private Button? _killButton;
    private Button? _turnOnButton;
    private Label? _killNoPads;
    private Button? _hideButton;
    private bool _killArmed;
    private readonly List<NetEntity> _killPadIds = new();
    private ScalingViewport? _camera;
    private readonly FixedEye _noEye = new();
    // The camera's own eye: follows the watched body or pad, but sees through walls and in the dark (user, 2026-12-22).
    // A copy, so the watched person's own view (and the viewer's) never changes.
    private readonly Robust.Shared.Graphics.Eye _throughWalls = new() { DrawFov = false, DrawLight = false };

    // #Reclamation Project - the viewer's own zoom on the feed (user, 2026-12-27). Above 1 sees more of the area,
    // below 1 looks closer. It is this window's setting only: nobody's real view changes.
    private const float ZoomStep = 1.25f;
    private const float ZoomWidest = 3.0f;
    private const float ZoomClosest = 0.5f;
    private float _zoom = 1f;
    private Button? _zoomIn;
    private Button? _zoomOut;
    private Label? _zoomLabel;
    // Watching yourself normally shows your own eye as-is; zooming needs a copy so your real view is untouched.
    private readonly Robust.Shared.Graphics.Eye _ownZoom = new() { DrawFov = true, DrawLight = true };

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
        // Who to watch: hidden from anyone locked out of Overwatch.
        var watchPanel = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, VerticalExpand = true };
        _watchPanel = watchPanel;
        watchPanel.AddChild(new Label { Text = Loc.GetString("institute-overwatch-watch"), FontColorOverride = Color.FromHex("#9fb8c8") });
        _targets = new ItemList { VerticalExpand = true, SelectMode = ItemList.ItemListSelectMode.Single };
        _targets.OnItemSelected += OnTargetSelected;
        watchPanel.AddChild(_targets);
        left.AddChild(watchPanel);
        // Heads only: who asked for the log, and who has it.
        _accessPanel = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2, Visible = false };
        left.AddChild(_accessPanel);
        root.AddChild(left);

        // Right: camera + log.
        var right = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
        // Camera: hidden from anyone locked out of Overwatch.
        var cameraPanel = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        _cameraPanel = cameraPanel;
        _hint = new Label { Text = Loc.GetString("institute-overwatch-hint"), FontColorOverride = Color.FromHex("#6f8796") };
        cameraPanel.AddChild(_hint);
        _cameraLabel = new Label { FontColorOverride = Color.FromHex("#9fb8c8") };
        cameraPanel.AddChild(_cameraLabel);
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
        cameraPanel.AddChild(cameraBox);

        // Zoom: see more of the area, or get closer in (user, 2026-12-27).
        var zoomRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        zoomRow.AddChild(new Label { Text = Loc.GetString("institute-overwatch-zoom"), FontColorOverride = Color.FromHex("#9fb8c8") });
        _zoomOut = new Button { Text = Loc.GetString("institute-overwatch-zoom-out"), MinWidth = 36 };
        _zoomOut.OnPressed += _ => SetZoom(_zoom * ZoomStep);
        zoomRow.AddChild(_zoomOut);
        _zoomIn = new Button { Text = Loc.GetString("institute-overwatch-zoom-in"), MinWidth = 36 };
        _zoomIn.OnPressed += _ => SetZoom(_zoom / ZoomStep);
        zoomRow.AddChild(_zoomIn);
        _zoomLabel = new Label { FontColorOverride = Color.FromHex("#6f8796") };
        zoomRow.AddChild(_zoomLabel);
        var zoomReset = new Button { Text = Loc.GetString("institute-overwatch-zoom-reset") };
        zoomReset.OnPressed += _ => SetZoom(1f);
        zoomRow.AddChild(zoomReset);
        // The Institute's own cameras: invisible or not (user, 2026-12-29).
        _hideButton = new Button { Visible = false };
        _hideButton.OnPressed += _ =>
        {
            if (_state?.Targets.FirstOrDefault(t => t.Entity == _state.Watching) is { Hidden: { } hidden } camera)
                SendMessage(new InstituteOverwatchHideCameraMessage(camera.Entity, !hidden));
        };
        zoomRow.AddChild(_hideButton);
        cameraPanel.AddChild(zoomRow);
        UpdateZoomLabel();

        // Director only: kill switch for the person being watched.
        _killRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6, Visible = false };
        _killRow.AddChild(new Label { Text = Loc.GetString("institute-killswitch"), FontColorOverride = Color.FromHex("#e06a5f") });
        _killPads = new OptionButton { HorizontalExpand = true };
        _killPads.OnItemSelected += args =>
        {
            _killPads.SelectId(args.Id);
            Disarm();
        };
        _killRow.AddChild(_killPads);
        _killNoPads = new Label { Text = Loc.GetString("institute-killswitch-no-pads"), FontColorOverride = Color.FromHex("#6f8796"), Visible = false };
        _killRow.AddChild(_killNoPads);
        _killButton = new Button { Text = Loc.GetString("institute-killswitch-button") };
        _killButton.OnPressed += _ => OnKillPressed();
        _killRow.AddChild(_killButton);
        _turnOnButton = new Button { Text = Loc.GetString("institute-killswitch-on"), Visible = false };
        _turnOnButton.OnPressed += _ =>
        {
            if (_state?.Watching is { } target)
                SendMessage(new InstituteOverwatchTurnOnMessage(target));
        };
        _killRow.AddChild(_turnOnButton);
        cameraPanel.AddChild(_killRow);
        right.AddChild(cameraPanel);

        var filterRow = _filterRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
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

        // Not a head and not approved: the log is locked.
        _locked = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, Visible = false };
        _lockedLabel = new Label { FontColorOverride = Color.FromHex("#c8a86f") };
        _locked.AddChild(_lockedLabel);
        // Why they need it: required, sent to the Director and Heads.
        _reason = new LineEdit { PlaceHolder = Loc.GetString("institute-overwatch-reason"), HorizontalExpand = true };
        _reason.OnTextChanged += _ => UpdateRequestButton();
        _reason.OnTextEntered += _ => SendRequest();
        _locked.AddChild(_reason);
        _requestButton = new Button { Text = Loc.GetString("institute-overwatch-request"), HorizontalAlignment = Control.HAlignment.Left, Disabled = true };
        _requestButton.OnPressed += _ => SendRequest();
        _locked.AddChild(_requestButton);
        right.AddChild(_locked);

        _empty = new Label { Text = Loc.GetString("institute-overwatch-empty"), FontColorOverride = Color.FromHex("#6f8796") };
        right.AddChild(_empty);
        _log = new OutputPanel { VerticalExpand = true, HorizontalExpand = true, MinSize = new Vector2(0, 160) };
        right.AddChild(_log);
        root.AddChild(right);

        _window.Contents.AddChild(root);
    }

    private const int MaxReasonLength = 200;

    private void SendRequest()
    {
        if (_reason == null || _state is { Requested: true })
            return;
        var reason = _reason.Text.Trim();
        if (reason.Length == 0)
            return;
        if (reason.Length > MaxReasonLength)
            reason = reason[..MaxReasonLength];
        SendMessage(new InstituteOverwatchRequestAccessMessage(reason));
        _reason.Text = string.Empty;
    }

    private void UpdateRequestButton()
    {
        if (_requestButton == null)
            return;
        var requested = _state?.Requested == true;
        _requestButton.Disabled = requested || string.IsNullOrWhiteSpace(_reason?.Text);
        _requestButton.Text = Loc.GetString(requested ? "institute-overwatch-request-sent" : "institute-overwatch-request");
        if (_reason != null)
            _reason.Visible = !requested;
    }

    private void Disarm()
    {
        _killArmed = false;
        if (_killButton != null)
            _killButton.Text = Loc.GetString("institute-killswitch-button");
    }

    /// <summary>First click arms the button, second click fires it (so it can't go off by accident).</summary>
    private void OnKillPressed()
    {
        if (_state?.Watching is not { } target || _killPads == null)
            return;
        var index = _killPads.SelectedId;
        if (index < 0 || index >= _killPadIds.Count)
            return;
        if (!_killArmed)
        {
            _killArmed = true;
            if (_killButton != null)
                _killButton.Text = Loc.GetString("institute-killswitch-confirm");
            return;
        }
        SendMessage(new InstituteOverwatchKillSwitchMessage(target, _killPadIds[index]));
        Disarm();
    }

    private void RebuildKillSwitch(InstituteOverwatchBoundUiState s)
    {
        if (_killRow == null || _killPads == null || _killButton == null || _killNoPads == null)
            return;
        var watched = s.Targets.FirstOrDefault(t => t.Entity == s.Watching);
        _killRow.Visible = watched is { KillSwitch: true };
        if (!_killRow.Visible)
        {
            Disarm();
            return;
        }

        // Keep the chosen pad when the list refreshes.
        NetEntity? chosen = _killPads.SelectedId >= 0 && _killPads.SelectedId < _killPadIds.Count ? _killPadIds[_killPads.SelectedId] : null;
        _killPads.Clear();
        _killPadIds.Clear();
        var select = 0;
        foreach (var pad in s.KillSwitchPads)
        {
            if (pad.Pad == chosen)
                select = _killPadIds.Count;
            _killPads.AddItem(string.IsNullOrEmpty(pad.Where) ? pad.Name : $"{pad.Name} ({pad.Where})", _killPadIds.Count);
            _killPadIds.Add(pad.Pad);
        }
        var any = _killPadIds.Count > 0;
        if (any)
            _killPads.SelectId(select);
        _killPads.Visible = any;
        _killButton.Visible = any;
        _killNoPads.Visible = !any;
        if (_turnOnButton != null)
            _turnOnButton.Visible = watched is { ShutDown: true };
    }

    private void OnTargetSelected(ItemList.ItemListSelectedEventArgs args)
    {
        if (_updatingList)
            return;

        var meta = args.ItemList[args.ItemIndex].Metadata;
        if (meta == Header)
            return;
        SendMessage(new InstituteOverwatchWatchMessage(meta as NetEntity?));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not InstituteOverwatchBoundUiState s)
            return;

        _state = s;
        RebuildAccess(s);
        RebuildTargets(s);
        RebuildKillSwitch(s);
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
        var everyone = _targets.AddItem(Loc.GetString(s.CanHear ? "institute-overwatch-everyone" : "institute-overwatch-no-camera"));
        everyone.Metadata = null;
        everyone.Selected = s.Watching == null;
        int? section = null;
        foreach (var target in s.Targets)
        {
            // Section headers: Institute people first, then people tracked only through an augment, then relay
            // pads, then the Institute's own cameras, then charges that have been put down (user, 2026-12-27).
            if (section != target.Section)
            {
                var key = target.Section switch
                {
                    4 => "institute-overwatch-section-charges",
                    3 => "institute-overwatch-section-cameras",
                    2 => "institute-overwatch-section-pads",
                    1 => "institute-overwatch-section-augment",
                    _ => "institute-overwatch-section-institute",
                };
                var header = _targets.AddItem(Loc.GetString(key));
                header.Selectable = false;
                header.Disabled = true;
                header.Metadata = Header;
                section = target.Section;
            }
            var item = _targets.AddItem(target.Hidden == true ? Loc.GetString("institute-overwatch-camera-invisible", ("name", target.Name)) : target.Name);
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
            if (_hideButton != null)
            {
                _hideButton.Visible = watched?.Hidden != null;
                _hideButton.Text = Loc.GetString(watched?.Hidden == true ? "institute-overwatch-camera-show" : "institute-overwatch-camera-hide");
            }
        }
    }

    private static readonly object Header = new();

    private void RebuildAccess(InstituteOverwatchBoundUiState s)
    {
        if (_locked != null)
            _locked.Visible = !s.CanHear;
        if (_watchPanel != null)
            _watchPanel.Visible = true; // relay pads are for every Institute member
        if (_cameraPanel != null)
            _cameraPanel.Visible = true;
        if (_hint != null)
            _hint.Text = Loc.GetString(s.CanHear ? "institute-overwatch-hint" : "institute-overwatch-hint-pads");
        if (_empty != null && !s.CanHear)
            _empty.Visible = false;
        if (_lockedLabel != null)
            _lockedLabel.Text = Loc.GetString(s.Requested ? "institute-overwatch-locked-waiting" : "institute-overwatch-locked");
        UpdateRequestButton();
        if (_filterRow != null)
            _filterRow.Visible = s.CanHear;
        if (_log != null)
            _log.Visible = s.CanHear;

        if (_accessPanel == null)
            return;
        _accessPanel.RemoveAllChildren();
        _accessPanel.Visible = s.IsHead;
        if (!s.IsHead)
            return;

        _accessPanel.AddChild(new Label { Text = Loc.GetString("institute-overwatch-requests"), FontColorOverride = Color.FromHex("#9fb8c8") });
        if (s.Requests.Count == 0)
            _accessPanel.AddChild(new Label { Text = Loc.GetString("institute-overwatch-requests-none"), FontColorOverride = Color.FromHex("#6f8796") });
        foreach (var entry in s.Requests)
            _accessPanel.AddChild(AccessRow(entry, ("institute-overwatch-approve", true), ("institute-overwatch-deny", false)));

        _accessPanel.AddChild(new Label { Text = Loc.GetString("institute-overwatch-approved"), FontColorOverride = Color.FromHex("#9fb8c8") });
        if (s.Approved.Count == 0)
            _accessPanel.AddChild(new Label { Text = Loc.GetString("institute-overwatch-approved-none"), FontColorOverride = Color.FromHex("#6f8796") });
        foreach (var entry in s.Approved)
            _accessPanel.AddChild(AccessRow(entry, ("institute-overwatch-revoke", false)));
    }

    private BoxContainer AccessRow(InstituteOverwatchAccessEntry entry, params (string Key, bool Approve)[] buttons)
    {
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 1 };
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        var name = entry.Kind == InstituteAccessKind.Overwatch
            ? entry.Name
            : Loc.GetString($"institute-overwatch-kind-{entry.Kind.ToString().ToLowerInvariant()}", ("name", entry.Name));
        row.AddChild(new Label { Text = name, ToolTip = name, HorizontalExpand = true, ClipText = true });
        foreach (var (key, approve) in buttons)
        {
            var button = new Button { Text = Loc.GetString(key) };
            button.OnPressed += _ => SendMessage(new InstituteOverwatchDecideAccessMessage(entry.Mind, approve, entry.Kind));
            row.AddChild(button);
        }
        box.AddChild(row);
        // Why they asked, wrapped under their name.
        if (!string.IsNullOrEmpty(entry.Reason))
        {
            var reason = new RichTextLabel { MaxWidth = 216 };
            reason.SetMessage(FormattedMessage.FromUnformatted(Loc.GetString("institute-overwatch-reason-shown", ("reason", entry.Reason))), defaultColor: Color.FromHex("#c8a86f"));
            box.AddChild(reason);
        }
        return box;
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

        var wanted = new List<string>();
        foreach (var line in _state.Lines)
        {
            if (_speaker != null && line.SpeakerName != _speaker)
                continue;
            wanted.Add(line.Text);
        }

        // The server sends a fresh state every update. Clearing and refilling the log each time
        // threw the scroll position around (the log "bounced"), so only touch what changed:
        // drop lines that fell off the top, add new ones at the bottom.
        var drop = -1;
        for (var k = 0; k <= _shownLines.Count; k++)
        {
            var keep = _shownLines.Count - k;
            if (keep > wanted.Count)
                continue;
            var match = true;
            for (var i = 0; i < keep; i++)
            {
                if (_shownLines[k + i] != wanted[i])
                {
                    match = false;
                    break;
                }
            }
            if (match)
            {
                drop = k;
                break;
            }
        }

        if (drop < 0 || drop == _shownLines.Count && _shownLines.Count > 0)
        {
            // Nothing lines up (filter changed, log wiped): rebuild from scratch.
            _log.Clear();
            _shownLines.Clear();
            drop = 0;
        }

        for (var i = 0; i < drop; i++)
            _log.RemoveEntry(0);
        _shownLines.RemoveRange(0, drop);

        for (var i = _shownLines.Count; i < wanted.Count; i++)
        {
            _log.AddMessage(FormattedMessage.FromUnformatted(wanted[i]));
            _shownLines.Add(wanted[i]);
        }

        if (_empty != null)
            _empty.Visible = wanted.Count == 0 && _state.CanHear;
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

        _camera.Visible = _eyeOwner != null;
        FollowEye();
    }

    /// <summary>Copies where the watched eye is looking. Watching yourself shows your normal view, not through walls.</summary>
    private void FollowEye()
    {
        if (_camera == null)
            return;
        if (_eyeOwner is not { } owner || !EntMan.TryGetComponent<EyeComponent>(owner, out var eye) || eye.Eye == null)
        {
            _camera.Eye = _noEye;
            return;
        }
        if (owner == IoCManager.Resolve<Robust.Client.Player.IPlayerManager>().LocalEntity)
        {
            // Your own feed: your real eye while the zoom is untouched, a copy of it once you have zoomed.
            if (MathHelper.CloseTo(_zoom, 1f))
            {
                _camera.Eye = eye.Eye;
                return;
            }

            _ownZoom.Position = eye.Eye.Position;
            _ownZoom.Offset = eye.Eye.Offset;
            _ownZoom.Rotation = eye.Eye.Rotation;
            _ownZoom.Zoom = eye.Eye.Zoom * _zoom;
            _camera.Eye = _ownZoom;
            return;
        }
        _throughWalls.Position = eye.Eye.Position;
        _throughWalls.Offset = eye.Eye.Offset;
        _throughWalls.Rotation = eye.Eye.Rotation;
        _throughWalls.Zoom = eye.Eye.Zoom * _zoom;
        _camera.Eye = _throughWalls;
    }

    /// <summary>Sets how wide the feed is. Clamped, and it only touches this window (user, 2026-12-27).</summary>
    private void SetZoom(float zoom)
    {
        _zoom = Math.Clamp(zoom, ZoomClosest, ZoomWidest);
        UpdateZoomLabel();
        FollowEye();
    }

    private void UpdateZoomLabel()
    {
        if (_zoomLabel != null)
            _zoomLabel.Text = Loc.GetString("institute-overwatch-zoom-level", ("level", $"{1f / _zoom:0.00}"));
        if (_zoomIn != null)
            _zoomIn.Disabled = MathHelper.CloseTo(_zoom, ZoomClosest);
        if (_zoomOut != null)
            _zoomOut.Disabled = MathHelper.CloseTo(_zoom, ZoomWidest);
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
            bui.FollowEye();
        }
    }
}
