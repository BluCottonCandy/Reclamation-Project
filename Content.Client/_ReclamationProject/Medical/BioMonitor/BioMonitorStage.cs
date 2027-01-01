// #Reclamation Project - bio-monitor "stage": the approved mock-up's layout drawn in the game.
// Pixel body in the middle (scale 3), an injury card for each body part on the left/right with a line to it,
// injury icons on the body, a VIEW ORGANS scan, and the HANDS / BELT tray you drag medical items from onto a part.
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed class BioMonitorStage : Control
{
    // Layout, in the mock-up's pixels (860 wide).
    public const float W = 860f, StageH = 480f, TrayH = 60f;
    private const float Scale = 3f, CardW = 200f, CardH = 82f;
    private static readonly float DollX = 430f - BioMonitorMaps.DollW * Scale / 2f, DollY = 30f;
    private const float OrganScale = 3f;
    private static readonly UIBox2 OrganButton = new(370, 448, 490, 468);

    private static readonly TargetBodyPart[] PartOrder =
    {
        TargetBodyPart.Head, TargetBodyPart.Torso, TargetBodyPart.RightArm, TargetBodyPart.RightHand, TargetBodyPart.RightLeg,
        TargetBodyPart.RightFoot, TargetBodyPart.LeftArm, TargetBodyPart.LeftHand, TargetBodyPart.LeftLeg, TargetBodyPart.LeftFoot,
    };

    // Map letter order: head torso rarm rhand rleg rfoot larm lhand lleg lfoot.
    private static TargetBodyPart PartOfLetter(char c) => PartOrder[c - 'a'];
    private static string KeyOf(TargetBodyPart p) => BioMonitorMaps.DollNames[Array.IndexOf(PartOrder, p)];

    // Cards: the character's right side is on the viewer's left.
    private static readonly TargetBodyPart[] LeftCards =
        { TargetBodyPart.Head, TargetBodyPart.RightArm, TargetBodyPart.RightHand, TargetBodyPart.RightLeg, TargetBodyPart.RightFoot };
    private static readonly TargetBodyPart[] RightCards =
        { TargetBodyPart.Torso, TargetBodyPart.LeftArm, TargetBodyPart.LeftHand, TargetBodyPart.LeftLeg, TargetBodyPart.LeftFoot };

    private static readonly string[] OrganLabelOrder = { "brain", "eyes", "lungs", "heart", "liver", "stomach", "kidneys" };
    private static readonly Dictionary<string, bool> OrganLabelRight = new()
        { ["brain"] = true, ["eyes"] = true, ["lungs"] = true, ["heart"] = true, ["liver"] = false, ["stomach"] = true, ["kidneys"] = true };
    private static readonly Dictionary<string, float> OrganLabelDy = new()
        { ["heart"] = 6, ["lungs"] = -10, ["stomach"] = -6, ["kidneys"] = 4, ["liver"] = -4 };
    private static readonly Dictionary<string, string> OrganLabelAt = new()
        { ["eyes"] = "eye_r", ["lungs"] = "lung_r", ["kidneys"] = "kidney_r" };

    public TargetBodyPart Selected = TargetBodyPart.Torso;
    public bool OrgansOn;
    public bool ShowTray = true;
    public Func<NetEntity, bool>? IsPending;

    public event Action<TargetBodyPart>? OnPartSelected;
    /// <summary>A medical item from the tray was dropped (or clicked, then a part clicked).</summary>
    public event Action<TargetBodyPart, NetEntity>? OnItemDropped;
    /// <summary>An embedded-object icon on the body was clicked: pull it out.</summary>
    public event Action<BioMonitorEmbedState>? OnEmbedClicked;

    private BioMonitorStateMessage? _state;
    private Dictionary<TargetBodyPart, BioMonitorPartState> _parts = new();
    private readonly Dictionary<TargetBodyPart, List<Vector2>> _pixels = new();
    private Texture? _dollTex, _organTex;
    private bool _dirty = true;

    private Vector2? _mouse;
    private NetEntity? _dragging, _picked;
    private Vector2 _dragStart;
    private bool _dragMoved;
    private readonly List<(UIBox2 Box, BioMonitorCarriedItem Item)> _trayBoxes = new();
    private readonly List<(Vector2 Pos, BioMonitorEmbedState Item)> _embedDots = new();

    private static readonly Dictionary<string, Texture?> Icons = new();

    public BioMonitorStage()
    {
        MouseFilter = MouseFilterMode.Stop;
        HorizontalExpand = true;

        foreach (var c in "abcdefghij")
            _pixels[PartOfLetter(c)] = new List<Vector2>();
        for (var y = 0; y < BioMonitorMaps.DollH; y++)
        for (var x = 0; x < BioMonitorMaps.DollW; x++)
        {
            var ch = BioMonitorMaps.DollRows[y][x];
            if (ch != '.')
                _pixels[PartOfLetter(ch)].Add(new Vector2(x + 0.5f, y + 0.5f));
        }
    }

    public void SetState(BioMonitorStateMessage state)
    {
        _state = state;
        _parts = state.Parts.ToDictionary(p => (TargetBodyPart) p.Part, p => p);
        if (ShowTray != state.Self)
            InvalidateMeasure();
        ShowTray = state.Self;
        _dirty = true;
    }

    public void Select(TargetBodyPart part)
    {
        Selected = part;
        _dirty = true;
        OnPartSelected?.Invoke(part);
    }

    #region Colours

    private static bool Inst => BioMonitorColors.Institute;
    private static Color Bg => Inst ? Color.FromHex("#111920") : Color.FromHex("#0b1a06");
    private static Color PanelC => Inst ? Color.FromHex("#16212b") : Color.FromHex("#0f2208");
    private static Color Sel => Inst ? Color.FromHex("#7FD3F0") : Color.FromHex("#d9f5b0");
    private static Color Glow => Inst ? Color.FromHex("#5cc8f0") : Color.FromHex("#7dd33a");
    private static Color Ok => Inst ? Color.FromHex("#5aa6cc") : Color.FromHex("#7db842");
    private static Color Hurt => Inst ? Color.FromHex("#d4a04f") : Color.FromHex("#e0a030");
    private static Color Crit => Inst ? Color.FromHex("#d86a62") : Color.FromHex("#e04a40");
    private static Color Sev(float hp) => hp >= 70f ? Ok : hp >= 35f ? Hurt : Crit;
    public static Color TextFor(float hp) => hp >= 70f ? BioMonitorColors.Text : hp >= 35f ? BioMonitorColors.Warn : BioMonitorColors.Danger;

    private static Color Mix(Color c, Color bg, float f) =>
        new(c.R * f + bg.R * (1 - f), c.G * f + bg.G * (1 - f), c.B * f + bg.B * (1 - f));

    #endregion

    #region Textures

    private static Texture? Icon(string rsi, string state)
    {
        var key = rsi + ":" + state;
        if (Icons.TryGetValue(key, out var tex))
            return tex;
        tex = null;
        try
        {
            var cache = IoCManager.Resolve<IResourceCache>();
            if (cache.TryGetResource<RSIResource>(new Robust.Shared.Utility.ResPath("/Textures/" + rsi), out var res)
                && res.RSI.TryGetState(state, out var s))
                tex = s.Frame0;
        }
        catch
        {
            // Missing art just isn't drawn.
        }

        Icons[key] = tex;
        return tex;
    }

    private const string Med = "_Nuclear14/Objects/Specific/Medical/ms13_medical.rsi";
    private const string OrganRsi = "Mobs/Species/Human/organs.rsi";
    private static Texture? BleedIcon => Icon("Interface/Alerts/bleed.rsi", "bleed5");
    private static Texture? ShrapnelIcon => Icon("Objects/Materials/Shards/shrapnel.rsi", "shrapnelsmall");
    private static Texture? BulletIcon => Icon("Objects/Weapons/Guns/Ammunition/Casings/ammo_casing.rsi", "base");
    private static Texture? SplintIcon => Icon(Med, "splint_wood");
    private static Texture? GauzeIcon => Icon(Med, "gauze");

    private static Texture? OrganIcon(string key) => key switch
    {
        "brain" => Icon(OrganRsi, "brain"),
        "eyes" => Icon(OrganRsi, "eyeball-l"),
        "heart" => Icon(OrganRsi, "heart-on"),
        "lungs" => Icon(OrganRsi, "lung-l"),
        "liver" => Icon(OrganRsi, "liver"),
        "kidneys" => Icon(OrganRsi, "kidney-l"),
        "stomach" => Icon(OrganRsi, "stomach"),
        "appendix" => Icon(OrganRsi, "appendix"),
        _ => null,
    };

    public static Texture? OrganIconPublic(string key) => OrganIcon(key);

    private float PartHealth(TargetBodyPart part) =>
        _parts.TryGetValue(part, out var p) && !p.Missing ? p.Health : 0f;

    private void RebuildTextures()
    {
        _dirty = false;
        var bg = Bg;

        var doll = new Image<Rgba32>(BioMonitorMaps.DollW, BioMonitorMaps.DollH);
        char At(int x, int y) => x < 0 || y < 0 || x >= BioMonitorMaps.DollW || y >= BioMonitorMaps.DollH ? '.' : BioMonitorMaps.DollRows[y][x];
        for (var y = 0; y < BioMonitorMaps.DollH; y++)
        for (var x = 0; x < BioMonitorMaps.DollW; x++)
        {
            var ch = At(x, y);
            if (ch == '.')
                continue;
            var part = PartOfLetter(ch);
            var missing = !_parts.TryGetValue(part, out var ps) || ps.Missing;
            var on = part == Selected;
            var edge = At(x - 1, y) != ch || At(x + 1, y) != ch || At(x, y - 1) != ch || At(x, y + 1) != ch;
            Color c;
            if (missing)
                c = edge && (x + y) % 2 == 0 ? BioMonitorColors.Dim : Mix(BioMonitorColors.Dim, bg, 0.12f);
            else
            {
                var sev = Sev(ps!.Health);
                c = edge && on ? Sel : Mix(sev, bg, edge ? 1f : on ? 0.78f : 0.6f);
            }
            doll[x, y] = new Rgba32(c.R, c.G, c.B, 1f);
        }
        _dollTex = Texture.LoadFromImage(doll);

        var organs = _state?.Organs.ToDictionary(o => o.Key) ?? new Dictionary<string, BioMonitorOrganState>();
        var img = new Image<Rgba32>(BioMonitorMaps.OrganW, BioMonitorMaps.OrganH);
        char B(int x, int y) => x < 0 || y < 0 || x >= BioMonitorMaps.OrganW || y >= BioMonitorMaps.OrganH ? '.' : BioMonitorMaps.OrganBody[y][x];
        char Q(int x, int y) => x < 0 || y < 0 || x >= BioMonitorMaps.OrganW || y >= BioMonitorMaps.OrganH ? '.' : BioMonitorMaps.OrganRows[y][x];
        for (var y = 0; y < BioMonitorMaps.OrganH; y++)
        for (var x = 0; x < BioMonitorMaps.OrganW; x++)
        {
            var b = B(x, y);
            var q = Q(x, y);
            if (b == '.' && q == '.')
                continue;
            Color c;
            if (q != '.')
            {
                var piece = BioMonitorMaps.OrganNames[q - 'a'];
                var organ = BioMonitorMaps.OrganOf[piece];
                var edge = Q(x - 1, y) != q || Q(x + 1, y) != q || Q(x, y - 1) != q || Q(x, y + 1) != q;
                if (!organs.TryGetValue(organ, out var os))
                {
                    // Looks only: windpipe, intestines, appendix (no health in the game).
                    var wave = organ == "small_int" && (x + 2 * (y / 2)) % 4 == 0;
                    c = Mix(BioMonitorColors.Text, bg, edge ? 0.75f : wave ? 0.22f : 0.38f);
                }
                else if (os.Missing)
                    c = edge && (x + y) % 2 == 0 ? BioMonitorColors.Dim : Mix(Sev(PartHealth(TargetBodyPart.Torso)), bg, 0.14f);
                else
                {
                    var col = os.Cyber ? Color.FromHex("#7FD3F0") : Sev(os.Health);
                    c = Mix(col, bg, edge ? 1f : 0.7f);
                }
            }
            else
            {
                var part = PartOfLetter(b);
                var edge = B(x - 1, y) != b || B(x + 1, y) != b || B(x, y - 1) != b || B(x, y + 1) != b;
                c = edge && part == Selected ? Sel : Mix(Sev(PartHealth(part)), bg, edge ? 1f : 0.14f);
            }
            img[x, y] = new Rgba32(c.R, c.G, c.B, 1f);
        }
        _organTex = Texture.LoadFromImage(img);
    }

    #endregion

    #region Geometry

    private static Vector2 DollToStage(Vector2 p) => new(DollX + p.X * Scale, DollY + p.Y * Scale);

    private static UIBox2 CardBox(TargetBodyPart part)
    {
        var i = Array.IndexOf(LeftCards, part);
        if (i >= 0)
            return UIBox2.FromDimensions(new Vector2(12, 8 + i * 94), new Vector2(CardW, CardH));
        i = Array.IndexOf(RightCards, part);
        return UIBox2.FromDimensions(new Vector2(W - 12 - CardW, 8 + i * 94), new Vector2(CardW, CardH));
    }

    private static Vector2 OrganOrigin => new((436 - BioMonitorMaps.OrganW * OrganScale) / 2f + 212f, 14f);

    private float TotalH => StageH + (ShowTray ? TrayH : 0f);

    /// <summary>Shrinks to the window's width (never bigger than the mock-up), keeping the shape.</summary>
    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var w = float.IsFinite(availableSize.X) ? MathF.Min(W, MathF.Max(300f, availableSize.X)) : W;
        return new Vector2(w, w * TotalH / W);
    }

    /// <summary>Stage coords -> stage pixels: whatever size the stage got, the whole layout fits it.</summary>
    private float Ui => PixelSize.X > 0 ? PixelSize.X / W : UIScale;
    private Vector2 Px(Vector2 p) => p * Ui;
    private UIBox2 Px(UIBox2 b) => new(b.TopLeft * Ui, b.BottomRight * Ui);
    private Vector2? MouseStage => _mouse is { } m ? m / Ui : null;

    private static bool OnCard(Vector2 stage)
    {
        foreach (var part in PartOrder)
        {
            if (CardBox(part).Contains(stage))
                return true;
        }
        return false;
    }

    private TargetBodyPart? PartAt(Vector2 stage)
    {
        foreach (var part in PartOrder)
        {
            if (CardBox(part).Contains(stage))
                return part;
        }

        if (OrgansOn)
        {
            var o = (stage - OrganOrigin) / OrganScale;
            var ox = (int) MathF.Floor(o.X);
            var oy = (int) MathF.Floor(o.Y);
            if (ox >= 0 && oy >= 0 && ox < BioMonitorMaps.OrganW && oy < BioMonitorMaps.OrganH)
            {
                var b = BioMonitorMaps.OrganBody[oy][ox];
                if (b != '.')
                    return PartOfLetter(b);
            }
            return null;
        }

        var d = (stage - new Vector2(DollX, DollY)) / Scale;
        var x = (int) MathF.Floor(d.X);
        var y = (int) MathF.Floor(d.Y);
        if (x < 0 || y < 0 || x >= BioMonitorMaps.DollW || y >= BioMonitorMaps.DollH)
            return null;
        var ch = BioMonitorMaps.DollRows[y][x];
        return ch == '.' ? null : PartOfLetter(ch);
    }

    /// <summary>A stable spot on the part for one embedded item (its id picks the pixel).</summary>
    private Vector2 SpotOn(TargetBodyPart part, int seed)
    {
        var pixels = _pixels[part];
        if (pixels.Count == 0)
            return BioMonitorMaps.DollCentre[KeyOf(part)];
        var r = new System.Random(seed * 7919 + 17);
        return pixels[r.Next(pixels.Count)];
    }

    #endregion

    #region Drawing

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (_state == null)
            return;
        if (_dirty || _dollTex == null)
            RebuildTextures();

        var font = BioMonitorColors.Font;

        // Screen background: panel glow in the middle, faint grid, scan lines.
        handle.DrawRect(Px(new UIBox2(0, 0, W, StageH)), Bg);
        handle.DrawRect(Px(new UIBox2(180, 0, 680, StageH)), PanelC.WithAlpha(0.6f));
        var grid = BioMonitorColors.Text.WithAlpha(0.08f);
        for (var gx = 0f; gx < W; gx += 40)
            handle.DrawLine(Px(new Vector2(gx, 0)), Px(new Vector2(gx, StageH)), grid);
        for (var gy = 0f; gy < StageH; gy += 40)
            handle.DrawLine(Px(new Vector2(0, gy)), Px(new Vector2(W, gy)), grid);

        // Body or organ scan.
        if (!OrgansOn)
        {
            handle.DrawTextureRect(_dollTex!, Px(UIBox2.FromDimensions(new Vector2(DollX, DollY),
                new Vector2(BioMonitorMaps.DollW, BioMonitorMaps.DollH) * Scale)));
            DrawLines(handle);
            DrawMoodles(handle);
        }
        else
        {
            DrawOrganView(handle, font);
            DrawLines(handle);
        }

        // Moving scan line.
        var t = (float) (DateTime.UtcNow.TimeOfDay.TotalSeconds % 4.0) / 4f;
        var sy = 30f + t * 340f;
        handle.DrawRect(Px(new UIBox2(230, sy, 630, sy + 2)), Glow.WithAlpha(0.35f));

        foreach (var part in PartOrder)
            DrawCard(handle, font, part);

        // VIEW ORGANS button.
        var hoverBtn = MouseStage is { } ms && OrganButton.Contains(ms);
        handle.DrawRect(Px(OrganButton), hoverBtn ? Sel : Bg);
        handle.DrawRect(Px(OrganButton), Sel, false);
        var label = Loc.GetString(OrgansOn ? "bio-monitor-back-to-body" : "bio-monitor-view-organs");
        var lw = handle.GetDimensions(font, label, Ui).X;
        handle.DrawString(font, Px(new Vector2(OrganButton.Center.X, OrganButton.Top + 2)) - new Vector2(lw / 2f, 0), label,
            Ui, hoverBtn ? Bg : Sel);

        if (ShowTray)
            DrawTray(handle, font);

        // Item being dragged follows the mouse.
        if (_dragging is { } drag && _dragMoved && _mouse is { } mouse)
        {
            var item = _state.Carried.FirstOrDefault(i => i.Item == drag);
            if (item != null && ItemIcon(item) is { } tex)
                handle.DrawTextureRect(tex, UIBox2.FromDimensions(mouse - new Vector2(16, 16) * Ui, new Vector2(32, 32) * Ui));
            if (MouseStage is { } st && PartAt(st) is { } over)
            {
                var name = Loc.GetString($"body-part-name-{over.ToString().ToLowerInvariant()}");
                handle.DrawString(font, mouse + new Vector2(18, 10) * Ui, name, Ui, Sel);
            }
        }
    }

    private void DrawLines(DrawingHandleScreen handle)
    {
        foreach (var part in PartOrder)
        {
            var on = part == Selected;
            var box = CardBox(part);
            var left = Array.IndexOf(LeftCards, part) >= 0;
            var sx = left ? box.Right : box.Left;
            var sy = box.Top + 16;
            var mx = left ? sx + 14 : sx - 14;
            Vector2 target;
            if (OrgansOn)
            {
                var c = BioMonitorMaps.DollCentre[KeyOf(part)];
                // Same part in the organ scan's body outline: scale the doll centre into it.
                target = OrganOrigin + new Vector2((c.X - BioMonitorMaps.DollW / 2f) * 0.53f + BioMonitorMaps.OrganW / 2f, c.Y * 1.2f) * OrganScale;
            }
            else
                target = DollToStage(BioMonitorMaps.DollCentre[KeyOf(part)]);
            var color = on ? Sel : BioMonitorColors.Border.WithAlpha(0.6f);
            handle.DrawLine(Px(new Vector2(sx, sy)), Px(new Vector2(mx, sy)), color);
            handle.DrawLine(Px(new Vector2(mx, sy)), Px(target), color);
            if (on)
            {
                handle.DrawLine(Px(new Vector2(sx, sy + 1)), Px(new Vector2(mx, sy + 1)), color);
                handle.DrawLine(Px(new Vector2(mx, sy + 1)), Px(target + new Vector2(0, 1)), color);
            }
        }
    }

    private void DrawMoodle(DrawingHandleScreen handle, Vector2 dollPos, Texture? icon, Color ring, bool pulse = false)
    {
        var p = Px(DollToStage(dollPos));
        var r = 11f * Ui;
        if (pulse)
        {
            var a = 0.5f + 0.5f * MathF.Sin((float) DateTime.UtcNow.TimeOfDay.TotalSeconds * 5f);
            handle.DrawCircle(p, r + 5f * Ui * a, Crit.WithAlpha(0.35f * a));
        }
        handle.DrawCircle(p, r, Color.FromHex("#140e0a").WithAlpha(0.93f));
        handle.DrawCircle(p, r, ring, false);
        handle.DrawCircle(p, r - 1, ring, false);
        if (icon != null)
        {
            var s = 15f * Ui;
            var size = icon.Size;
            var k = s / MathF.Max(size.X, size.Y);
            handle.DrawTextureRect(icon, UIBox2.FromDimensions(p - new Vector2(size.X, size.Y) * k / 2f, new Vector2(size.X, size.Y) * k));
        }
    }

    private void DrawMoodles(DrawingHandleScreen handle)
    {
        _embedDots.Clear();
        var bleeding = _state!.BleedRate > 0f;
        if (bleeding)
            DrawMoodle(handle, BioMonitorMaps.DollCentre["torso"] + new Vector2(6, -6), BleedIcon, Crit, true);

        foreach (var (part, state) in _parts)
        {
            if (state.Missing)
                continue;
            var centre = BioMonitorMaps.DollCentre[KeyOf(part)];
            if (state.Fracture)
                DrawMoodle(handle, centre + new Vector2(0, 8), SplintIcon, state.Splinted ? Hurt : Crit);
            foreach (var e in state.Embedded)
            {
                var spot = SpotOn(part, e.Item.Id);
                var icon = e.Prototype != null && e.Prototype.Contains("Shrapnel", StringComparison.OrdinalIgnoreCase) ? ShrapnelIcon : BulletIcon;
                var pending = IsPending?.Invoke(e.Item) == true;
                DrawMoodle(handle, spot, icon, pending ? BioMonitorColors.Dim : e.Deep ? Crit : Hurt);
                _embedDots.Add((DollToStage(spot), e));
            }
        }

        if (_state.Packed)
            DrawMoodle(handle, BioMonitorMaps.DollCentre["torso"] + new Vector2(-8, 4), GauzeIcon, Hurt);
    }

    private void DrawOrganView(DrawingHandleScreen handle, Font font)
    {
        handle.DrawRect(Px(new UIBox2(212, 0, 648, StageH)), PanelC);
        handle.DrawLine(Px(new Vector2(212, 0)), Px(new Vector2(212, StageH)), BioMonitorColors.Border);
        handle.DrawLine(Px(new Vector2(648, 0)), Px(new Vector2(648, StageH)), BioMonitorColors.Border);
        var origin = OrganOrigin;
        handle.DrawTextureRect(_organTex!, Px(UIBox2.FromDimensions(origin,
            new Vector2(BioMonitorMaps.OrganW, BioMonitorMaps.OrganH) * OrganScale)));
        handle.DrawString(font, Px(new Vector2(222, 6)), Loc.GetString("bio-monitor-organ-scan"), Ui * 0.85f, BioMonitorColors.Dim);

        // Internal bleeding pools, on the left lung like the mock-up.
        if (_state!.InternalBleeding && BioMonitorMaps.OrganCentre.TryGetValue("lung_l", out var lung))
        {
            var a = 0.6f + 0.4f * MathF.Sin((float) DateTime.UtcNow.TimeOfDay.TotalSeconds * 4.5f);
            var p = Px(origin + (lung + new Vector2(1, 8)) * OrganScale);
            handle.DrawCircle(p, 15f * Ui * (0.8f + 0.2f * a), Crit.WithAlpha(0.45f * a));
            handle.DrawCircle(p, 6f * Ui, Color.FromHex("#ff3b30").WithAlpha(0.9f));
        }

        var organs = _state.Organs.ToDictionary(o => o.Key);
        foreach (var key in OrganLabelOrder)
        {
            var piece = OrganLabelAt.GetValueOrDefault(key) ?? BioMonitorMaps.OrganOf.First(kv => kv.Value == key).Key;
            if (!BioMonitorMaps.OrganCentre.TryGetValue(piece, out var c))
                continue;
            organs.TryGetValue(key, out var os);
            var right = OrganLabelRight[key];
            var at = origin + c * OrganScale;
            var lx = right ? origin.X + BioMonitorMaps.OrganW * OrganScale + 14 : origin.X - 14;
            var ly = at.Y + OrganLabelDy.GetValueOrDefault(key);
            var bend = right ? lx - 22 : lx + 22;
            handle.DrawLine(Px(at), Px(new Vector2(bend, ly)), BioMonitorColors.Dim);
            handle.DrawLine(Px(new Vector2(bend, ly)), Px(new Vector2(lx, ly)), BioMonitorColors.Dim);
            handle.DrawCircle(Px(at), 2f * Ui, BioMonitorColors.Bright);

            var name = Loc.GetString($"bio-monitor-organ-{key}");
            string text;
            Color color;
            if (os == null)
            {
                text = name;
                color = BioMonitorColors.Text;
            }
            else if (os.Missing)
            {
                text = $"{name} {Loc.GetString("bio-monitor-organ-removed")}";
                color = BioMonitorColors.Dim;
            }
            else if (os.Cyber)
            {
                text = $"{Loc.GetString("bio-monitor-organ-cyber")} {name} {os.Health:0}%";
                color = Color.FromHex("#7FD3F0");
            }
            else
            {
                text = $"{name} {os.Health:0}%";
                color = TextFor(os.Health);
            }
            var w = handle.GetDimensions(font, text, Ui * 0.85f).X;
            var pos = Px(new Vector2(lx, ly - 8));
            if (!right)
                pos.X -= w;
            handle.DrawString(font, pos, text, Ui * 0.85f, color);
        }
    }

    private void DrawCard(DrawingHandleScreen handle, Font font, TargetBodyPart part)
    {
        var box = CardBox(part);
        _parts.TryGetValue(part, out var ps);
        var missing = ps == null || ps.Missing;
        var hp = missing ? 0f : ps!.Health;
        var on = part == Selected;
        var hover = MouseStage is { } m && box.Contains(m);

        handle.DrawRect(Px(box), Bg.WithAlpha(0.88f));
        if (on || hover)
        {
            handle.DrawRect(Px(new UIBox2(box.Left - 2, box.Top - 2, box.Right + 2, box.Bottom + 2)), Glow.WithAlpha(0.18f), false);
            handle.DrawRect(Px(box), Sel, false);
        }
        else
            handle.DrawRect(Px(box), BioMonitorColors.Border, false);

        var name = Loc.GetString($"body-part-name-{part.ToString().ToLowerInvariant()}");
        handle.DrawString(font, Px(new Vector2(box.Left + 7, box.Top + 4)), name, Ui, BioMonitorColors.Bright);
        var pct = missing ? Loc.GetString("bio-monitor-limb-missing") : $"{hp:0}%";
        var pw = handle.GetDimensions(font, pct, Ui).X;
        handle.DrawString(font, Px(new Vector2(box.Right - 7, box.Top + 4)) - new Vector2(pw, 0), pct, Ui,
            missing ? BioMonitorColors.Danger : TextFor(hp));

        var bar = new UIBox2(box.Left + 7, box.Top + 26, box.Right - 7, box.Top + 32);
        handle.DrawRect(Px(bar), BioMonitorColors.Border, false);
        if (!missing)
            handle.DrawRect(Px(new UIBox2(bar.Left + 1, bar.Top + 1, bar.Left + 1 + (bar.Width - 2) * hp / 100f, bar.Bottom - 1)), Sev(hp));

        // Tags, wrapped.
        var x = box.Left + 7;
        var y = box.Top + 37;
        foreach (var (text, kind) in Tags(part, ps))
        {
            var scale = Ui * 0.62f;
            var tw = handle.GetDimensions(font, text, scale).X / Ui + 8;
            if (x + tw > box.Right - 6)
            {
                x = box.Left + 7;
                y += 14;
            }
            if (y > box.Bottom - 12)
                break;
            var color = kind switch { 'd' => BioMonitorColors.Danger, 'w' => BioMonitorColors.Warn, _ => BioMonitorColors.Dim };
            var tag = new UIBox2(x, y, x + tw, y + 12);
            handle.DrawRect(Px(tag), kind == 'n' ? BioMonitorColors.Border : color, false);
            handle.DrawString(font, Px(new Vector2(x + 4, y)), text, scale, color);
            x += tw + 3;
        }
    }

    private List<(string, char)> Tags(TargetBodyPart part, BioMonitorPartState? ps)
    {
        var tags = new List<(string, char)>();
        if (ps == null || ps.Missing)
        {
            tags.Add((Loc.GetString("bio-monitor-tag-missing"), 'd'));
            return tags;
        }

        if (part == TargetBodyPart.Torso && _state != null)
        {
            if (_state.InternalBleeding)
                tags.Add((Loc.GetString("bio-monitor-tag-internal"), 'd'));
            if (_state.BleedRate > 0f)
                tags.Add((Loc.GetString("bio-monitor-tag-bleeding"), 'd'));
            if (_state.Packed)
                tags.Add((Loc.GetString("bio-monitor-tag-packed"), 'w'));
        }

        if (ps.Fracture)
        {
            tags.Add((Loc.GetString("bio-monitor-tag-fracture"), 'd'));
            if (ps.Splinted)
                tags.Add((Loc.GetString("bio-monitor-tag-splinted"), 'n'));
        }

        if (ps.Infection > 0f)
            tags.Add((Loc.GetString("bio-monitor-tag-infected", ("percent", $"{ps.Infection:0}")), ps.Infection >= 50f ? 'd' : 'w'));

        if (ps.Embedded.Count > 0)
            tags.Add((Loc.GetString("bio-monitor-tag-embedded", ("count", ps.Embedded.Count)), 'w'));

        if (_state != null && part is TargetBodyPart.Head or TargetBodyPart.Torso)
        {
            foreach (var o in _state.Organs)
            {
                var onHead = o.Key is "brain" or "eyes";
                if (onHead != (part == TargetBodyPart.Head) || o.Key == "appendix") // nobody misses it
                    continue;
                var name = Loc.GetString($"bio-monitor-organ-{o.Key}").ToUpperInvariant();
                if (o.Missing)
                    tags.Add(($"{name} {Loc.GetString("bio-monitor-tag-gone")}", 'd'));
                else if (o.Health < 100f)
                    tags.Add(($"{name} {o.Health:0}%", o.Health >= 35f ? 'w' : 'd'));
            }
        }

        if (tags.Count == 0)
            tags.Add((Loc.GetString("bio-monitor-tag-none"), 'n'));
        return tags;
    }

    private static Texture? ItemIcon(BioMonitorCarriedItem item) => PrototypeIcon(item.Prototype);

    public static Texture? PrototypeIcon(string? prototype)
    {
        if (prototype == null)
            return null;
        var key = "proto:" + prototype;
        if (Icons.TryGetValue(key, out var tex))
            return tex;
        try
        {
            var protos = IoCManager.Resolve<IPrototypeManager>();
            var sprites = IoCManager.Resolve<IEntitySystemManager>().GetEntitySystem<SpriteSystem>();
            tex = protos.TryIndex<EntityPrototype>(prototype, out var proto) ? sprites.GetPrototypeIcon(proto).Default : null;
        }
        catch
        {
            tex = null;
        }

        Icons[key] = tex;
        return tex;
    }

    private void DrawTray(DrawingHandleScreen handle, Font font)
    {
        _trayBoxes.Clear();
        var tray = new UIBox2(0, StageH, W, StageH + TrayH);
        handle.DrawRect(Px(tray), Mix(BioMonitorColors.Header, Bg, 0.7f));
        handle.DrawLine(Px(new Vector2(0, StageH)), Px(new Vector2(W, StageH)), BioMonitorColors.Border);
        handle.DrawString(font, Px(new Vector2(12, StageH + 22)), Loc.GetString("bio-monitor-tray-label"), Ui * 0.7f, BioMonitorColors.Dim);

        var x = 110f;
        foreach (var item in _state!.Carried)
        {
            var box = UIBox2.FromDimensions(new Vector2(x, StageH + 7), new Vector2(46, 46));
            _trayBoxes.Add((box, item));
            var picked = _picked == item.Item || _dragging == item.Item;
            handle.DrawRect(Px(box), Color.Black.WithAlpha(0.4f));
            handle.DrawRect(Px(box), picked || item.InHand ? Sel : BioMonitorColors.Border, false);
            if (ItemIcon(item) is { } tex)
                handle.DrawTextureRect(tex, Px(UIBox2.FromDimensions(new Vector2(x + 9, StageH + 9), new Vector2(28, 28))));
            var label = item.Name.Length > 10 ? item.Name[..9] + "." : item.Name;
            var lw = handle.GetDimensions(font, label, Ui * 0.62f).X;
            handle.DrawString(font, Px(new Vector2(x + 23, StageH + 39)) - new Vector2(lw / 2f, 0), label, Ui * 0.62f, BioMonitorColors.Dim);
            if (item.Count > 1)
                handle.DrawString(font, Px(new Vector2(x + 3, StageH + 8)), $"x{item.Count}", Ui * 0.62f, BioMonitorColors.Bright);
            x += 52;
            if (x > W - 220)
                break;
        }

        var hint = _state.Carried.Count == 0
            ? Loc.GetString("bio-monitor-tray-empty")
            : _picked != null ? Loc.GetString("bio-monitor-tray-picked") : Loc.GetString("bio-monitor-tray-hint");
        var hw = handle.GetDimensions(font, hint, Ui * 0.8f).X;
        handle.DrawString(font, Px(new Vector2(W - 12, StageH + 20)) - new Vector2(hw, 0), hint, Ui * 0.8f, BioMonitorColors.Bright);
    }

    #endregion

    #region Mouse

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        base.FrameUpdate(args);
        // The scan line and bleeding pulse animate.
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        _mouse = args.RelativePixelPosition;
        if (_dragging != null && Vector2.Distance(_dragStart, args.RelativePixelPosition) > 6f)
            _dragMoved = true;
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _mouse = null;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || _state == null)
            return;

        _mouse = args.RelativePixelPosition;
        var at = args.RelativePixelPosition / Ui;
        args.Handle();

        // Tray item: start a drag (or pick it up for click-then-click).
        foreach (var (box, item) in _trayBoxes)
        {
            if (!box.Contains(at))
                continue;
            _dragging = item.Item;
            _dragStart = args.RelativePixelPosition;
            _dragMoved = false;
            return;
        }

        if (OrganButton.Contains(at))
        {
            OrgansOn = !OrgansOn;
            if (OrgansOn && Selected is not (TargetBodyPart.Head or TargetBodyPart.Torso))
                Select(TargetBodyPart.Torso);
            _dirty = true;
            return;
        }

        // Embedded-object icon: pull it out.
        if (!OrgansOn)
        {
            foreach (var (pos, item) in _embedDots)
            {
                if (Vector2.Distance(pos, at) > 12f)
                    continue;
                OnEmbedClicked?.Invoke(item);
                return;
            }
        }

        if (PartAt(at) is { } part)
        {
            if (_picked is { } picked)
            {
                _picked = null;
                OnItemDropped?.Invoke(part, picked);
            }
            // Already holding the bandage / splint / gauze / hemostat in your hand: clicking the wound on the body
            // uses it straight away. Clicking a card only picks the part.
            else if (ShowTray && !OnCard(at) && _state.Carried.FirstOrDefault(i => i.InHand) is { } held)
            {
                Select(part);
                OnItemDropped?.Invoke(part, held.Item);
                return;
            }
            Select(part);
        }
        else
            _picked = null;
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick || _dragging is not { } item)
            return;

        _dragging = null;
        var at = args.RelativePixelPosition / Ui;
        if (!_dragMoved)
        {
            // A click on a tray item: pick it, then click a part.
            _picked = _picked == item ? null : item;
            return;
        }

        if (PartAt(at) is { } part)
        {
            Select(part);
            OnItemDropped?.Invoke(part, item);
        }
    }

    #endregion
}
