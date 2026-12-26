// #Reclamation Project - the augment screen from the approved "ripperdoc screen" mock-up, opened with the
// bio-monitor's AUGMENTS button: the body in the middle, a card per augment slot with a line to it, the
// capacity bar and the picked augment's details at the bottom. Pip-Boy green or Institute, like the bio-monitor.
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Cyberware;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed class AugmentScreenWindow : DefaultWindow
{
    private readonly AugmentScreenStage _stage = new();
    private float _refresh;

    public NetEntity Target => _stage.State?.Target ?? NetEntity.Invalid;

    /// <summary>Asks the server for fresh data every couple of seconds while open.</summary>
    public event Action? OnRefresh;

    public AugmentScreenWindow(bool institute)
    {
        Title = Loc.GetString(institute ? "augment-screen-title-institute" : "augment-screen-title");
        MinSize = new Vector2(560, 420);
        SetSize = new Vector2(880, 720);
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, HorizontalExpand = true };
        scroll.AddChild(_stage);
        Contents.AddChild(scroll);
    }

    public void UpdateState(CyberAugmentScreenState state) => _stage.SetState(state);

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _refresh += args.DeltaSeconds;
        if (_refresh < 2f)
            return;
        _refresh = 0f;
        OnRefresh?.Invoke();
    }
}

public sealed class AugmentScreenStage : Control
{
    // Layout in the mock-up's pixels (860 wide).
    private const float W = 860f, H = 700f;
    private const float HeadH = 58f, CardW = 230f, Gap = 6f, RowH = 22f, CardHead = 17f;
    private const float FootY = 600f;
    private const float DollScale = 2.6f;
    private static readonly float DollX = W / 2f - BioMonitorMaps.DollW * DollScale / 2f, DollY = 150f;

    private static readonly CyberSlot[] LeftColumn =
        { CyberSlot.Brain, CyberSlot.Eyes, CyberSlot.Spine, CyberSlot.Heart, CyberSlot.Liver, CyberSlot.Skeleton, CyberSlot.RightArm };
    private static readonly CyberSlot[] RightColumn =
        { CyberSlot.Lungs, CyberSlot.Kidneys, CyberSlot.Stomach, CyberSlot.Chest, CyberSlot.Muscle, CyberSlot.LeftArm, CyberSlot.Legs };

    /// <summary>Where each slot's line meets the body, in doll pixels.</summary>
    private static readonly Dictionary<CyberSlot, Vector2> Anchor = new()
    {
        [CyberSlot.Brain] = new(63, 5),
        [CyberSlot.Eyes] = new(60, 12),
        [CyberSlot.Spine] = new(63, 40),
        [CyberSlot.Heart] = new(58, 32),
        [CyberSlot.Liver] = new(56, 46),
        [CyberSlot.Skeleton] = new(58, 70),
        [CyberSlot.RightArm] = new(26, 28),
        [CyberSlot.Lungs] = new(69, 29),
        [CyberSlot.Kidneys] = new(70, 54),
        [CyberSlot.Stomach] = new(66, 44),
        [CyberSlot.Chest] = new(72, 36),
        [CyberSlot.Muscle] = new(88, 27),
        [CyberSlot.LeftArm] = new(102, 28),
        [CyberSlot.Legs] = new(69, 88),
    };

    public CyberAugmentScreenState? State;
    private Texture? _dollTex;
    private Vector2? _mouse;
    private CyberScreenAugment? _selected;
    private readonly List<(UIBox2 Box, CyberScreenAugment Aug)> _rows = new();
    private static readonly Dictionary<string, Texture?> Icons = new();

    public AugmentScreenStage()
    {
        MouseFilter = MouseFilterMode.Stop;
        HorizontalExpand = true;
    }

    public void SetState(CyberAugmentScreenState state)
    {
        State = state;
        if (_selected != null)
            _selected = state.Augments.FirstOrDefault(a => a.Entity == _selected.Entity);
        _selected ??= state.Augments.FirstOrDefault();
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var w = float.IsFinite(availableSize.X) ? MathF.Min(W, MathF.Max(300f, availableSize.X)) : W;
        return new Vector2(w, w * H / W);
    }

