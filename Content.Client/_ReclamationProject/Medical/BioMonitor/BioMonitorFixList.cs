// #Reclamation Project - HEAL YOURSELF: one line for everything wrong with your body, with a button that fixes it.
// Always on screen at the top of the bio-monitor. If you don't carry the right thing, the line says what you need.
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed class BioMonitorFixList : PanelContainer
{
    public const float RowHeight = 34f;
    /// <summary>Lines on screen before you have to scroll. The half line shows that there is more.</summary>
    public const float MaxRows = 4.5f;

    public event Action<BioMonitorFix>? OnFix;

    private readonly Label _title;
    private readonly Label _count;
    private readonly BoxContainer _rows;
    private readonly ScrollContainer _scroll;
    private readonly Label _healthy;
    private readonly Dictionary<string, Row> _byKey = new();

    public BioMonitorFixList()
    {
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = BioMonitorColors.Header,
            BorderColor = BioMonitorColors.Border,
            BorderThickness = new Thickness(0, 1),
        };

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, Margin = new Thickness(18, 6) };
        var head = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 10 };
        _title = new Label { Text = Loc.GetString("bio-monitor-fix-title"), FontColorOverride = BioMonitorColors.Bright, HorizontalExpand = true, StyleClasses = { "LabelHeading" } };
        _count = new Label { FontColorOverride = BioMonitorColors.Dim, VerticalAlignment = VAlignment.Center };
        head.AddChild(_title);
        head.AddChild(_count);
        box.AddChild(head);

        _healthy = new Label { Text = Loc.GetString("bio-monitor-fix-healthy"), FontColorOverride = BioMonitorColors.Text };
        box.AddChild(_healthy);

        _rows = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        _scroll = new ScrollContainer { HScrollEnabled = false, HorizontalExpand = true };
        _scroll.AddChild(_rows);
        box.AddChild(_scroll);
        AddChild(box);
    }

    /// <summary>Lines are kept and only their text changes, so the refresh every second can't eat a click.</summary>
    public void Update(List<BioMonitorFix> fixes)
    {
        var keys = new List<string>();
        foreach (var fix in fixes)
        {
            var key = $"{fix.Problem}|{fix.Part}|{fix.Name}|{(fix.Problem == BioMonitorProblem.Stuck ? fix.Need : "")}";
            if (keys.Contains(key))
                continue;
            keys.Add(key);
            if (!_byKey.TryGetValue(key, out var row))
            {
                _byKey[key] = row = new Row();
                row.OnPressed += pressed => OnFix?.Invoke(pressed);
            }

            row.Set(fix);
        }

        foreach (var gone in _byKey.Keys.Except(keys).ToList())
            _byKey.Remove(gone);

        var wanted = keys.Select(k => _byKey[k]).ToList();
        if (!_rows.Children.SequenceEqual(wanted))
        {
            _rows.RemoveAllChildren();
            foreach (var row in wanted)
                _rows.AddChild(row);
        }

        _healthy.Visible = wanted.Count == 0;
        _scroll.Visible = wanted.Count > 0;
        _scroll.SetHeight = MathF.Min(wanted.Count, MaxRows) * RowHeight;
        _count.Text = wanted.Count == 0 ? string.Empty
            : Loc.GetString(wanted.Count > MaxRows ? "bio-monitor-fix-count-scroll" : "bio-monitor-fix-count", ("count", wanted.Count));
    }

    private sealed class Row : BoxContainer
    {
        public event Action<BioMonitorFix>? OnPressed;

        private BioMonitorFix _fix = new();
        private readonly TextureRect _icon = new()
        {
            SetSize = new Vector2(26, 26),
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            VerticalAlignment = VAlignment.Center,
        };
        private readonly Label _problem = new() { SetWidth = 310, ClipText = true };
        private readonly Label _how = new() { HorizontalExpand = true, ClipText = true };
        /// <summary>Only shown when surgery is possible too.</summary>
        private readonly Button _surgery = new()
        {
            SetWidth = 104, SetHeight = 28, VerticalAlignment = VAlignment.Center, TextAlign = Label.AlignMode.Center,
            Text = Loc.GetString("bio-monitor-fix-or-surgery"), ToolTip = Loc.GetString("bio-monitor-fix-or-surgery-tip"),
        };
        private readonly Button _button = new() { SetWidth = 200, SetHeight = 28, VerticalAlignment = VAlignment.Center, TextAlign = Label.AlignMode.Center };

        public Row()
        {
            Orientation = LayoutOrientation.Horizontal;
            SeparationOverride = 8;
            SetHeight = RowHeight;
            AddChild(_icon);
            AddChild(_problem);
            AddChild(_how);
            AddChild(_surgery);
            AddChild(_button);

            foreach (var button in new[] { _button, _surgery })
            {
                button.Label.FontColorOverride = Color.White;
                Paint(button, false);
                button.OnMouseEntered += _ => Paint(button, true);
                button.OnMouseExited += _ => Paint(button, false);
            }

            _surgery.OnPressed += _ => OnPressed?.Invoke(new BioMonitorFix
            {
                Problem = _fix.Problem, Part = _fix.Part, Kind = SelfTreatKind.Surgery, Item = _fix.Surgery,
            });
            _button.OnPressed += _ => OnPressed?.Invoke(_fix);
        }

        private void Paint(Button button, bool hover) => button.StyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = hover ? BioMonitorColors.Dim : button == _button ? BioMonitorColors.FillOk : BioMonitorColors.Header,
            BorderColor = BioMonitorColors.Bright,
            BorderThickness = new Thickness(1),
        };

        public void Set(BioMonitorFix fix)
        {
            _fix = fix;
            var part = Loc.GetString($"body-part-name-{((TargetBodyPart) fix.Part).ToString().ToLowerInvariant()}");
            var name = fix.Problem == BioMonitorProblem.Missing && fix.Name == string.Empty ? part
                : fix.Problem is BioMonitorProblem.Organ or BioMonitorProblem.Scar or BioMonitorProblem.Missing ? Loc.GetString($"bio-monitor-organ-{fix.Name}") : fix.Name;
            _problem.Text = Loc.GetString($"bio-monitor-fix-{fix.Problem.ToString().ToLowerInvariant()}",
                ("part", part), ("name", name), ("amount", $"{fix.Amount:0.#}"), ("percent", $"{fix.Amount:0}"), ("more", fix.More));
            _problem.FontColorOverride = fix.Problem is BioMonitorProblem.InternalBleeding or BioMonitorProblem.Bleeding
                or BioMonitorProblem.Organ or BioMonitorProblem.Missing || fix.Problem == BioMonitorProblem.Infection && fix.Amount >= 50f
                ? BioMonitorColors.Danger : BioMonitorColors.Warn;
            _problem.ToolTip = _problem.Text;

            var ready = fix.Need == string.Empty;
            _how.Text = !ready ? Loc.GetString(fix.Need, ("items", BioMonitorWindow.NeedList(fix.Needs, 2)))
                : fix.ItemName == string.Empty ? string.Empty : Loc.GetString("bio-monitor-fix-using", ("item", fix.ItemName));
            _how.FontColorOverride = ready ? BioMonitorColors.Text : BioMonitorColors.Bright;
            _how.ToolTip = fix.Needs.Count > 0 ? Loc.GetString(fix.Need, ("items", BioMonitorWindow.NeedList(fix.Needs))) : _how.Text;
            _icon.Texture = BioMonitorStage.PrototypeIcon(fix.Prototype);
            _button.Visible = ready;
            _surgery.Visible = ready && fix.Surgery != null;
            _button.Text = Loc.GetString($"bio-monitor-fix-do-{(fix.Problem == BioMonitorProblem.InternalBleeding ? "internal" : fix.Kind.ToString().ToLowerInvariant())}");
        }
    }
}
