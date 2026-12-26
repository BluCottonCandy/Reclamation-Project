// #Reclamation Project - Pip-Boy bio-monitor window, laid out like the approved mock-up:
// SCANNED name / STATUS header, the stage (pixel body, part cards, organ scan, hands/belt tray),
// then vitals on the left and the selected part's details on the right.
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed class BioMonitorWindow : DefaultWindow
{
    public event Action<NetEntity>? OnRemove;
    /// <summary>#Reclamation Project - the AUGMENTS button.</summary>
    public event Action? OnAugments;
    /// <summary>Treat this part with this item (null = what's in the active hand).</summary>
    public event Action<TargetBodyPart, NetEntity?>? OnTreat;

    private readonly Label _scannedName = Text("", 20, BioMonitorColors.Bright);
    private readonly Label _status = Text("", 16, BioMonitorColors.Warn);
    private readonly Label _source = Text("", 11, BioMonitorColors.Dim);
    private readonly BioMonitorStage _stage = new();

    /// <summary>#Reclamation Project - the "Stop the bleeding" button.</summary>
    public event Action? OnStopBleed;
    // Not inside the vitals: those are rebuilt every second, which would eat the click.
    private readonly Button _stopBleed = new()
    {
        Text = Loc.GetString("bio-monitor-stop-bleed"),
        ToolTip = Loc.GetString("bio-monitor-stop-bleed-tooltip"),
        Visible = false,
        HorizontalAlignment = HAlignment.Left,
        Margin = new Thickness(0, 0, 0, 6),
    };

    private readonly BoxContainer _vitals = VBox(2);
    private readonly BoxContainer _detail = VBox(2);

    private BioMonitorStateMessage? _state;
    private readonly Dictionary<NetEntity, DateTime> _pending = new();
    private string _detailKey = string.Empty;

    public readonly bool Institute;

    public BioMonitorWindow(bool institute)
    {
        Institute = institute;
        BioMonitorColors.SetTheme(institute);
        Title = Loc.GetString(institute ? "bio-monitor-window-title-institute" : "bio-monitor-window-title");
        MinSize = new Vector2(620, 420);
        SetSize = new Vector2(896, 700);

        var root = VBox();

        // Header: SCANNED / name on the left, STATUS on the right.
        var header = new PanelContainer { PanelOverride = new StyleBoxFlat { BackgroundColor = BioMonitorColors.Background } };
        var headRow = HBox(8);
        headRow.Margin = new Thickness(18, 10, 18, 2);
        var left = VBox();
        left.HorizontalExpand = true;
        left.AddChild(Text(Loc.GetString("bio-monitor-scanned"), 11, BioMonitorColors.Dim));
        left.AddChild(_scannedName);
        left.AddChild(_source);
        headRow.AddChild(left);
        var right = VBox();
        right.AddChild(Text(Loc.GetString("bio-monitor-status"), 11, BioMonitorColors.Dim));
        _status.HorizontalAlignment = HAlignment.Right;
        right.AddChild(_status);
        // #Reclamation Project - AUGMENTS button: opens the augment screen for the scanned body.
        var augments = new Button { Text = Loc.GetString("bio-monitor-augments"), HorizontalAlignment = HAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        augments.OnPressed += _ => OnAugments?.Invoke();
        right.AddChild(augments);
        headRow.AddChild(right);
        header.AddChild(headRow);
        root.AddChild(header);

        _stage.HorizontalAlignment = HAlignment.Stretch;
        _stage.IsPending = item => _pending.ContainsKey(item);
        _stage.OnPartSelected += _ => RefreshDetail(true);
        _stage.OnItemDropped += (part, item) =>
        {
            // A hemostat dropped on a part with something stuck in it pulls that out (like the mock-up).
            var proto = _state?.Carried.FirstOrDefault(c => c.Item == item)?.Prototype;
            var stuck = _state?.Parts.FirstOrDefault(p => (TargetBodyPart) p.Part == part)?.Embedded.FirstOrDefault(e => !_pending.ContainsKey(e.Item));
            if (proto != null && proto.Contains("Hemostat", StringComparison.OrdinalIgnoreCase) && stuck != null)
            {
                RequestRemove(stuck.Item, stuck.Seconds);
                return;
            }

            OnTreat?.Invoke(part, item);
        };
        _stage.OnEmbedClicked += e => RequestRemove(e.Item, e.Seconds);
        var stageBg = new PanelContainer { PanelOverride = new StyleBoxFlat { BackgroundColor = BioMonitorColors.Background } };
        stageBg.AddChild(_stage);
        root.AddChild(stageBg);

        // Foot: vitals | detail.
        var foot = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = BioMonitorColors.Header,
                BorderColor = BioMonitorColors.Border,
                BorderThickness = new Thickness(0, 1, 0, 0),
            },
        };
        var footRow = HBox(18);
        footRow.Margin = new Thickness(18, 10);
        var vitalsSide = VBox();
        vitalsSide.HorizontalExpand = true;
        vitalsSide.SizeFlagsStretchRatio = 1f;
        _stopBleed.OnPressed += _ => OnStopBleed?.Invoke();
        vitalsSide.AddChild(_stopBleed);
        vitalsSide.AddChild(_vitals);
        _detail.HorizontalExpand = true;
        _detail.SizeFlagsStretchRatio = 1.3f;
        footRow.AddChild(vitalsSide);
        footRow.AddChild(_detail);
        foot.AddChild(footRow);
        root.AddChild(foot);

        var background = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = BioMonitorColors.Background },
            VerticalExpand = true,
            HorizontalExpand = true,
        };
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, HorizontalExpand = true };
        scroll.AddChild(root);
        background.AddChild(scroll);
        Contents.AddChild(background);
    }

    private void RequestRemove(NetEntity item, float seconds)
    {
        if (_pending.ContainsKey(item))
            return;

        _pending[item] = DateTime.UtcNow.AddSeconds(seconds + 0.75);
        OnRemove?.Invoke(item);
        RefreshDetail(true);
    }

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_pending.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var expired = _pending.Where(p => p.Value < now).Select(p => p.Key).ToList();
        if (expired.Count == 0)
            return;
        foreach (var item in expired)
            _pending.Remove(item);
        RefreshDetail(true);
    }

    public void UpdateState(BioMonitorStateMessage state)
    {
        _state = state;
        var present = state.Parts.SelectMany(p => p.Embedded).Select(e => e.Item).ToHashSet();
        foreach (var item in _pending.Keys.Where(i => !present.Contains(i)).ToList())
            _pending.Remove(item);

        _stage.SetState(state);

        _scannedName.Text = state.TargetName.ToUpperInvariant();
        var source = Loc.GetString(state.InstituteStyle ? "bio-monitor-source-institute" : state.Source switch
        {
            BioMonitorSource.PipBoy => "bio-monitor-source-pipboy",
            BioMonitorSource.Admin => "bio-monitor-source-admin",
            BioMonitorSource.Intelligence => state.Self ? "bio-monitor-source-intelligence" : "bio-monitor-source-assessment",
            _ => "bio-monitor-source-scanner",
        });
        _source.Text = state.Self ? source : $"{source} - {Loc.GetString("bio-monitor-patient", ("name", state.TargetName))}";
        var bleeding = state.BleedRate > 0f || state.InternalBleeding;
        (_status.Text, _status.FontColorOverride) =
            state.Dead ? (Loc.GetString("bio-monitor-status-dead"), BioMonitorColors.Danger)
            : state.Critical ? (Loc.GetString("bio-monitor-status-crit"), BioMonitorColors.Danger)
            : bleeding ? (Loc.GetString("bio-monitor-status-bleeding"), BioMonitorColors.Warn)
            : state.Overall < 70f ? (Loc.GetString("bio-monitor-status-injured"), BioMonitorColors.Warn)
            : (Loc.GetString("bio-monitor-status-stable"), BioMonitorColors.Text);

        _stopBleed.Visible = state.InternalBleeding && !state.Dead;
        BuildVitals(state, bleeding);
        RefreshDetail(false);
    }

    private void BuildVitals(BioMonitorStateMessage state, bool bleeding)
    {
        _vitals.RemoveAllChildren();
        var top = HBox();
        var lbl = Text(Loc.GetString("bio-monitor-overall").ToUpperInvariant(), 11, BioMonitorColors.Dim);
        lbl.HorizontalExpand = true;
        top.AddChild(lbl);
        top.AddChild(Text($"{state.Overall:0}%", 22, BioMonitorColors.Bright));
        _vitals.AddChild(top);
        _vitals.AddChild(new BioMonitorBar { Value = state.Overall, Color = BioMonitorStage.TextFor(state.Overall) });
        AddTotalDamage(state);
        _vitals.AddChild(Row(Loc.GetString("bio-monitor-pulse-header"), $"{state.Pulse} BPM"));
        _vitals.AddChild(Row(Loc.GetString("bio-monitor-blood"),
            bleeding ? $"{state.Blood:0}% · {Loc.GetString("bio-monitor-bleeding")}" : $"{state.Blood:0}%",
            bleeding || state.Blood < 90f ? BioMonitorColors.Warn : null));
        var stage = state.Radiation switch { <= 0f => "none", < 25f => "minor", < 50f => "advanced", < 100f => "critical", _ => "deadly" };
        _vitals.AddChild(Row(Loc.GetString("bio-monitor-rads"),
            $"{state.Radiation:0} · {Loc.GetString($"bio-monitor-rad-stage-{stage}")}",
            state.Radiation >= 50f ? BioMonitorColors.Danger : state.Radiation > 0f ? BioMonitorColors.Warn : null));
        if (state.RadExposure > 0.01f)
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-rad-exposure", ("rate", $"{state.RadExposure:0.0}")), 12, BioMonitorColors.Warn));
        if (state.TemperatureC is { } temp)
            _vitals.AddChild(Row(Loc.GetString("bio-monitor-temp"), $"{temp:0.0} C"));
        if (state.Hunger != string.Empty)
            _vitals.AddChild(Row(Loc.GetString("bio-monitor-hunger"), state.Hunger));
        if (state.Thirst != string.Empty)
            _vitals.AddChild(Row(Loc.GetString("bio-monitor-thirst"), state.Thirst));
        if (state.Suffocation > 0f)
            _vitals.AddChild(Row(Loc.GetString("bio-monitor-breathing"), Loc.GetString("bio-monitor-breathing-bad"), BioMonitorColors.Danger));
        if (state.PoisonDamage > 0f)
            _vitals.AddChild(Row(Loc.GetString("bio-monitor-poisoned"), $"{state.PoisonDamage:0}", BioMonitorColors.Danger));
        if (state.InternalBleeding)
        {
            // #Reclamation Project - everyone reads it by name now, and the button above fixes it (user, 2026-12-25).
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-internal-bleeding"), 13, BioMonitorColors.Danger));
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-internal-bleeding-help"), 11, BioMonitorColors.Dim));
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-internal-bleeding-help-surgery"), 11, BioMonitorColors.Dim));
        }
        // Organ injuries the scan found (heart, lungs, missing organs...).
        if (state.OrganFindings.Count > 0)
        {
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-organ-injuries"), 11, BioMonitorColors.Dim));
            foreach (var finding in state.OrganFindings)
                _vitals.AddChild(Text(finding, 12, BioMonitorColors.Warn));
        }

        if (state.Packed)
            _vitals.AddChild(Text(Loc.GetString("self-treat-packed"), 12, BioMonitorColors.Warn));
        if (state.SyntheticPatient)
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-synthetic"), 12, BioMonitorColors.Dim));

        _vitals.AddChild(Text(Loc.GetString("bio-monitor-chems-header").ToUpperInvariant(), 11, BioMonitorColors.Dim));
        if (state.Chemicals.Count == 0)
            _vitals.AddChild(Text(Loc.GetString("bio-monitor-in-blood-none"), 12, BioMonitorColors.Dim));
        foreach (var chem in state.Chemicals)
        {
            var (tag, color) = chem.Kind switch
            {
                BioMonitorChemKind.Poison => ("bio-monitor-chem-poison", BioMonitorColors.Danger),
                BioMonitorChemKind.Drug => ("bio-monitor-chem-drug", BioMonitorColors.Warn),
                BioMonitorChemKind.Medicine => ("bio-monitor-chem-medicine", BioMonitorColors.Text),
                _ => ("bio-monitor-chem-other", BioMonitorColors.Dim),
            };
            _vitals.AddChild(Row($"{chem.Name} {chem.Quantity:0.#}u", Loc.GetString(tag).ToUpperInvariant(), color, 12, color));
        }
    }

    /// <summary>The selected part. Buttons are only rebuilt when something changed, so the 1 s refresh can't eat a click.</summary>
    private void RefreshDetail(bool force)
    {
        if (_state == null)
            return;

        var part = _stage.Selected;
        var parts = _state.Parts.ToDictionary(p => (TargetBodyPart) p.Part, p => p);
        parts.TryGetValue(part, out var limb);
        var key = $"{part}|{_stage.OrgansOn}|{_state.ViewerHasTool}|{_state.ViewerSkilled}|{limb?.Health:0}|{limb?.Fracture}|{limb?.Splinted}|{limb?.FractureHealing:0}|"
                  + string.Join(",", limb?.Damage.Select(d => $"{d.Key}{d.Value:0}") ?? Array.Empty<string>()) + "|"
                  + string.Join(",", limb?.Embedded.Select(e => $"{e.Item.Id}:{e.Seconds}:{e.NeedsTool}:{_pending.ContainsKey(e.Item)}") ?? Array.Empty<string>())
                  + "|" + string.Join(",", _state.Organs.Select(o => $"{o.Key}{o.Health:0}{o.Missing}{o.Cyber}"));
        if (!force && key == _detailKey)
            return;
        _detailKey = key;
        _detail.RemoveAllChildren();

        var name = Loc.GetString($"body-part-name-{part.ToString().ToLowerInvariant()}");
        if (limb == null || limb.Missing)
        {
            _detail.AddChild(Row(name, Loc.GetString("bio-monitor-limb-missing"), BioMonitorColors.Danger, 16, BioMonitorColors.Bright));
            return;
        }

        _detail.AddChild(Row(name, $"{limb.Health:0}%", BioMonitorStage.TextFor(limb.Health), 16, BioMonitorColors.Bright));
        if (limb.Damage.Count == 0)
            _detail.AddChild(Text(Loc.GetString("bio-monitor-no-damage"), 12, BioMonitorColors.Dim));
        foreach (var (type, amount) in limb.Damage.OrderByDescending(d => d.Value))
            _detail.AddChild(Row(type, $"{amount:0.#}"));

        if (limb.Fracture)
        {
            _detail.AddChild(Text(Loc.GetString(limb.Splinted ? "bio-monitor-fracture-splinted" : "bio-monitor-fracture",
                ("healed", $"{limb.FractureHealing:0}")), 13, limb.Splinted ? BioMonitorColors.Warn : BioMonitorColors.Danger));
            _detail.AddChild(Text(Loc.GetString("bio-monitor-fracture-time", ("minutes", limb.FractureMinutesLeft)), 11, BioMonitorColors.Dim));
        }

        foreach (var group in limb.Embedded.GroupBy(e => (e.Prototype, e.Name)))
        {
            var first = group.First();
            var count = group.Count();
            var row = new PanelContainer
            {
                PanelOverride = new StyleBoxFlat { BorderColor = BioMonitorColors.Border, BorderThickness = new Thickness(1) },
                Margin = new Thickness(0, 4, 0, 0),
            };
            var box = HBox(8);
            box.Margin = new Thickness(6, 4);
            box.AddChild(Text(count > 1 ? $"{first.Name} x{count}" : first.Name, 13));
            var info = first.NeedsTool ? Loc.GetString("bio-monitor-how-needs-tool")
                : first.BleedRisk <= 0f ? Loc.GetString("bio-monitor-bleed-risk-none")
                : Loc.GetString(first.HeavyBleed ? "bio-monitor-bleed-risk-heavy" : "bio-monitor-bleed-risk", ("percent", $"{first.BleedRisk * 100f:0}"));
            var infoLabel = Text(info, 11, first.NeedsTool || first.HeavyBleed ? BioMonitorColors.Danger : BioMonitorColors.Dim);
            infoLabel.HorizontalExpand = true;
            box.AddChild(infoLabel);

            var busy = group.Any(e => _pending.ContainsKey(e.Item));
            var next = group.FirstOrDefault(e => !_pending.ContainsKey(e.Item)) ?? first;
            var button = new Button
            {
                Text = Loc.GetString(busy ? "bio-monitor-removing" : "bio-monitor-remove").ToUpperInvariant(),
                Disabled = busy || first.NeedsTool,
            };
            var item = next.Item;
            var seconds = next.Seconds;
            button.OnPressed += _ => RequestRemove(item, seconds);
            box.AddChild(button);
            row.AddChild(box);
            _detail.AddChild(row);
        }

        // Organs on the head and torso.
        if (part is TargetBodyPart.Head or TargetBodyPart.Torso)
        {
            var head = HBox();
            var lbl = Text(Loc.GetString("bio-monitor-organs").ToUpperInvariant(), 11, BioMonitorColors.Dim);
            lbl.HorizontalExpand = true;
            head.AddChild(lbl);
            var view = new Button { Text = Loc.GetString(_stage.OrgansOn ? "bio-monitor-back-to-body" : "bio-monitor-view-organs") };
            view.OnPressed += _ =>
            {
                _stage.OrgansOn = !_stage.OrgansOn;
                RefreshDetail(true);
            };
            head.AddChild(view);
            head.Margin = new Thickness(0, 8, 0, 0);
            _detail.AddChild(head);

            foreach (var organ in _state.Organs)
            {
                if ((organ.Key is "brain" or "eyes") != (part == TargetBodyPart.Head))
                    continue;
                var line = HBox(6);
                line.AddChild(new TextureRect
                {
                    Texture = BioMonitorStage.OrganIconPublic(organ.Key),
                    SetSize = new Vector2(16, 16),
                    Stretch = TextureRect.StretchMode.KeepAspectCentered,
                });
                var n = Text((organ.Cyber ? Loc.GetString("bio-monitor-organ-cyber") + " " : "") + Loc.GetString($"bio-monitor-organ-{organ.Key}"), 12,
                    organ.Cyber ? Color.FromHex("#7FD3F0") : BioMonitorColors.Text);
                n.MinWidth = 110;
                line.AddChild(n);
                line.AddChild(new BioMonitorBar
                {
                    Value = organ.Missing ? 0f : organ.Health,
                    Color = organ.Cyber ? Color.FromHex("#7FD3F0") : BioMonitorStage.TextFor(organ.Health),
                    HorizontalExpand = true,
                    VerticalAlignment = VAlignment.Center,
                });
                line.AddChild(Text(organ.Missing ? Loc.GetString("bio-monitor-organ-removed") : $"{organ.Health:0}%", 12,
                    organ.Missing ? BioMonitorColors.Dim : BioMonitorStage.TextFor(organ.Health)));
                _detail.AddChild(line);
            }
        }

        if (_state.Self && !_state.Dead)
            _detail.AddChild(Text(Loc.GetString("bio-monitor-drag-help"), 11, BioMonitorColors.Dim));
    }

    // #Reclamation Project - player request: the whole-body damage that topicals and stims heal, by group and
    // type (e.g. "Brute 25 - Blunt 20 · Slash 5"), so a doctor can see what to use instead of guessing.
    private static readonly string[] DamageGroupOrder = { "Brute", "Burn", "Toxin", "Airloss", "Genetic" };

    private void AddTotalDamage(BioMonitorStateMessage state)
    {
        var protos = IoCManager.Resolve<Robust.Shared.Prototypes.IPrototypeManager>();
        var hurt = state.BodyDamage.Where(d => d.Value >= 0.5f).ToDictionary(d => d.Key, d => d.Value);
        _vitals.AddChild(Row(Loc.GetString("bio-monitor-damage"),
            hurt.Count == 0 ? Loc.GetString("bio-monitor-damage-none") : $"{state.TotalDamage:0}",
            hurt.Count == 0 ? null : BioMonitorColors.Warn));
        if (hurt.Count == 0)
            return;

        string TypeName(string id) =>
            protos.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>(id, out var t) ? t.LocalizedName : id;

        var shown = new HashSet<string>();
        foreach (var groupId in DamageGroupOrder)
        {
            if (!protos.TryIndex<Content.Shared.Damage.Prototypes.DamageGroupPrototype>(groupId, out var group))
                continue;

            var types = group.DamageTypes.Where(hurt.ContainsKey).OrderByDescending(t => hurt[t]).ToList();
            if (types.Count == 0)
                continue;

            shown.UnionWith(types);
            var sum = types.Sum(t => hurt[t]);
            _vitals.AddChild(Row($"  {group.LocalizedName} {sum:0}",
                string.Join(" · ", types.Select(t => $"{TypeName(t)} {hurt[t]:0}")), BioMonitorColors.Warn, 12, BioMonitorColors.Warn));
        }

        // Anything outside those groups, on its own line.
        foreach (var (type, amount) in hurt.Where(d => !shown.Contains(d.Key)).OrderByDescending(d => d.Value))
            _vitals.AddChild(Row($"  {TypeName(type)}", $"{amount:0}", BioMonitorColors.Warn, 12, BioMonitorColors.Warn));
    }

    #region Little helpers

    private static Label Text(string text, int size = 13, Color? color = null) =>
        new() { Text = text, FontColorOverride = color ?? BioMonitorColors.Text, ClipText = false };

    private static BoxContainer VBox(int sep = 0) =>
        new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = sep };

    private static BoxContainer HBox(int sep = 0) =>
        new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = sep };

    private static BoxContainer Row(string left, string right, Color? rightColor = null, int size = 13, Color? leftColor = null)
    {
        var row = HBox(6);
        var l = Text(left, size, leftColor);
        l.HorizontalExpand = true;
        row.AddChild(l);
        row.AddChild(Text(right, size, rightColor));
        return row;
    }

    #endregion
}