    private float Ui => PixelSize.X > 0 ? PixelSize.X / W : UIScale;
    private Vector2 Px(Vector2 p) => p * Ui;
    private UIBox2 Px(UIBox2 b) => new(b.TopLeft * Ui, b.BottomRight * Ui);
    private Vector2? MouseStage => _mouse is { } m ? m / Ui : null;

    #region Colours

    private static bool Inst => BioMonitorColors.Institute;
    private static Color Bg => Inst ? Color.FromHex("#111920") : Color.FromHex("#0b1a06");
    private static Color Panel => Inst ? Color.FromHex("#16212b") : Color.FromHex("#0f2208");
    private static Color Sel => Inst ? Color.FromHex("#7FD3F0") : Color.FromHex("#d9f5b0");
    private static Color Glow => Inst ? Color.FromHex("#5cc8f0") : Color.FromHex("#7dd33a");
    private static Color Body => Inst ? Color.FromHex("#5aa6cc") : Color.FromHex("#7db842");

    private static Color Mix(Color c, Color bg, float f) =>
        new(c.R * f + bg.R * (1 - f), c.G * f + bg.G * (1 - f), c.B * f + bg.B * (1 - f));

    #endregion

    private static int Limit(CyberSlot slot) => slot is CyberSlot.Spine or CyberSlot.Eyes or CyberSlot.Liver ? 1 : 2;

    private static float CardHeight(CyberSlot slot) => CardHead + Limit(slot) * RowH + 4f;

    private static UIBox2 CardBox(CyberSlot slot)
    {
        var left = Array.IndexOf(LeftColumn, slot) >= 0;
        var column = left ? LeftColumn : RightColumn;
        var y = HeadH + 4f;
        foreach (var s in column)
        {
            if (s == slot)
                break;
            y += CardHeight(s) + Gap;
        }

        var x = left ? 12f : W - 12f - CardW;
        return UIBox2.FromDimensions(new Vector2(x, y), new Vector2(CardW, CardHeight(slot)));
    }

    private static Texture? IconFor(string proto)
    {
        if (string.IsNullOrEmpty(proto))
            return null;
        if (Icons.TryGetValue(proto, out var tex))
            return tex;
        try
        {
            var protos = IoCManager.Resolve<IPrototypeManager>();
            var sprites = IoCManager.Resolve<IEntitySystemManager>().GetEntitySystem<SpriteSystem>();
            tex = protos.TryIndex<EntityPrototype>(proto, out var p) ? sprites.GetPrototypeIcon(p).Default : null;
        }
        catch
        {
            tex = null;
        }

        Icons[proto] = tex;
        return tex;
    }

