// #Reclamation Project - the medical minigames added 2026-12-28: bandage the chest/head, splint, tourniquet, drip bag,
// Stimpak (press and hold), syringe (plunger), burn cream, stitches, cleaning a wound, organ surgery.
// Ported from the approved mock-up (cyber-sprites/augment-ui/medical-full.html): same scenes, coordinates and rules.
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed partial class SelfTreatGame
{
    private static Scene? MakeScene(SelfTreatGame game, SelfTreatStartMessage msg) => msg.Kind switch
    {
        SelfTreatKind.BodyWrap => new BodyWrapScene(game, (TargetBodyPart) msg.Part == TargetBodyPart.Head),
        SelfTreatKind.Splint => new SplintScene(game),
        SelfTreatKind.Tourniquet => new TourniquetScene(game),
        SelfTreatKind.Drip => new DripScene(game, msg.Look == "radaway"),
        SelfTreatKind.AutoInject => new AutoInjectScene(game, msg),
        SelfTreatKind.Syringe => new SyringeScene(game, msg),
        SelfTreatKind.Burn => new BurnScene(game),
        SelfTreatKind.Stitch => new StitchScene(game),
        SelfTreatKind.Clean => new CleanScene(game),
        SelfTreatKind.Surgery => new SurgeryScene(game, msg),
        SelfTreatKind.CutOff or SelfTreatKind.PutOn => new LimbScene(game, msg),
        SelfTreatKind.TakeOut or SelfTreatKind.PutIn => new OrganScene(game, msg),
        _ => null,
    };

    /// <summary>One minigame: what the mouse does, what happens over time, and the picture.</summary>
    private abstract class Scene
    {
        protected static readonly Color Good = Color.FromHex("#1d7a2a"), Bad = Color.FromHex("#b3201c"),
            Lime = Color.FromHex("#C0DD97"), Red = Color.FromHex("#dd3333"), Green = Color.FromHex("#44cc44"),
            Shade = Color.Black.WithAlpha(0.5f);

        protected readonly SelfTreatGame G;
        protected readonly PixelCanvas C;
        protected bool Easy => G._easy;
        protected int Need => G._need;

        /// <summary>Mouse. -99 until it first moves over the scene.</summary>
        protected float Mx = -99f, My = -99f;
        protected bool Held;
        /// <summary>Mouse speed over the last fifth of a second, scene units per second.</summary>
        protected float Speed;
        protected bool Over;

        private readonly List<(double T, float D)> _hist = new();
        private double _sayAt = -99, _ouchAt = -99;
        private string _say = string.Empty, _overText = string.Empty;
        private bool _sayGood;

        protected Scene(SelfTreatGame game)
        {
            G = game;
            C = game._cv;
        }

        protected virtual void OnDown(float x, float y) { }
        protected virtual void OnMove(float x, float y, float dx, float dy) { }
        protected virtual void OnUp(float x, float y) { }
        protected virtual void OnStep(float dt, float el) { }
        protected abstract void OnDraw(float el);
        public abstract string FirstStatus { get; }

        public void Down(Vector2 at)
        {
            if (Over)
                return;
            (Mx, My) = (at.X, at.Y);
            Held = true;
            _hist.Clear();
            Speed = 0f;
            OnDown(Mx, My);
        }

        public void Move(Vector2 at)
        {
            if (Over)
                return;
            var dx = at.X - Mx;
            var dy = at.Y - My;
            (Mx, My) = (at.X, at.Y);
            if (!Held)
                return;
            var now = G.Now;
            _hist.Add((now, MathF.Sqrt(dx * dx + dy * dy)));
            _hist.RemoveAll(h => now - h.T >= 0.2);
            Speed = _hist.Sum(h => h.D) / MathF.Max(0.08f, (float) (now - _hist[0].T) + 0.016f);
            OnMove(Mx, My, dx, dy);
        }

        public void Up()
        {
            if (!Held)
                return;
            Held = false;
            if (!Over)
                OnUp(Mx, My);
        }

        public void Step(float dt)
        {
            if (_hist.Count == 0 || G.Now - _hist[^1].T > 0.12)
                Speed *= 0.8f;
            if (!Over)
                OnStep(dt, (float) (G.Now - G._t0));
        }

        public void Draw(float el) => OnDraw(el);

        #region Helpers

        protected static string L(string key, params (string, object)[] args) => Loc.GetString($"self-treat-scene-{key}", args);

        protected void Say(string key, bool good, params (string, object)[] args)
        {
            _say = L(key, args);
            _sayAt = G.Now;
            _sayGood = good;
        }

        protected void Status(string key, params (string, object)[] args) => G.Status?.Invoke(L(key, args));

        /// <summary>A mess-up: message, red flash, and the server makes it hurt.</summary>
        protected void Ouch(string key)
        {
            if (G.Now - _ouchAt < 0.45)
                return;
            _ouchAt = G.Now;
            Say(key, false);
            G._miss++;
            G.Mistake?.Invoke();
        }

        protected bool OuchedWithin(double seconds) => G.Now - _ouchAt < seconds;

        protected void Win(string key)
        {
            if (Over)
                return;
            Over = true;
            Held = false;
            _overText = L(key);
            G.Finish(0.8);
        }

        /// <summary>The line of text at the top (or bottom), and the red flash after a mess-up.</summary>
        protected void Message(string hintKey, bool skin = false, float y = 0f)
        {
            var saying = _say != string.Empty && G.Now - _sayAt < 1.1;
            var text = Over ? _overText : saying ? _say : L(hintKey);
            var color = Over || saying && _sayGood ? skin ? Good : Color.FromHex("#7fe08a")
                : saying ? skin ? Bad : Color.FromHex("#ff7a70")
                : skin ? Ink : Lime;
            G.Text(text, 202f, y > 0f ? y : skin ? 18f : 16f, 13f, color, true);
            if (G.Now - _ouchAt < 0.35)
                C.Rect(0f, 0f, SW, SH, new Color(220 / 255f, 30 / 255f, 30 / 255f, 0.25f));
        }

        protected static float Snap(float v) => MathF.Round(v / PXF) * PXF;
        protected static float Dist(float ax, float ay, float bx, float by) => Vector2.Distance(new Vector2(ax, ay), new Vector2(bx, by));
        protected static bool In(float x, float y, float cx, float cy, float rx, float ry) =>
            (x - cx) * (x - cx) / (rx * rx) + (y - cy) * (y - cy) / (ry * ry) < 1f;

        protected void SkinBack()
        {
            C.RoundRect(2f, 4f, 400f, 168f, 16f, Skin[0]);
            C.Rect(2f, 154f, 400f, 18f, Skin[1]);
        }

        protected void Dash(float x0, float y0, float x1, float y1, Color c)
        {
            var a = new Vector2(x0, y0);
            var dir = Vector2.Normalize(new Vector2(x1, y1) - a);
            C.Alpha = 0.65f;
            C.Line(x0, y0, x1, y1, 3f, c, (x, y) => Mod(Vector2.Dot(new Vector2(x, y) - a, dir), 12f) < 6f);
            C.Alpha = 1f;
        }

        protected void Ring(float x, float y, float r, Color c) =>
            C.Fill(x - r - 3f, y - r - 3f, x + r + 3f, y + r + 3f,
                (px, py) => MathF.Abs(Dist(px, py, x, y) - r) <= 1.6f && Mod((MathF.Atan2(py - y, px - x) + MathF.PI) * r, 11f) < 6f, c);

        protected void Bar(float x, float y, float w, float v, bool danger, string? label = null)
        {
            C.Rect(x, y, w, 8f, Shade);
            C.Rect(x, y, w * Math.Clamp(v, 0f, 1f), 8f, danger ? Red : Green);
            if (label != null)
                G.Text(L(label), x, y - 3f, 10f, Ink);
        }

        protected void Path(IReadOnlyList<Vector2> pts, float lw, Color c)
        {
            for (var i = 1; i < pts.Count; i++)
                C.Line(pts[i - 1].X, pts[i - 1].Y, pts[i].X, pts[i].Y, lw, c);
        }

        /// <summary>A rectangle turned around a point.</summary>
        protected void Turned(float cx, float cy, float angle, float x, float y, float w, float h, Color c) =>
            C.Poly(new[] { (x, y), (x + w, y), (x + w, y + h), (x, y + h) }.Select(p => new Vector2(cx, cy) + Rot(p.Item1, p.Item2, angle)).ToList(), c);

        protected void Picture(string name, float x, float y, float zoom = 1f)
        {
            var s = PixelSprite.Get(name);
            C.Sprite(s, Snap(x - s.W * PXF * zoom / 2f), Snap(y - s.H * PXF * zoom / 2f), PXF * zoom);
        }

        /// <summary>Where the working tip is in each tool's picture (sprite pixels). Flip = upside down, so it comes in from above.</summary>
        private static readonly Dictionary<string, (float X, float Y, bool Flip)> Tips = new()
        {
            ["scalpel"] = (19.5f, 18f, false), ["hemostat"] = (2.3f, 1f, true), ["retractor"] = (2f, 4f, true),
            ["cautery"] = (0.7f, 1f, true), ["suture"] = (0.5f, 11.5f, false), ["ointment"] = (1.5f, 1.5f, true),
            ["antiseptic"] = (6f, 0.5f, true), ["saw"] = (0f, 11.3f, false),
        };

        /// <summary>Draws a tool so its tip is exactly at (x, y).</summary>
        protected void Tool(string name, float x, float y, float zoom = 1f, bool mirror = false)
        {
            var s = PixelSprite.Get(name);
            var (tx, ty, flip) = Tips[name];
            var k = PXF * zoom;
            C.Sprite(s, Snap(x - (mirror ? s.W - tx : tx) * k), Snap(y - (flip ? s.H - ty : ty) * k), k, mirror, flip);
        }

        /// <summary>A clamp sitting on a vessel.</summary>
        protected void Clamped(Vector2 at)
        {
            C.Rect(at.X - 9f, at.Y - 4f, 18f, 8f, Color.FromHex("#c3ccd2"));
            C.Rect(at.X - 3f, at.Y - 6f, 6f, 12f, Color.FromHex("#4d555b"));
        }

        /// <summary>A spurting vessel: blood, and a green bar while the clamp is held on it.</summary>
        protected void Bleeder(Vector2 at, float t, float el, float height)
        {
            if (t >= 1f)
            {
                Clamped(at);
                return;
            }

            for (var i = 0; i < 3; i++)
            {
                var k = Mod(el * 2f + i * 0.33f, 1f);
                C.Rect(at.X - 3f + MathF.Sin(i * 4f) * k * 14f, at.Y - k * height, 6f, 6f, Color.FromHex("#d3231c"));
            }

            C.Rect(at.X - 6f, at.Y - 6f, 12f, 12f, Color.FromHex("#ff5a4a"));
            if (t > 0f)
                C.Rect(at.X - 12f, at.Y + 10f, 24f * t, 5f, Green);
        }

        protected void Smoke(float x, float y, float el)
        {
            for (var i = 0; i < 3; i++)
            {
                var k = Mod(el * 1.5f + i * 0.3f, 1f);
                C.Rect(x + 2f + i * 5f, y - k * 26f, 6f, 6f, new Color(0.82f, 0.82f, 0.82f, 1f - k));
            }
        }

        /// <summary>Mouse position, or a resting place before the mouse has been over the picture.</summary>
        protected Vector2 HandAt(float restX, float restY) => Mx > 0f ? new Vector2(Mx, My) : new Vector2(restX, restY);

        #endregion
    }

    #region Bandage the chest or head: pad on the wound, then ACROSS the front and round the back

    private sealed class BodyWrapScene : Scene
    {
        private sealed record Shape(float S, float R0, float Oy, float Y0, float St, int H, float Wx, float Wy, float L, float R, Vector2 Pad);

        private static readonly Shape Chest = new(5.4f, 19f, 20f, 110f, 17f, 21, 202f, 126f, 134f, 270f, new Vector2(46f, 140f));
        private static readonly Shape HeadShape = new(6f, 0f, 22f, 60f, 15f, 19, 222f, 76f, 142f, 262f, new Vector2(60f, 92f));

        private const int PW = 135, PH = 59;
        private readonly bool _head;
        private readonly Shape _b;
        private readonly Color?[] _art = new Color?[PW * PH];
        private readonly (float From, float To)[] _edge = new (float, float)[PH];

        private int _phase, _hits, _loose;
        private float _roll;
        private float? _grab;
        private bool _carry, _isLoose;
        private double _fast;
        private readonly float _limit;

        public BodyWrapScene(SelfTreatGame game, bool head) : base(game)
        {
            _head = head;
            _b = head ? HeadShape : Chest;
            _roll = _b.L - 18f;
            _limit = Easy ? 2000f : 1400f;
            BuildBody();
        }

        public override string FirstStatus => L("status-pad");

        /// <summary>The body, blown up from the bio-monitor's own pixel doll. No face.</summary>
        private void BuildBody()
        {
            static bool Filled(int x, int y)
            {
                if (y < 0 || y >= 70)
                    return false;
                var row = BioMonitorMaps.DollRows[y];
                int a = -1, z = -1;
                for (var i = 0; i < BioMonitorMaps.DollW; i++)
                {
                    var use = y < 20 ? row[i] == 'a' : y < 33 ? row[i] is 'b' or 'c' or 'g' : row[i] == 'b';
                    if (!use)
                        continue;
                    if (a < 0)
                        a = i;
                    z = i;
                }

                if (y is >= 18 and < 23)
                {
                    a = a < 0 ? 57 : Math.Min(a, 57);
                    z = Math.Max(z, 68);
                }

                return a >= 0 && x >= a && x <= z;
            }

            var solid = new bool[PW * PH];
            for (var y = 0; y < PH; y++)
            for (var x = 0; x < PW; x++)
            {
                var u = 62.5f + (x * 3f + 1.5f - 202f) / _b.S;
                var v = _b.R0 - 0.5f + (y * 3f + 1.5f - _b.Oy) / _b.S;
                var ix = (int) MathF.Floor(u);
                var iy = (int) MathF.Floor(v);
                var fx = u - ix;
                var fy = v - iy;
                float At(int ax, int ay) => Filled(ax, ay) ? 1f : 0f;
                solid[y * PW + x] = (At(ix, iy) * (1f - fx) + At(ix + 1, iy) * fx) * (1f - fy)
                    + (At(ix, iy + 1) * (1f - fx) + At(ix + 1, iy + 1) * fx) * fy >= 0.5f;
            }

            bool Is(int x, int y) => x < 0 || x >= PW || y >= PH || y >= 0 && solid[y * PW + x];

            for (var y = 0; y < PH; y++)
            {
                int a = PW, z = 0;
                for (var x = 0; x < PW; x++)
                {
                    if (!solid[y * PW + x])
                        continue;
                    a = Math.Min(a, x);
                    z = Math.Max(z, x);
                    var edge = !Is(x - 1, y) || !Is(x + 1, y) || !Is(x, y - 1) || !Is(x, y + 1);
                    var dark = !Is(x + 3, y) || !Is(x, y + 3);
                    var lite = !Is(x - 2, y) || !Is(x, y - 2);
                    _art[y * PW + x] = edge ? Color.FromHex("#5b3a2a") : dark ? Skin[2] : lite ? Color.FromHex("#fbdcc0")
                        : x > PW / 2f + (_head ? 8 : 12) && !Is(x + 7, y) ? Skin[1] : Skin[0];
                }

                _edge[y] = (a * 3f, z * 3f + 3f);
            }

            if (_head)
            {
                // Shadow under the chin.
                for (var x = 58; x < 77; x++)
                    if (solid[47 * PW + x])
                        _art[(47 + (x is < 61 or > 73 ? 0 : 1)) * PW + x] = Skin[2];
            }
            else
            {
                // Soft chest line.
                foreach (var c in new[] { 57, 78 })
                    for (var k = -7; k <= 7; k++)
                        _art[(30 - (int) MathF.Round(k * k / 22f)) * PW + c + k] = Skin[1];
            }
        }

        protected override void OnDown(float x, float y)
        {
            _grab = null;
            if (_phase == 0)
                _carry = Dist(x, y, _b.Pad.X, _b.Pad.Y) < 34f;
            else
                _grab = _roll - x;
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (_phase == 0 || _grab is not { } grab)
                return;
            _roll = Math.Clamp(x + grab, 20f, 384f);
            if (_phase == 1)
            {
                if (_roll > _b.L)
                {
                    if (Speed > _limit)
                    {
                        if (_fast <= 0)
                            _fast = G.Now;
                        if (G.Now - _fast > 0.09 && !_isLoose)
                        {
                            _isLoose = true;
                            Say("body-too-fast", false);
                        }
                    }
                    else
                        _fast = 0;
                }

                if (_roll > _b.R + 12f)
                    _phase = 2;
                return;
            }

            if (_roll >= _b.L - 10f)
                return;
            if (_isLoose)
            {
                _loose++;
                Ouch("wrap-loose");
            }
            else
            {
                _hits++;
                Say("wrap-tight", true);
            }

            _isLoose = false;
            _fast = 0;
            _phase = 1;
            Status("status-strips", ("done", _hits), ("need", Need), ("loose", _loose));
            if (_hits >= Need)
                Win("wrap-done");
        }

        protected override void OnUp(float x, float y)
        {
            if (_phase != 0 || !_carry)
                return;
            _carry = false;
            if (Dist(x, y, _b.Wx, _b.Wy) >= 26f)
            {
                Say("body-pad-missed", false);
                return;
            }

            _phase = 1;
            Say("body-pad-on", true);
            Status("status-strips", ("done", 0), ("need", Need), ("loose", 0));
        }

        private float Bow(float x)
        {
            var t = (x - (_b.L + _b.R) / 2f) / ((_b.R - _b.L) / 2f);
            return MathF.Round(7f * (1f - t * t) / 3f) * 3f;
        }

        private void Strip(float yy, float to, float alpha)
        {
            C.Alpha = alpha;
            var mid = (_b.L + _b.R) / 2f;
            var hw = (_b.R - _b.L) / 2f;
            for (var x = MathF.Floor(_b.L / 3f) * 3f - 9f; x < to && x < 400f; x += 3f)
            {
                var o = Bow(x);
                var (from, end) = _edge[Math.Clamp((int) MathF.Floor((yy + o) / 3f), 0, PH - 1)];
                if (x < MathF.Max(from - 3f, _b.L - 9f) || x > MathF.Min(end, _b.R + 6f))
                    continue;
                var t = yy - _b.H / 2 + o;
                var side = x < from + 3f || x > end - 6f;
                C.Rect(x, t, 3f, _b.H, Color.FromHex("#9c947f"));
                C.Rect(x, t + 3f, 3f, _b.H - 6f, Color.FromHex(side ? "#c9c1ae" : x > mid + hw * 0.5f ? "#ddd6c4" : "#f2ede1"));
                if ((int) (x / 3f) % 4 == 0)
                    C.Rect(x, t + 3f, 3f, _b.H - 6f, Color.FromHex("#78705c").WithAlpha(0.28f));
                if (MathF.Abs(x - _b.Wx) < 13f && MathF.Abs(yy + o - _b.Wy) < 12f && _hits < Need - 1)
                    C.Rect(x, t + 6f, 3f, _b.H - 12f, Color.FromHex("#aa1e19").WithAlpha(0.32f));
            }

            C.Alpha = 1f;
        }

        protected override void OnDraw(float el)
        {
            var y = _b.Y0 + Math.Min(_hits, Need - 1) * _b.St;
            if (_phase == 2 && !Over)
            {
                // Round the back: the body hides it.
                C.Rect(_roll, y - 6f, MathF.Max(0f, _b.R - _roll), 14f, Color.FromHex("#a8a18f"));
                G.RollAt(_roll, y);
            }

            for (var py = 0; py < PH; py++)
            for (var px = 0; px < PW; px++)
                if (_art[py * PW + px] is { } c)
                    C.Pixel(px, py, c);

            if (_phase == 0)
            {
                G.Cut(_b.Wx, _b.Wy, 15f, 0.2f);
                G.Drip(_b.Wx - 4f, _b.Wy + 6f, el, 2);
            }
            else
            {
                C.Rect(_b.Wx - 21f, _b.Wy - 15f, 42f, 30f, Color.FromHex("#9c947f"));
                C.Rect(_b.Wx - 18f, _b.Wy - 12f, 36f, 24f, Color.FromHex("#f2eee4"));
                C.Ellipse(_b.Wx, _b.Wy, 9f, 6f, 0f, Color.FromHex("#a0140f").WithAlpha(0.7f));
            }

            for (var i = 0; i < _hits; i++)
                Strip(_b.Y0 + i * _b.St, 999f, 1f);

            if (!Over && _phase == 1)
            {
                if (_roll > _b.L)
                    Strip(y, _roll, _isLoose ? 0.55f : 1f);
                if (!Held)
                    Dash(_b.L, y, _b.R, y, Color.FromHex("#6d6656"));
                G.RollAt(_roll, y + Bow(Math.Clamp(_roll, _b.L, _b.R)));
            }
            else if (!Over && _phase == 2)
                Strip(y, 999f, _isLoose ? 0.55f : 1f);

            if (_phase == 0)
            {
                var pad = _carry ? new Vector2(Mx, My) : _b.Pad;
                if (!_carry)
                    Dash(_b.Pad.X + 26f, _b.Pad.Y, _b.Wx - 30f, _b.Wy, Lime);
                C.Rect(pad.X - 21f, pad.Y - 15f, 42f, 30f, Color.FromHex("#6d6656"));
                C.Rect(pad.X - 18f, pad.Y - 12f, 36f, 24f, Color.FromHex("#f2eee4"));
            }

            if (_phase == 1 && Held)
                Bar(8f, 164f, 90f, Speed / _limit, Speed > _limit * 0.8f);

            C.Rect(0f, 0f, SW, 21f, Color.FromHex("#0b1a06"));
            Message(_phase == 0 ? "body-pad" : _phase == 1 ? "body-across" : "body-back");
        }
    }

    #endregion

    #region Splint: two boards, then pull three straps tight

    private sealed class SplintScene : Scene
    {
        private static readonly float[] BoardY = { 56f, 128f };
        private static readonly float[] StrapX = { 104f, 202f, 300f };
        private int _boards, _straps;
        private float _pulled;
        private float? _pull;
        private bool _carry;

        public SplintScene(SelfTreatGame game) : base(game) { }
        public override string FirstStatus => L("status-boards", ("n", 0));

        protected override void OnDown(float x, float y)
        {
            if (_boards < 2)
                _carry = y > 140f || Dist(x, y, 202f, 158f) < 30f;
            else if (_straps < 3 && MathF.Abs(x - StrapX[_straps]) < 26f)
                _pull = y - _pulled;
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (_pull is not { } from)
                return;
            _pulled = Math.Clamp(y - from, 0f, 100f);
            if (_pulled < 96f)
                return;
            _straps++;
            _pulled = 0f;
            _pull = null;
            Say("splint-tight", true);
            Status("status-straps", ("n", _straps));
            if (_straps >= 3)
                Win("splint-done");
        }

        protected override void OnUp(float x, float y)
        {
            if (_carry)
            {
                _carry = false;
                if (MathF.Abs(y - BoardY[_boards]) < 20f && MathF.Abs(x - 202f) < 90f)
                {
                    _boards++;
                    Say("splint-board-on", true);
                    if (_boards < 2)
                        Status("status-boards", ("n", _boards));
                    else
                        Status("status-straps", ("n", 0));
                }
                else
                    Say("splint-board-missed", false);
            }

            if (_pull == null)
                return;
            _pull = null;
            if (_pulled > 20f)
                Say("splint-slipped", false);
            _pulled = 0f;
        }

        private void Board(float x, float y)
        {
            C.Rect(x - 131.5f, y - 10.5f, 263f, 21f, Color.FromHex("#3d2512"));
            C.Rect(x - 128.5f, y - 7.5f, 257f, 15f, Color.FromHex("#8a5a30"));
            C.Rect(x - 120f, y - 1.5f, 230f, 3f, Color.FromHex("#6d4422"));
        }

        protected override void OnDraw(float el)
        {
            G.Limb(12f, 392f, CY, HR);
            C.Ellipse(202f, CY, 34f, 16f, 0f, Color.FromHex("#78285a").WithAlpha(0.3f));
            for (var i = 0; i < _boards; i++)
                Board(202f, BoardY[i]);

            if (_boards < 2)
            {
                var y = BoardY[_boards];
                Dash(72f, y - 9f, 332f, y - 9f, Lime);
                Dash(72f, y + 9f, 332f, y + 9f, Lime);
                Dash(72f, y - 9f, 72f, y + 9f, Lime);
                Dash(332f, y - 9f, 332f, y + 9f, Lime);
                if (_carry)
                    Board(Mx, My);
                else
                    Board(202f, 160f);
            }
            else
            {
                for (var i = 0; i < 3 && i <= _straps; i++)
                {
                    var h = i < _straps ? 96f : _pulled;
                    C.Rect(StrapX[i] - 11f, 40f, 22f, 8f + h, Color.FromHex("#4a3524"));
                    C.Rect(StrapX[i] - 8f, 42f + h, 16f, 12f, Color.FromHex("#c9b27a"));
                    if (i == _straps)
                        Dash(StrapX[i] + 22f, 46f, StrapX[i] + 22f, 136f, Lime);
                }
            }

            Message(_boards >= 2 ? "splint-strap" : _boards == 0 ? "splint-board-top" : "splint-board-bottom");
        }
    }

    #endregion

    #region Tourniquet: strap into the buckle, then twist the rod

    private sealed class TourniquetScene : Scene
    {
        private int _phase;
        private float _tight, _angle, _last;
        private bool _carry, _turning;
        private const float Lo = 0.65f;
        private readonly float _hi;

        public TourniquetScene(SelfTreatGame game) : base(game) => _hi = Easy ? 1.02f : 0.92f;
        public override string FirstStatus => L("status-strap");

        protected override void OnDown(float x, float y)
        {
            if (_phase == 0)
                _carry = Dist(x, y, 90f, 150f) < 34f;
            else if (Dist(x, y, 202f, CY) < 75f)
            {
                _turning = true;
                _last = MathF.Atan2(y - CY, x - 202f);
            }
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (!_turning)
                return;
            var a = MathF.Atan2(y - CY, x - 202f);
            var d = a - _last;
            if (d > MathF.PI)
                d -= MathF.Tau;
            if (d < -MathF.PI)
                d += MathF.Tau;
            _last = a;
            _angle += d;
            _tight = Math.Clamp(_tight + d * 0.045f, 0f, 1.2f);
        }

        protected override void OnUp(float x, float y)
        {
            if (_phase == 0)
            {
                if (!_carry)
                    return;
                _carry = false;
                if (Dist(x, y, 202f, CY) < 34f)
                {
                    _phase = 1;
                    Say("tq-buckled", true);
                }
                else
                    Say("tq-missed", false);
                return;
            }

            if (!_turning)
                return;
            _turning = false;
            if (_tight >= Lo && _tight <= _hi)
                Win("tq-done");
            else if (_tight is < Lo and > 0.1f)
                Say("tq-loose", false);
        }

        protected override void OnStep(float dt, float el)
        {
            if (_phase != 1)
                return;
            if (!_turning)
                _tight = MathF.Max(0f, _tight - dt * 0.12f);
            if (_tight > _hi + 0.03f)
                Ouch("tq-too-tight");
            Status("status-tight", ("n", (int) MathF.Round(_tight * 100f)));
        }

        protected override void OnDraw(float el)
        {
            var dark = Color.FromHex("#23262a");
            G.Limb(12f, 392f, CY, HR - MathF.Round(_tight * 2f));
            G.Cut(312f, CY, 18f, -0.3f);
            if (_tight < Lo)
                G.Drip(308f, CY + 8f, el, _tight > 0.35f ? 1 : 3);

            if (_phase == 0)
            {
                var end = _carry ? new Vector2(Mx, My) : new Vector2(90f, 150f);
                C.Rect(186f, 60f, 32f, 64f, dark);
                var from = new Vector2(192f, 124f);
                var mid = new Vector2(140f, 165f);
                var pts = new List<Vector2> { from };
                pts.AddRange(PixelCanvas.Bezier(from, from + (mid - from) * (2f / 3f), end + (mid - end) * (2f / 3f), end));
                Path(pts, 15f, dark);
                C.Rect(end.X - 9f, end.Y - 9f, 18f, 18f, Color.FromHex("#cc3333"));
                Ring(202f, CY, 18f, Lime);
            }
            else
            {
                var n = _tight * 3f;
                C.Rect(186f + n, 58f + n * 2f, 32f - n * 2f, 68f - n * 4f, dark);
            }

            C.Rect(190f, CY - 12f, 24f, 24f, Color.FromHex("#8f989f"));
            if (_phase == 1)
            {
                Turned(202f, CY, _angle, -48f, -8f, 96f, 16f, Color.FromHex("#1b1d20"));
                Turned(202f, CY, _angle, -45f, -5f, 90f, 10f, Color.FromHex("#d8dde1"));
                Turned(202f, CY, _angle, 33f, -5f, 12f, 10f, Color.FromHex("#cc3333"));

                const float x = 20f, w = 130f, y = 162f;
                C.Rect(x, y, w, 9f, Shade);
                C.Rect(x + w * Lo / 1.2f, y, w * (_hi - Lo) / 1.2f, 9f, Green);
                C.Rect(x + w * _hi / 1.2f, y, w * (1.2f - _hi) / 1.2f, 9f, Red);
                C.Rect(x + w * _tight / 1.2f - 2f, y - 3f, 4f, 15f, Color.White);
            }

            Message(_phase == 0 ? "tq-strap" : _tight < Lo ? "tq-turn" : _tight <= _hi ? "tq-good" : "tq-too-tight");
        }
    }

    #endregion

    #region Drip bag (blood pack or RadAway): needle in the vein, then hold the bag up high

    private sealed class DripScene : Scene
    {
        private readonly bool _radAway;
        private int _phase;
        private float _fill, _bagY = 150f, _flow;
        private Vector2 _needle = new(336f, 44f);
        private bool _carry;
        private float? _lift;

        public DripScene(SelfTreatGame game, bool radAway) : base(game) => _radAway = radAway;
        public override string FirstStatus => L("status-needle");

        private static float Vein(float x) => 128f + MathF.Sin(x / 38f) * 6f;

        protected override void OnDown(float x, float y)
        {
            if (_phase == 0)
                _carry = Dist(x, y, _needle.X, _needle.Y) < 36f;
            else if (MathF.Abs(x - 322f) < 48f)
                _lift = y - _bagY;
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (_carry)
                _needle = new Vector2(x, y);
            if (_lift is { } lift)
                _bagY = Math.Clamp(y - lift, 54f, 150f);
        }

        protected override void OnUp(float x, float y)
        {
            _lift = null;
            if (!_carry)
                return;
            _carry = false;
            var v = Vein(x);
            if (x is > 30f and < 250f && MathF.Abs(y - v) < (Easy ? 14f : 9f))
            {
                _phase = 1;
                _needle = new Vector2(x, v);
                Say("drip-in", true);
                return;
            }

            if (y > 96f && x < 270f)
                Ouch("drip-missed");
            else
                Say("drip-elsewhere", false);
            _needle = new Vector2(336f, 44f);
        }

        protected override void OnStep(float dt, float el)
        {
            if (_phase != 1)
                return;
            if (_lift == null)
                _bagY = MathF.Min(150f, _bagY + dt * 60f);
            _flow = Math.Clamp((128f - _bagY) / 70f, 0f, 1f);
            _fill = MathF.Min(1f, _fill + dt * 0.3f * _flow);
            Status("status-bag", ("n", (int) MathF.Round((1f - _fill) * 100f)));
            if (_fill >= 1f)
                Win("drip-done");
        }

        protected override void OnDraw(float el)
        {
            var c = Color.FromHex(_radAway ? "#d8852a" : "#a01612");
            G.Limb(-20f, 270f, 130f, 28f);
            var vein = new List<Vector2>();
            for (var x = 20f; x < 256f; x += 6f)
                vein.Add(new Vector2(x, Vein(x)));
            Path(vein, 5f, Color.FromHex("#4a6fa8"));

            var by = _phase > 0 ? _bagY : 150f;
            var top = new Vector2(322f, by - 2f);
            var tube = new List<Vector2> { top };
            tube.AddRange(PixelCanvas.Bezier(top, new Vector2(322f, 176f), new Vector2(_needle.X + 40f, 170f), new Vector2(_needle.X + 8f, _needle.Y - 6f), 16));
            Path(tube, 6f, Color.FromHex("#d9d9d9"));
            if (_phase > 0 && _flow > 0f)
                Path(tube, 3f, c);

            Turned(_needle.X, _needle.Y, -0.6f, 0f, -2f, 22f, 4f, Color.FromHex("#e8edf0"));
            Turned(_needle.X, _needle.Y, -0.6f, 20f, -7f, 16f, 14f, Color.FromHex("#3d7fc4"));

            Picture(_radAway ? "radaway" : "bloodpack", 322f, by - 26f);
            C.Rect(356f, by - 50f, 9f, 48f, Shade);
            C.Rect(356f, by - 50f + 48f * _fill, 9f, 48f * (1f - _fill), c);
            if (_phase > 0)
                Dash(384f, 140f, 384f, 40f, Lime);
            Message(_phase == 0 ? "drip-needle" : _lift == null ? "drip-lift" : _flow > 0.7f ? "drip-good" : "drip-higher");
        }
    }

    #endregion

    #region Injections. A Stimpak pushes itself in: press and hold. A syringe has a plunger.

    private abstract class ShotScene : Scene
    {
        protected const float SX = 112f, SY = 136f, SZ = 6f;

        /// <summary>
        /// Empty and full pictures, the plunger as its own picture and how far it travels, and the rows that drain.
        /// NeedleX: column of the needle's tip in the bottom row, when it isn't the corner (the Super Stimpak's points almost straight down).
        /// </summary>
        protected sealed record Shot(string Empty, string Full, string? Rod, int Go, (int X, int Y, int W, int H)[] Fill, bool Tint = false, int NeedleX = 0);

        private static readonly Dictionary<string, Shot> Shots = new()
        {
            ["stimpak"] = new("stimpak-empty", "stimpak-full", null, 0, new[] { (17, 2, 31, 4), (0, 11, 15, 7) }),
            ["superstimpak"] = new("superstimpak-empty", "superstimpak-full", null, 0, new[] { (0, 3, 31, 19) }, NeedleX: 3),
            ["antidote"] = new("antidote-empty", "antidote-full", null, 0, new[] { (0, 6, 23, 10) }),
            ["medx"] = new("medx-empty", "medx-full", "medx-plunger", 4, new[] { (0, 10, 23, 7) }),
            ["syringe"] = new("syringe-empty", "syringe-fill", "syringe-plunger", 5, new[] { (0, 9, 22, 9) }, true),
        };

        protected readonly Shot S;
        protected readonly PixelSprite Pic;
        private readonly Color _liquid;
        private readonly float _levelFrom, _levelTo;
        protected readonly float Tolerance;

        protected int Phase;
        /// <summary>0..1 how much of the dose is in.</summary>
        protected float F;
        protected float Depth;
        protected Vector2 Tip = new(214f, 126f);
        protected Vector2? Carry;

        protected ShotScene(SelfTreatGame game, SelfTreatStartMessage msg, string fallback) : base(game)
        {
            S = Shots.GetValueOrDefault(msg.Look) ?? Shots[fallback];
            Pic = PixelSprite.Get(S.Empty);
            _liquid = msg.Liquid;
            _levelFrom = Math.Clamp(msg.LevelFrom, 0f, 1f);
            _levelTo = Math.Clamp(msg.LevelTo, 0f, _levelFrom);
            Tolerance = Easy ? 26f : 16f;
        }

        public override string FirstStatus => L("status-needle");

        protected static float Along(float dx, float dy) => (dy - dx) / MathF.Sqrt(2f);

        protected void Grab(float x, float y)
        {
            if (x > Tip.X - 24f && x < Tip.X + 200f && y < Tip.Y + 24f)
                Carry = new Vector2(x, y) - Tip;
        }

        protected bool MoveCarried(float x, float y)
        {
            if (Carry is not { } off)
                return false;
            Tip = new Vector2(x, y) - off;
            return true;
        }

        protected void Drop(string goodKey)
        {
            if (Carry == null)
                return;
            Carry = null;
            if (Dist(Tip.X, Tip.Y, SX, SY) < Tolerance)
            {
                Phase = 1;
                Tip = new Vector2(SX, SY);
                Say(goodKey, true);
            }
            else
                Say("shot-circle-missed", false);
        }

        protected void DrawShot(float shake = 0f)
        {
            SkinBack();
            if (Phase == 0)
                Ring(SX, SY, Tolerance * 0.8f, Bad);
            else
                C.Ellipse(SX, SY + 2f, 11f, 6f, 0f, Color.FromHex("#b5524a"));

            var straight = S.NeedleX > 0;
            var d = Depth * (straight ? 12f : 24f);
            var x0 = Snap(Tip.X - d - (S.NeedleX + 0.5f) * SZ) + shake;
            var y0 = Snap(Tip.Y + d - Pic.H * SZ + 3f);
            // The part of the needle under the skin is hidden.
            if (Phase > 0)
                C.Clip = straight ? (_, y) => y <= SY + 3f : (x, y) => y - SY <= x - SX;
            if (S.Rod != null)
            {
                var r = Snap(F * S.Go * SZ);
                C.Sprite(PixelSprite.Get(S.Rod), x0 - r, y0 + r, SZ);
            }

            C.Sprite(Pic, x0, y0, SZ);
            var gone = 1f - (_levelFrom + (_levelTo - _levelFrom) * F);
            var full = PixelSprite.Get(S.Full);
            foreach (var (fx, fy, fw, fh) in S.Fill)
            {
                var c = (int) MathF.Round(fh * gone);
                if (c < fh)
                    C.Sprite(full, x0, y0, SZ, false, false, fx, fy + c, fw, fh - c, S.Tint ? _liquid : null);
            }

            C.Clip = null;
            if (Phase == 0 && Carry == null)
                Dash(Tip.X - 8f, Tip.Y + 3f, SX + 20f, SY, Bad);
        }
    }

    private sealed class AutoInjectScene : ShotScene
    {
        private bool _hold;
        private Vector2 _anchor;

        public AutoInjectScene(SelfTreatGame game, SelfTreatStartMessage msg) : base(game, msg, "stimpak") { }

        protected override void OnDown(float x, float y)
        {
            if (Phase == 0)
            {
                Grab(x, y);
                return;
            }

            _hold = true;
            _anchor = new Vector2(x, y);
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (MoveCarried(x, y) || !_hold)
                return;
            if (Phase == 1)
            {
                Depth = Math.Clamp(Depth + Along(dx, dy) / 50f, 0f, 1f);
                if (Depth < 1f)
                    return;
                Phase = 2;
                _anchor = new Vector2(x, y);
                Say("stim-in", true);
            }
            else if (Phase == 2 && Vector2.Distance(new Vector2(x, y), _anchor) > Tolerance)
            {
                _hold = false;
                Depth = 0.45f;
                Phase = 1;
                Ouch("stim-slipped");
            }
        }

        protected override void OnUp(float x, float y)
        {
            Drop("stim-push-now");
            if (Phase == 2 && _hold)
                Say("stim-keep", false);
            _hold = false;
        }

        protected override void OnStep(float dt, float el)
        {
            if (Phase == 2 && _hold)
            {
                F = MathF.Min(1f, F + dt * (Easy ? 0.62f : 0.42f));
                if (F >= 1f)
                    Win("stim-done");
            }

            if (Phase == 0)
                Status("status-needle");
            else if (Phase == 1)
                Status("status-push");
            else
                Status("status-left", ("n", (int) MathF.Round((1f - F) * 100f)));
        }

        protected override void OnDraw(float el)
        {
            var going = Phase == 2 && _hold && !Over;
            DrawShot(going ? MathF.Round(MathF.Sin(el * 60f)) * PXF : 0f);
            if (going)
            {
                // Gas hissing out while it empties itself.
                for (var i = 0; i < 4; i++)
                {
                    var k = Mod(el * 2f + i * 0.25f, 1f);
                    C.Rect(250f + k * 50f, 46f - k * 14f + i * 5f, 8f, 5f, Color.White.WithAlpha(0.7f * (1f - k)));
                }
            }

            // Pressure gauge.
            const float cx = 48f, cy = 66f;
            var a = MathF.PI * (0.75f + 1.5f * (1f - F));
            C.Ellipse(cx, cy, 32f, 32f, 0f, Color.FromHex("#23262a"));
            C.Ellipse(cx, cy, 26f, 26f, 0f, Color.FromHex("#e9e4d2"));
            C.EllipseArc(cx, cy, 21f, 21f, 6f, Color.FromHex("#c0392b"), 0.75f * MathF.PI, 1.05f * MathF.PI);
            C.EllipseArc(cx, cy, 21f, 21f, 6f, Color.FromHex("#4a9a3a"), 1.05f * MathF.PI, 2.25f * MathF.PI);
            C.Line(cx, cy, cx + MathF.Cos(a) * 20f, cy + MathF.Sin(a) * 20f, 4f, Color.FromHex("#1b1d20"));

            if (Phase == 1)
                Dash(206f, 60f, 150f, 116f, Good);
            Message(Phase == 0 ? "shot-circle" : Phase == 1 ? "stim-push" : _hold ? "stim-hold" : "stim-press", true, 167f);
        }
    }

    private sealed class SyringeScene : ShotScene
    {
        private bool _push;
        private readonly float _limit;

        public SyringeScene(SelfTreatGame game, SelfTreatStartMessage msg) : base(game, msg, "syringe") => _limit = Easy ? 150f : 90f;

        protected override void OnDown(float x, float y)
        {
            if (Phase == 0)
            {
                Grab(x, y);
                return;
            }

            var r = F * S.Go * SZ;
            var px = Tip.X - 24f + (Pic.W - 3) * SZ - r;
            var py = Tip.Y + 24f - (Pic.H - 3) * SZ + r;
            if (Dist(x, y, px, py) < 46f)
                _push = true;
            else
                Say("syringe-grab", false);
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (MoveCarried(x, y) || !_push)
                return;
            var d = Along(dx, dy);
            if (d <= 0f)
                return;
            var fast = Speed > _limit;
            if (fast)
                Ouch("syringe-too-fast");
            F = MathF.Min(1f, F + d / (fast ? 200f : 84f));
            Status("status-in", ("n", (int) MathF.Round(F * 100f)));
            if (F >= 1f)
                Win("syringe-done");
        }

        protected override void OnUp(float x, float y)
        {
            _push = false;
            if (Carry == null)
                return;
            Drop("syringe-in");
            if (Phase > 0)
                Depth = 1f;
        }

        protected override void OnDraw(float el)
        {
            DrawShot();
            if (Phase == 1 && !_push && !Over)
                Dash(236f, 58f, 196f, 98f, Good);
            if (_push)
                Bar(14f, 40f, 90f, Speed / _limit, Speed > _limit * 0.8f, "push-speed");
            Message(Phase == 0 ? "shot-circle" : "syringe-push", true, 167f);
        }
    }

    #endregion

    #region Burn: rub ointment over all of it

    private sealed class BurnScene : Scene
    {
        private sealed class Spot
        {
            public float X, Y;
            public bool Deep, Covered;
        }

        private readonly List<Spot> _spots = new();
        private readonly float _limit;

        public BurnScene(SelfTreatGame game) : base(game)
        {
            _limit = Easy ? 900f : 560f;
            for (var y = 44f; y < 148f; y += 9f)
            for (var x = 90f; x < 316f; x += 9f)
            {
                var e = MathF.Pow((x - 202f) / 106f, 2) + MathF.Pow((y - 96f) / 46f, 2);
                if (e < 1f + 0.18f * MathF.Sin(x * 0.21f + y * 0.13f))
                    _spots.Add(new Spot { X = x, Y = y, Deep = e < 0.45f });
            }
        }

        public override string FirstStatus => L("status-covered", ("n", 0));

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (Speed > _limit)
            {
                Ouch("burn-rough");
                return;
            }

            foreach (var spot in _spots)
                if (!spot.Covered && Dist(x, y, spot.X, spot.Y) < (Easy ? 25f : 20f))
                    spot.Covered = true;
            var k = _spots.Count(s => s.Covered) / (float) _spots.Count;
            Status("status-covered", ("n", (int) MathF.Round(k * 100f)));
            if (k >= 0.95f)
                Win("burn-done");
        }

        protected override void OnDraw(float el)
        {
            SkinBack();
            foreach (var s in _spots)
            {
                C.Rect(s.X - 5f, s.Y - 5f, 10f, 10f, Color.FromHex(s.Deep ? "#6e1f16" : "#b4452f"));
                if ((int) (s.X * 7f + s.Y * 3f) % 5 == 0)
                    C.Rect(s.X - 3f, s.Y - 3f, 6f, 6f, Color.FromHex("#e08a5e"));
            }

            foreach (var s in _spots)
                if (s.Covered)
                    C.Rect(s.X - 5f, s.Y - 5f, 10f, 10f, Color.FromHex("#e1f0d7").WithAlpha(0.78f));

            var at = HandAt(330f, 70f);
            Tool("ointment", at.X, at.Y, 1.34f);
            if (Held)
                Bar(14f, 158f, 110f, Speed / _limit, Speed > _limit * 0.8f, "rub-speed");
            Message(Held ? "burn-gently" : "burn-rub", true);
        }
    }

    #endregion

    #region Stitches: needle in and out along the cut, then pull it shut

    private sealed class StitchScene : Scene
    {
        private readonly List<Vector2> _dots = new();
        private int _at;
        private float _shut;
        private Vector2 _needle = new(50f, 50f);
        private bool _sew, _tug;
        private readonly float _limit;

        public StitchScene(SelfTreatGame game) : base(game)
        {
            _limit = Easy ? 1100f : 700f;
            var n = Easy ? 4 : 5;
            for (var i = 0; i < n; i++)
            {
                var x = 110f + i * (184f / (n - 1));
                _dots.Add(new Vector2(x, 72f));
                _dots.Add(new Vector2(x + 8f, 120f));
            }
        }

        private bool Sewn => _at >= _dots.Count;
        public override string FirstStatus => L("status-stitches", ("done", 0), ("need", _dots.Count / 2));

        protected override void OnDown(float x, float y)
        {
            if (Sewn)
                _tug = true;
            else
                _sew = Dist(x, y, _needle.X, _needle.Y) < 44f;
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (Sewn)
            {
                if (!_tug)
                    return;
                _shut = Math.Clamp(_shut + dx / 130f, 0f, 1f);
                if (_shut >= 1f)
                    Win("stitch-done");
                return;
            }

            if (!_sew)
                return;
            _needle = new Vector2(x, y);
            if (Speed > _limit && _at > 0)
            {
                if (OuchedWithin(0.6))
                    return;
                _at--;
                Ouch("stitch-tore");
                return;
            }

            if (Dist(x, y, _dots[_at].X, _dots[_at].Y) >= 12f)
                return;
            _at++;
            Status("status-stitches", ("done", _at / 2), ("need", _dots.Count / 2));
            if (!Sewn)
                return;
            _sew = false;
            Say("stitch-pull-now", true);
        }

        protected override void OnUp(float x, float y)
        {
            _sew = false;
            _tug = false;
        }

        protected override void OnDraw(float el)
        {
            var k = 1f - _shut;
            SkinBack();
            C.Ellipse(202f, 96f, 112f, 6f + 14f * k, 0f, Color.FromHex("#c9705f"));
            C.Ellipse(202f, 96f, 108f, 2f + 10f * k, 0f, Color.FromHex("#5e0b0b"));
            if (k > 0.3f)
                G.Drip(196f, 104f, el, _at > 5 ? 1 : 2);

            var dots = _dots.Select(p => new Vector2(p.X, 96f + (p.Y - 96f) * (0.45f + 0.55f * k))).ToList();
            var thread = dots.Take(_at).ToList();
            if (Sewn)
                thread.Add(new Vector2(330f + _shut * 50f, 110f));
            else if (_at > 0)
                thread.Add(new Vector2(_needle.X + 15f, _needle.Y - 25f));
            Path(thread, 4f, Color.FromHex("#6b3fa0"));

            for (var i = 0; i < dots.Count; i++)
            {
                var s = i == _at ? 12f : 7f;
                C.Rect(dots[i].X - s / 2f, dots[i].Y - s / 2f, s, s, Color.FromHex(i < _at ? "#3d1f5e" : i == _at ? "#1d7a2a" : "#8d5a3f"));
            }

            if (!Sewn)
            {
                // Curved needle. Its point is where the mouse is.
                var cx = _needle.X + 4.6f;
                var cy = _needle.Y - 14.3f;
                C.EllipseArc(cx, cy, 15f, 15f, 7f, Color.FromHex("#3d444a"), 0.6f * MathF.PI, 1.75f * MathF.PI);
                C.EllipseArc(cx, cy, 15f, 15f, 3f, Color.FromHex("#dfe5e9"), 0.6f * MathF.PI, 1.75f * MathF.PI);
            }
            else if (!Over)
                Dash(320f, 130f, 386f, 130f, Ink);

            Message(Sewn ? "stitch-pull" : _sew ? "stitch-dot" : "stitch-grab", true);
        }
    }

    #endregion

    #region Dirty wound: pick out the dirt, then rinse

    private sealed class CleanScene : Scene
    {
        private sealed class Bit
        {
            public float X, Y;
            public int Look;
        }

        private readonly List<Bit> _dirt = new();
        private readonly int _all;
        private Bit? _grabbed;
        private float _rinse;

        public CleanScene(SelfTreatGame game) : base(game)
        {
            _all = Easy ? 4 : 5;
            for (var i = 0; i < _all; i++)
                _dirt.Add(new Bit { X = 202f + MathF.Cos(i * 2.4f) * (20f + i * 9f), Y = 98f + MathF.Sin(i * 2.4f) * (8f + i * 3f), Look = i % 3 });
        }

        public override string FirstStatus => L("status-dirt", ("done", 0), ("need", _all));

        protected override void OnDown(float x, float y)
        {
            _grabbed = _dirt.Where(b => Dist(x, y, b.X, b.Y) < 22f).OrderBy(b => Dist(x, y, b.X, b.Y)).FirstOrDefault();
        }

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (_grabbed != null)
                (_grabbed.X, _grabbed.Y) = (x, y);
        }

        protected override void OnUp(float x, float y)
        {
            if (_grabbed == null)
                return;
            if (In(x, y, 202f, 98f, 86f, 42f))
                Ouch("clean-fell-back");
            else
            {
                _dirt.Remove(_grabbed);
                Say(_dirt.Count > 0 ? "clean-got-it" : "clean-rinse-now", true);
                Status("status-dirt", ("done", _all - _dirt.Count), ("need", _all));
            }

            _grabbed = null;
        }

        protected override void OnStep(float dt, float el)
        {
            if (_dirt.Count > 0 || !Held || !In(Mx, My, 202f, 84f, 92f, 58f))
                return;
            _rinse += dt * (Speed > 25f ? 0.42f : 0.12f);
            Status("status-rinsed", ("n", (int) MathF.Round(MathF.Min(1f, _rinse) * 100f)));
            if (_rinse >= 1f)
                Win("clean-done");
        }

        protected override void OnDraw(float el)
        {
            var r = Math.Clamp(_rinse, 0f, 1f);
            SkinBack();
            C.Ellipse(202f, 98f, 96f, 46f, 0f, Color.FromHex("#c83c32").WithAlpha(0.35f * (1f - r)));
            C.Ellipse(202f, 98f, 78f, 34f, 0f, Color.FromHex("#c4604f"));
            C.Ellipse(202f, 98f, 66f, 25f, 0f, Color.FromHex(r > 0.6f ? "#a8322a" : "#6d1c17"));
            for (var i = 0; i < 5; i++)
                if (i / 5f >= r)
                    C.Ellipse(202f + MathF.Cos(i * 2.6f) * 46f, 98f + MathF.Sin(i * 2.6f) * 15f, 6f, 4f, 0f, Color.FromHex("#a89a4a"));

            foreach (var b in _dirt)
            {
                if (b.Look == 1)
                {
                    Picture("shrapnel", b.X, b.Y, 0.67f);
                    continue;
                }

                C.Rect(b.X - 9f, b.Y - 6f, 18f, 12f, Color.FromHex("#241a10"));
                C.Rect(b.X - 6f, b.Y - 4f, 12f, 8f, Color.FromHex(b.Look == 2 ? "#5b6a3a" : "#5a4228"));
            }

            var at = HandAt(340f, 60f);
            if (_dirt.Count > 0)
                Tool("hemostat", at.X, at.Y);
            else
            {
                Tool("antiseptic", at.X, at.Y);
                if (Held)
                    for (var i = 0; i < 5; i++)
                        C.Rect(at.X - 5f + i % 3 * 3f, at.Y + Mod(el * 2.4f + i * 0.2f, 1f) * 26f, 4f, 7f, Color.FromHex("#e2bd86"));
            }

            Message(_dirt.Count > 0 ? "clean-dirt" : "clean-rinse", true);
        }
    }

    #endregion

    #region Organ surgery: cut, open, clamp, stitch, seal

    private sealed class SurgeryScene : Scene
    {
        private enum Stage { Cut, Open, Gauze, Clamp, Sew, Seal }

        private static readonly Vector2[] Tear = { new(172f, 92f), new(190f, 104f), new(208f, 88f), new(228f, 100f) };
        private static readonly HashSet<string> Organs = new() { "eyes", "heart", "lungs", "liver", "kidneys", "stomach" };

        private readonly string _organ;
        private readonly (Vector2 At, float Clamped)[] _bleeders;
        private readonly float _tolerance;
        private Stage _stage = Stage.Cut;
        private bool _packed, _on, _right;
        private float _cut = 38f, _openL, _openR, _seal = 148f;
        private int _sewn;

        public SurgeryScene(SelfTreatGame game, SelfTreatStartMessage msg) : base(game)
        {
            _organ = "organ-" + (Organs.Contains(msg.Look) ? msg.Look : "stomach");
            _packed = msg.Packed;
            _tolerance = Easy ? 22f : 13f;
            var spots = new List<Vector2> { new(176f, 86f), new(222f, 112f) };
            if (!Easy)
                spots.Add(new Vector2(226f, 74f));
            _bleeders = spots.Select(p => (p, 0f)).ToArray();
        }

        public override string FirstStatus => L("status-surgery", ("n", 1));

        private void Next(Stage stage, string sayKey, int number)
        {
            _stage = stage;
            _on = false;
            Say(sayKey, true);
            Status("status-surgery", ("n", number));
        }

        protected override void OnDown(float x, float y)
        {
            switch (_stage)
            {
                case Stage.Cut: _on = Dist(x, y, 202f, _cut) < 26f; break;
                case Stage.Open: _right = x >= 202f; break;
                case Stage.Gauze: _on = Dist(x, y, 202f, 96f) < 50f; break;
                case Stage.Sew: _on = true; break;
                case Stage.Seal: _on = Dist(x, y, 202f, _seal) < 28f; break;
            }
        }

        protected override void OnUp(float x, float y) => _on = false;

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            switch (_stage)
            {
                case Stage.Cut when _on:
                    if (MathF.Abs(x - 202f) > _tolerance)
                    {
                        _on = false;
                        Ouch("surgery-slipped");
                        return;
                    }

                    _cut = MathF.Max(_cut, MathF.Min(150f, y));
                    if (_cut >= 148f)
                        Next(Stage.Open, "surgery-cut-done", 2);
                    break;
                case Stage.Open:
                    if (_right)
                        _openR = Math.Clamp(_openR + dx, 0f, 60f);
                    else
                        _openL = Math.Clamp(_openL - dx, 0f, 60f);
                    if (_openL >= 58f && _openR >= 58f)
                        Next(_packed ? Stage.Gauze : Stage.Clamp, "surgery-open-done", 3);
                    break;
                case Stage.Gauze when _on && Dist(x, y, 202f, 96f) > 95f:
                    _packed = false;
                    Next(Stage.Clamp, "surgery-gauze-done", 3);
                    break;
                case Stage.Sew when _on && Dist(x, y, Tear[_sewn].X, Tear[_sewn].Y) < 14f:
                    _sewn++;
                    if (_sewn >= Tear.Length)
                        Next(Stage.Seal, "surgery-sew-done", 5);
                    break;
                case Stage.Seal when _on:
                    if (MathF.Abs(x - 202f) > _tolerance + 4f)
                    {
                        _on = false;
                        Ouch("surgery-burned");
                        return;
                    }

                    _seal = MathF.Min(_seal, MathF.Max(38f, y));
                    if (_seal <= 40f)
                        Win("surgery-done");
                    break;
            }
        }

        protected override void OnStep(float dt, float el)
        {
            if (_stage != Stage.Clamp || !Held)
                return;
            for (var i = 0; i < _bleeders.Length; i++)
            {
                var (at, t) = _bleeders[i];
                if (t >= 1f || Dist(Mx, My, at.X, at.Y) >= 17f)
                    continue;
                t += dt * (Easy ? 2.2f : 1.4f);
                _bleeders[i] = (at, t);
                if (t < 1f)
                    return;
                if (_bleeders.All(b => b.Clamped >= 1f))
                    Next(Stage.Sew, "surgery-clamped", 4);
                else
                    Say("surgery-clamped", true);
                return;
            }
        }

        protected override void OnDraw(float el)
        {
            var left = 196f - _openL * 1.5f;
            var right = 208f + _openR * 1.5f;
            SkinBack();
            if (_stage is Stage.Cut)
            {
                Dash(202f, 38f, 202f, 150f, Bad);
                C.Line(202f, 36f, 202f, _cut, 6f, Color.FromHex("#8a1a14"));
            }
            else if (_stage is Stage.Seal)
            {
                C.Line(202f, 38f, 202f, _seal, 7f, Color.FromHex("#8a1a14"));
                C.Line(202f, _seal, 202f, 148f, 5f, Color.FromHex("#b98a6a"));
            }
            else
                DrawInside(left, right, el);

            if (_stage == Stage.Sew)
                C.Rect(Tear[_sewn].X - 6f, Tear[_sewn].Y - 6f, 12f, 12f, Green);

            if (!Over)
            {
                var at = _stage == Stage.Cut ? HandAt(202f, _cut) : HandAt(330f, 60f);
                var tool = _stage switch
                {
                    Stage.Cut => "scalpel",
                    Stage.Open => "retractor",
                    Stage.Clamp => "hemostat",
                    Stage.Sew => "suture",
                    Stage.Seal => "cautery",
                    _ => null,
                };
                if (_stage == Stage.Open && Held)
                    at.X = _right ? right : left;
                if (tool != null)
                    Tool(tool, at.X, at.Y, 1f, _stage == Stage.Open && at.X < 202f);
                if (_stage == Stage.Seal && _on)
                    Smoke(202f, _seal, el);
            }

            Message(_stage switch
            {
                Stage.Cut => "surgery-cut",
                Stage.Open => "surgery-open",
                Stage.Gauze => "surgery-gauze",
                Stage.Clamp => "surgery-clamp",
                Stage.Sew => "surgery-sew",
                _ => "surgery-seal",
            }, true);
        }

        private void DrawInside(float left, float right, float el)
        {
            C.RoundRect(left - 7f, 30f, right - left + 14f, 126f, 22f, Color.FromHex("#7a1f1a"));
            C.RoundRect(left, 36f, right - left, 114f, 18f, Color.FromHex("#2e0707"));

            if (_stage != Stage.Open || _openL + _openR > 70f)
            {
                C.Clip = (x, y) => PixelCanvas.InRoundRect(x, y, left, 36f, right - left, 114f, 18f);
                Picture(_organ, 202f, 96f, 2f);
                Path(Tear, 7f, Color.FromHex("#3a0505"));
                Path(Tear.Take(_sewn).ToList(), 4f, Color.FromHex("#d7c7f2"));
                if (!_packed)
                {
                    foreach (var (at, t) in _bleeders)
                        Bleeder(at, t, el, 20f);
                }

                C.Clip = null;
            }

            if (_packed)
            {
                var dragging = _stage == Stage.Gauze && _on;
                if (!dragging)
                    C.Clip = (x, y) => x >= left && x <= right && y is >= 36f and <= 150f;
                Picture("gauze", dragging ? Mx : 202f, dragging ? My : 96f, 1.34f);
                C.Clip = null;
            }

            if (_stage == Stage.Open)
            {
                Dash(left - 10f, 96f, MathF.Min(left - 11f, 70f), 96f, Ink);
                Dash(right + 10f, 96f, MathF.Max(right + 11f, 334f), 96f, Ink);
            }

            // Retractor blades holding it open.
            C.Rect(left - 9f, 66f, 9f, 60f, Color.FromHex("#aab3ba"));
            C.Rect(right, 66f, 9f, 60f, Color.FromHex("#aab3ba"));
        }
    }

    #endregion
}