    private void BuildDoll()
    {
        var img = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(BioMonitorMaps.DollW, BioMonitorMaps.DollH);
        char At(int x, int y) => x < 0 || y < 0 || x >= BioMonitorMaps.DollW || y >= BioMonitorMaps.DollH ? '.' : BioMonitorMaps.DollRows[y][x];
        var bg = Bg;
        for (var y = 0; y < BioMonitorMaps.DollH; y++)
        for (var x = 0; x < BioMonitorMaps.DollW; x++)
        {
            var ch = At(x, y);
            if (ch == '.')
                continue;
            var edge = At(x - 1, y) == '.' || At(x + 1, y) == '.' || At(x, y - 1) == '.' || At(x, y + 1) == '.';
            var c = Mix(Body, bg, edge ? 1f : (x + y) % 4 == 0 ? 0.42f : 0.3f);
            img[x, y] = new SixLabors.ImageSharp.PixelFormats.Rgba32(c.R, c.G, c.B, 1f);
        }

        _dollTex = Texture.LoadFromImage(img);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (State is not { } state)
            return;
        if (_dollTex == null)
            BuildDoll();

        var font = BioMonitorColors.Font;
        _rows.Clear();

        handle.DrawRect(Px(new UIBox2(0, 0, W, H)), Bg);
        var grid = BioMonitorColors.Text.WithAlpha(0.06f);
        for (var gx = 0f; gx < W; gx += 40)
            handle.DrawLine(Px(new Vector2(gx, HeadH)), Px(new Vector2(gx, FootY)), grid);
        for (var gy = HeadH; gy < FootY; gy += 40)
            handle.DrawLine(Px(new Vector2(0, gy)), Px(new Vector2(W, gy)), grid);

        // Header: SUBJECT + name on the left, race + brain link on the right.
        Text(handle, font, Loc.GetString("augment-screen-subject"), 18, 10, 0.75f, BioMonitorColors.Dim);
        Text(handle, font, state.Name.ToUpperInvariant(), 18, 26, 1.25f, BioMonitorColors.Bright);
        TextRight(handle, font, state.Species.ToUpperInvariant(), W - 18, 12, 0.85f, BioMonitorColors.Dim);
        if (state.BrainLinkOnline)
            TextRight(handle, font, Loc.GetString("augment-screen-brain-link"), W - 18, 30, 0.85f, BioMonitorColors.Dim);

        if (!state.CanHaveAugments || state.Blocked)
        {
            var msg = Loc.GetString(state.Blocked ? "augment-screen-blocked" : "augment-screen-cant");
            var mw = handle.GetDimensions(font, msg, Ui * 1.2f).X;
            handle.DrawString(font, Px(new Vector2(W / 2f, H / 2f)) - new Vector2(mw / 2f, 0), msg, Ui * 1.2f, BioMonitorColors.Warn);
            return;
        }

        // Body.
        handle.DrawTextureRect(_dollTex!, Px(UIBox2.FromDimensions(new Vector2(DollX, DollY),
            new Vector2(BioMonitorMaps.DollW, BioMonitorMaps.DollH) * DollScale)));

        var hoverAug = HoveredAug();
        foreach (var slot in LeftColumn.Concat(RightColumn))
            DrawLine(handle, slot, state, hoverAug);
        foreach (var slot in LeftColumn.Concat(RightColumn))
            DrawCard(handle, font, slot, state, hoverAug);

        DrawFoot(handle, font, state, hoverAug ?? _selected);
    }

    private CyberScreenAugment? HoveredAug()
    {
        if (MouseStage is not { } m)
            return null;
        foreach (var (box, aug) in _rows)
        {
            if (box.Contains(m))
                return aug;
        }
        return null;
    }

    private void DrawLine(DrawingHandleScreen handle, CyberSlot slot, CyberAugmentScreenState state, CyberScreenAugment? hover)
    {
        var box = CardBox(slot);
        var left = Array.IndexOf(LeftColumn, slot) >= 0;
        var on = state.Augments.Any(a => a.Slot == slot && (a == hover || a == _selected));
        var filled = state.Augments.Any(a => a.Slot == slot);
        var target = new Vector2(DollX, DollY) + Anchor[slot] * DollScale;
        var sx = left ? box.Right : box.Left;
        var sy = box.Top + CardHead / 2f;
        var mx = left ? sx + 16 : sx - 16;
        var color = on ? Sel : filled ? BioMonitorColors.Border : BioMonitorColors.Border.WithAlpha(0.35f);
        handle.DrawLine(Px(new Vector2(sx, sy)), Px(new Vector2(mx, sy)), color);
        handle.DrawLine(Px(new Vector2(mx, sy)), Px(target), color);
        if (on)
            handle.DrawLine(Px(new Vector2(mx, sy + 1)), Px(target + new Vector2(0, 1)), color);
        handle.DrawCircle(Px(target), 2.5f * Ui, filled ? Glow : BioMonitorColors.Dim);
    }

    private void DrawCard(DrawingHandleScreen handle, Font font, CyberSlot slot, CyberAugmentScreenState state, CyberScreenAugment? hover)
    {
        var box = CardBox(slot);
        var augs = state.Augments.Where(a => a.Slot == slot).ToList();
        var on = augs.Any(a => a == hover || a == _selected);
        handle.DrawRect(Px(box), Panel.WithAlpha(0.92f));
        handle.DrawRect(Px(box), on ? Sel : augs.Count > 0 ? BioMonitorColors.Border : BioMonitorColors.Border.WithAlpha(0.45f), false);

        Text(handle, font, Loc.GetString($"augment-slot-{slot.ToString().ToLowerInvariant()}").ToUpperInvariant(),
            box.Left + 6, box.Top + 2, 0.62f, BioMonitorColors.Dim);
        var limit = Limit(slot);
        TextRight(handle, font, Loc.GetString(limit == 1 ? "augment-screen-one-slot" : "augment-screen-two-slots"),
            box.Right - 6, box.Top + 2, 0.62f, BioMonitorColors.Dim);

        for (var i = 0; i < limit; i++)
        {
            var row = new UIBox2(box.Left + 4, box.Top + CardHead + i * RowH, box.Right - 4, box.Top + CardHead + (i + 1) * RowH - 2);
            if (i < augs.Count)
            {
                var aug = augs[i];
                _rows.Add((row, aug));
                var picked = aug == hover || aug == _selected;
                if (picked)
                    handle.DrawRect(Px(row), Glow.WithAlpha(0.14f));
                if (IconFor(aug.Prototype) is { } tex)
                    handle.DrawTextureRect(tex, Px(UIBox2.FromDimensions(new Vector2(row.Left + 1, row.Top + 1), new Vector2(18, 18))));
                var working = aug.Active && !aug.Broken && !aug.ShutDown;
                Text(handle, font, aug.Name, row.Left + 24, row.Top + 3, 0.8f, working ? BioMonitorColors.Bright : BioMonitorColors.Dim);
                var tag = aug.NeedsExpander ? Loc.GetString("augment-screen-needs-expander")
                    : aug.Broken ? Loc.GetString("augment-screen-broken")
                    : aug.ShutDown || !aug.Active ? Loc.GetString("augment-screen-offline")
                    : aug.Advanced ? Loc.GetString("augment-screen-adv") : null;
                if (tag != null)
                    TextRight(handle, font, tag, row.Right - 3, row.Top + 4, 0.62f,
                        working && !aug.NeedsExpander ? BioMonitorColors.Bright : BioMonitorColors.Danger);
            }
            else
            {
                var second = i == 1 && limit == 2;
                var text = !second ? Loc.GetString("augment-screen-empty")
                    : state.SecondSlots ? Loc.GetString("augment-screen-empty-second")
                    : Loc.GetString("augment-screen-empty-second-locked");
                handle.DrawRect(Px(UIBox2.FromDimensions(new Vector2(row.Left + 2, row.Top + 3), new Vector2(14, 14))),
                    BioMonitorColors.Border.WithAlpha(0.6f), false);
                Text(handle, font, "+", row.Left + 5, row.Top + 1, 0.8f, BioMonitorColors.Dim);
                Text(handle, font, text, row.Left + 24, row.Top + 4, 0.72f, BioMonitorColors.Dim.WithAlpha(second && !state.SecondSlots ? 0.6f : 1f));
            }
        }
    }

    private void DrawFoot(DrawingHandleScreen handle, Font font, CyberAugmentScreenState state, CyberScreenAugment? detail)
    {
        handle.DrawRect(Px(new UIBox2(0, FootY, W, H)), Mix(BioMonitorColors.Header, Bg, 0.7f));
        handle.DrawLine(Px(new Vector2(0, FootY)), Px(new Vector2(W, FootY)), BioMonitorColors.Border);

        // Capacity.
        var over = state.Used > state.Capacity;
        var parts = Loc.GetString("augment-screen-capacity-parts",
            ("base", state.BaseCapacity), ("neural", state.NeuralBonus), ("expander", state.ExpanderBonus));
        Text(handle, font, Loc.GetString("augment-screen-capacity", ("used", state.Used), ("max", state.Capacity)),
            18, FootY + 10, 0.85f, over ? BioMonitorColors.Danger : BioMonitorColors.Bright);
        Text(handle, font, parts, 18, FootY + 28, 0.62f, BioMonitorColors.Dim);

        var cells = Math.Max(state.Capacity, state.Used);
        var barW = 380f;
        var cw = cells > 0 ? barW / cells : barW;
        for (var i = 0; i < cells; i++)
        {
            var cell = UIBox2.FromDimensions(new Vector2(18 + i * cw, FootY + 46), new Vector2(MathF.Max(1f, cw - 2), 12));
            var color = i >= state.Capacity ? BioMonitorColors.Danger : i < state.Used ? Glow : BioMonitorColors.Border.WithAlpha(0.5f);
            handle.DrawRect(Px(cell), color, i < state.Used || i >= state.Capacity);
        }

        var total = LeftColumn.Concat(RightColumn).Sum(Limit);
        Text(handle, font, Loc.GetString("augment-screen-fitted", ("count", state.Augments.Count), ("total", total)),
            18, FootY + 66, 0.62f, BioMonitorColors.Dim);
        if (state.Overloaded || over)
        {
            // #Reclamation Project - say WHY: too many points, or a 2nd-slot augment with no Body Expander.
            var extra = state.Augments.FirstOrDefault(a => a.NeedsExpander);
            var why = extra != null && !over
                ? Loc.GetString("augment-screen-overloaded-slot",
                    ("slot", Loc.GetString($"augment-slot-{(extra.Slot is CyberSlot.LeftArm or CyberSlot.RightArm ? "arms" : extra.Slot.ToString().ToLowerInvariant())}")))
                : Loc.GetString("augment-screen-overloaded");
            Text(handle, font, why, 200, FootY + 66, 0.62f, BioMonitorColors.Danger);
        }

        // The picked augment.
        var x = 430f;
        if (detail == null)
        {
            Text(handle, font, Loc.GetString("augment-screen-pick"), x, FootY + 12, 0.75f, BioMonitorColors.Dim);
            return;
        }

        Text(handle, font, detail.Name, x, FootY + 8, 0.95f, BioMonitorColors.Bright);
        var y = FootY + 28f;
        foreach (var line in Wrap(handle, font, detail.Description, 0.66f, W - x - 18))
        {
            Text(handle, font, line, x, y, 0.66f, BioMonitorColors.Text);
            y += 14;
            if (y > H - 26)
                break;
        }

        var status = detail.Broken ? Loc.GetString("augment-screen-broken")
            : detail.ShutDown || !detail.Active ? Loc.GetString("augment-screen-offline")
            : Loc.GetString("augment-screen-working");
        var info = Loc.GetString("augment-screen-info",
            ("slot", Loc.GetString($"augment-slot-{detail.Slot.ToString().ToLowerInvariant()}")),
            ("tier", Loc.GetString(detail.Advanced ? "augment-screen-tier-adv" : "augment-screen-tier-normal")),
            ("cost", detail.Cost), ("status", status));
        Text(handle, font, info, x, H - 22, 0.62f, BioMonitorColors.Dim);
    }

    private List<string> Wrap(DrawingHandleScreen handle, Font font, string text, float scale, float width)
    {
        var lines = new List<string>();
        var line = string.Empty;
        foreach (var word in text.Split(' '))
        {
            var test = line.Length == 0 ? word : line + " " + word;
            if (handle.GetDimensions(font, test, Ui * scale).X / Ui > width && line.Length > 0)
            {
                lines.Add(line);
                line = word;
            }
            else
                line = test;
        }

        if (line.Length > 0)
            lines.Add(line);
        return lines;
    }

    private void Text(DrawingHandleScreen handle, Font font, string text, float x, float y, float scale, Color color) =>
        handle.DrawString(font, Px(new Vector2(x, y)), text, Ui * scale, color);

    private void TextRight(DrawingHandleScreen handle, Font font, string text, float right, float y, float scale, Color color)
    {
        var w = handle.GetDimensions(font, text, Ui * scale).X;
        handle.DrawString(font, Px(new Vector2(right, y)) - new Vector2(w, 0), text, Ui * scale, color);
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        _mouse = args.RelativePixelPosition;
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _mouse = null;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;
        var at = args.RelativePixelPosition / Ui;
        foreach (var (box, aug) in _rows)
        {
            if (!box.Contains(at))
                continue;
            _selected = aug;
            args.Handle();
            return;
        }
    }
}
