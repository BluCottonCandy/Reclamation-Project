// #Reclamation Project - the operation minigames (2026-12-28): cut a limb off, put it back on, take an organ out, put one in.
// Cutting off and taking out are ported from the mock-up (cyber-sprites/augment-ui/medical-full.html, buttons 16 and 17).
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed partial class SelfTreatGame
{
    /// <summary>A leg end, a head: a rounded shape standing upright.</summary>
    private static void Upright(PixelCanvas on, float cx, float hr, float y0, float y1)
    {
        on.RoundRect(cx - hr, y0, hr * 2f, y1 - y0, hr,
            PixelCanvas.HGrad(cx - hr, cx + hr, (0f, Skin[1]), (0.28f, Skin[0]), (0.7f, Skin[2]), (1f, Skin[3])));
        on.RoundRectStroke(cx - hr, y0, hr * 2f, y1 - y0, hr, 1.2f, Color.FromHex("#5b3a2a"));
    }

    #region Limbs: off and on

    private sealed class LimbScene : Scene
    {
        private enum Stage { Skin, Saw, Off, Clamp, Burn, Join, Sew, Seal }

        private const float Line = 170f, Mid = 100f;
        private static readonly Vector2 Stump = new(202f, 102f);
        private const float StumpR = 60f;
        private static readonly Vector2[] Burnable = MakeBurnable();

        private readonly TargetBodyPart _part;
        private readonly bool _tourniquet;
        private readonly float _h, _tolerance;
        private readonly PixelCanvas _piece = new(SW, SH);
        private readonly Vector2[] _seam;
        private readonly (Vector2 At, float Clamped)[] _bleeders =
        {
            (new Vector2(176f, 74f), 0f), (new Vector2(236f, 88f), 0f), (new Vector2(192f, 134f), 0f),
        };

        private Stage _stage;
        private bool _on;
        private float _cut, _deep, _still, _seal;
        private double _fast, _offAt;
        private readonly HashSet<int> _burned = new();
        private Vector2 _away = new(130f, 34f), _grab;
        private int _sewn;

        private static Vector2[] MakeBurnable()
        {
            var list = new List<Vector2>();
            for (var y = -54; y <= 54; y += 9)
            for (var x = -54; x <= 54; x += 9)
                if (x * x + y * y <= 54 * 54)
                    list.Add(new Vector2(x, y));
            return list.ToArray();
        }

        public LimbScene(SelfTreatGame game, SelfTreatStartMessage msg) : base(game)
        {
            _part = (TargetBodyPart) msg.Part;
            _tourniquet = msg.Tourniquet;
            _tolerance = Easy ? 26f : 17f;
            _h = _part switch
            {
                TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg => 42f,
                TargetBodyPart.LeftArm or TargetBodyPart.RightArm => 34f,
                TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot => 30f,
                _ => 26f,
            };
            _cut = Mid - _h;
            _seal = Mid + _h;
            _stage = msg.Kind == SelfTreatKind.PutOn ? Stage.Join : Stage.Skin;
            _seam = Enumerable.Range(0, 5).Select(i => new Vector2(Line + (i % 2 == 0 ? -12f : 12f), Mid - _h + 9f + i * (_h * 2f - 18f) / 4f)).ToArray();
            DrawPiece();
        }

        public override string FirstStatus => _stage == Stage.Join ? L("op-status-on", ("n", 1)) : L("op-status-off", ("n", 1));

        private void Next(Stage stage, string sayKey, string statusKey, int number)
        {
            _stage = stage;
            _on = false;
            Say(sayKey, true);
            Status(statusKey, ("n", number));
        }

        #region Playing

        protected override void OnDown(float x, float y)
        {
            _fast = 0;
            switch (_stage)
            {
                case Stage.Skin: _on = MathF.Abs(x - Line) < 26f && MathF.Abs(y - _cut) < 26f; break;
                case Stage.Saw: _on = MathF.Abs(x - Line) < 60f; break;
                case Stage.Join:
                    _on = x > Line + _away.X - 20f && MathF.Abs(y - Mid - _away.Y) < 64f;
                    _grab = _away - new Vector2(x, y);
                    break;
                case Stage.Seal: _on = Dist(x, y, Line, _seal) < 28f; break;
                default: _on = true; break;
            }
        }

        protected override void OnUp(float x, float y)
        {
            _on = false;
            if (_stage == Stage.Join)
                TryJoin();
        }

        private void TryJoin()
        {
            if (_away.Length() > (Easy ? 16f : 10f))
                return;
            _away = Vector2.Zero;
            Next(Stage.Sew, "op-join-done", "op-status-on", 2);
        }

        private bool Bone => _deep is >= 0.3f and < 0.72f;
        private float SawLimit => (Bone ? 750f : 1100f) * (Easy ? 1.35f : 1f);

        protected override void OnMove(float x, float y, float dx, float dy)
        {
            if (!_on)
                return;
            switch (_stage)
            {
                case Stage.Skin:
                    if (MathF.Abs(x - Line) > _tolerance)
                    {
                        _on = false;
                        Ouch("surgery-slipped");
                        return;
                    }

                    _cut = MathF.Max(_cut, MathF.Min(Mid + _h, y));
                    if (_cut >= Mid + _h - 2f)
                        Next(Stage.Saw, "op-skin-done", "op-status-off", 2);
                    break;
                case Stage.Saw: Sawing(x, dy); break;
                case Stage.Join:
                    _away = new Vector2(Math.Clamp(x + _grab.X, 0f, 190f), Math.Clamp(y + _grab.Y, -60f, 60f));
                    if (_away.Length() < (Easy ? 8f : 5f))
                        TryJoin();
                    break;
                case Stage.Sew when Dist(x, y, _seam[_sewn].X, _seam[_sewn].Y) < 13f:
                    _sewn++;
                    if (_sewn >= _seam.Length)
                        Next(Stage.Seal, "surgery-sew-done", "op-status-on", 3);
                    break;
                case Stage.Seal:
                    if (MathF.Abs(x - Line) > _tolerance + 4f)
                    {
                        _on = false;
                        Ouch("op-burned");
                        return;
                    }

                    _seal = MathF.Min(_seal, MathF.Max(Mid - _h, y));
                    if (_seal <= Mid - _h + 2f)
                        Win("op-on-done");
                    break;
            }
        }

        private void Sawing(float x, float dy)
        {
            if (MathF.Abs(x - Line) > 62f)
            {
                _on = false;
                Ouch("op-saw-out");
                return;
            }

            // A short burst is fine. Keep it up and the saw jumps.
            if (Speed > SawLimit)
            {
                if (_fast <= 0)
                    _fast = G.Now;
                if (G.Now - _fast > 0.12)
                {
                    _on = false;
                    _fast = 0;
                    Ouch("op-saw-fast");
                    return;
                }
            }
            else
                _fast = 0;

            var before = Bone;
            var flesh = _deep < 0.3f;
            _deep = MathF.Min(1f, _deep + MathF.Abs(dy) / (Bone ? 3000f : 1500f));
            if (flesh && Bone)
                Say("op-bone", false);
            else if (before && !Bone)
                Say("op-bone-done", true);
            if (_deep < 1f)
                return;
            _offAt = G.Now;
            Next(Stage.Off, "op-off", "op-status-off", 2);
        }

        protected override void OnStep(float dt, float el)
        {
            if (_stage == Stage.Off && G.Now - _offAt > 1.0)
            {
                _stage = Stage.Clamp;
                Status("op-status-off", ("n", 3));
            }

            if (!Held)
                return;

            if (_stage == Stage.Clamp)
            {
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
                    {
                        Held = false;
                        Next(Stage.Burn, "surgery-clamped", "op-status-off", 4);
                    }
                    else
                        Say("surgery-clamped", true);
                    return;
                }
            }
            else if (_stage == Stage.Burn)
            {
                var p = new Vector2(Mx, My) - Stump;
                for (var i = 0; i < Burnable.Length; i++)
                    if (Vector2.Distance(p, Burnable[i]) < 15f)
                        _burned.Add(i);
                _still = Speed < 25f && p.Length() < StumpR ? _still + dt : 0f;
                if (_still > 0.7f)
                {
                    _still = 0f;
                    Ouch("op-burn-still");
                }

                if (_burned.Count >= Burnable.Length * 0.97f)
                    Win("op-off-done");
            }
        }

        #endregion

        #region Picture

        private static readonly Color Meat = Color.FromHex("#a8322a"), BoneColor = Color.FromHex("#efe6cf"), Blood = Color.FromHex("#d3231c");

        /// <summary>The part that comes off, lying in place. Everything right of the line.</summary>
        private void DrawPiece()
        {
            var on = _piece;
            on.Clip = (x, _) => x >= Line;
            switch (_part)
            {
                case TargetBodyPart.Head:
                    G.Limb(Line - 60f, Line + 70f, Mid, _h, on);
                    G.Limb(Line + 24f, Line + 142f, Mid, 48f, on);
                    break;
                case TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot:
                {
                    // Lying on their back: the toes point up.
                    var foot = _part is TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot;
                    var x = foot ? Line + 70f : Line + 150f;
                    var r = foot ? 24f : 21f;
                    G.Limb(Line - 60f, x + 8f, Mid, _h, on);
                    Upright(on, x - r + 9f, 9f, 26f, 58f);
                    Upright(on, x, r, 40f, Mid + _h);
                    on.Rect(x - r - 6f, Mid - _h + 9f, 18f, _h * 1.3f, Skin[0]);
                    on.Rect(x - r + 3f, 31f, 6f, 6f, Skin[3]);
                    break;
                }
                default:
                {
                    var hand = _part is TargetBodyPart.LeftHand or TargetBodyPart.RightHand;
                    var x = hand ? Line + 34f : Line + 118f;
                    var r = hand ? _h + 8f : _h - 6f;
                    var w = (r * 2f - 4f) / 4f;
                    for (var i = 0; i < 4; i++)
                        G.Limb(x + 30f, x + (hand ? 142f : 96f) - i switch { 0 => 12f, 2 => 4f, 3 => 22f, _ => 0f }, Mid - r + 2f + i * w + w / 2f, w / 2f - 1f, on);
                    G.Limb(x + 6f, x + (hand ? 72f : 52f), Mid + r + 3f, hand ? 10f : 7f, on);
                    G.Limb(Line - (hand ? 6f : 30f), x + 30f, Mid, _h, on);
                    G.Limb(x - 12f, x + (hand ? 92f : 62f), Mid, r, on);
                    break;
                }
            }

            on.Clip = null;
        }

        private void DrawEnds(float right, float angle)
        {
            // Open ends: meat with the bone in the middle.
            Turned(Line + right, Mid, angle, -3f, -_h + 3f, 9f, _h * 2f - 6f, Meat);
            Turned(Line + right, Mid, angle, -3f, -10f, 9f, 20f, BoneColor);
        }

        private void DrawBody()
        {
            C.Clip = (x, _) => x < Line;
            if (_part == TargetBodyPart.Head)
                G.Limb(-120f, 96f, Mid, 66f);
            G.Limb(-60f, Line + 60f, Mid, _h);
            C.Clip = null;
            if (!_tourniquet)
                return;
            C.Rect(84f, Mid - _h - 6f, 27f, _h * 2f + 12f, Color.FromHex("#23282d"));
            C.Rect(90f, Mid - _h - 6f, 6f, _h * 2f + 12f, Color.FromHex("#3b444c"));
            C.Rect(78f, Mid - 6f, 39f, 12f, Color.FromHex("#aab3ba"));
        }

        protected override void OnDraw(float el)
        {
            var top = Mid - _h;
            if (_stage is Stage.Clamp or Stage.Burn)
                DrawStump(el);
            else
            {
                DrawBody();
                DrawLimb(top, el);
            }

            if (!Over)
                DrawTool(top, el);
            C.Rect(0f, 0f, SW, 21f, BioMonitorColors.Background);
            Message(_stage switch
            {
                Stage.Skin => "op-skin",
                Stage.Saw => Bone ? "op-saw-bone" : "op-saw",
                Stage.Clamp => "surgery-clamp",
                Stage.Burn => "op-burn",
                Stage.Join => "op-join",
                Stage.Sew => "op-sew",
                Stage.Seal => "surgery-seal",
                _ => "op-off",
            });
        }

        private void DrawLimb(float top, float el)
        {
            switch (_stage)
            {
                case Stage.Off:
                {
                    var k = Math.Clamp((float) (G.Now - _offAt) / 0.9f, 0f, 1f);
                    var fall = new Vector2(k * k * 240f, k * k * 46f);
                    var angle = 0.05f + k * 0.35f;
                    if (k < 1f)
                        C.Blit(_piece, fall, new Vector2(Line, Mid), angle);
                    C.Rect(Line - 6f, top + 3f, 9f, _h * 2f - 6f, Meat);
                    C.Rect(Line - 6f, Mid - 10f, 9f, 20f, BoneColor);
                    if (!_tourniquet)
                        G.Drip(Line, Mid, el, 5);
                    break;
                }
                case Stage.Join:
                    C.Blit(_piece, _away, new Vector2(Line, Mid), 0f);
                    C.Rect(Line - 6f, top + 3f, 9f, _h * 2f - 6f, Meat);
                    C.Rect(Line - 6f, Mid - 10f, 9f, 20f, BoneColor);
                    C.Rect(Line + _away.X - 3f, top + 3f + _away.Y, 9f, _h * 2f - 6f, Meat);
                    C.Rect(Line + _away.X - 3f, Mid - 10f + _away.Y, 9f, 20f, BoneColor);
                    if (!_on && _away.X > 40f)
                        Dash(Line + _away.X - 10f, Mid + _away.Y, Line + 12f, Mid, Lime);
                    break;
                case Stage.Sew or Stage.Seal:
                    C.Blit(_piece, Vector2.Zero, new Vector2(Line, Mid), 0f);
                    C.Line(Line, top + 2f, Line, _stage == Stage.Seal ? _seal : Mid + _h - 2f, 6f, Color.FromHex("#8a1a14"));
                    if (_stage == Stage.Seal)
                        C.Line(Line, _seal, Line, Mid + _h - 2f, 5f, Color.FromHex("#b98a6a"));
                    Path(_seam.Take(_sewn).ToList(), 4f, Color.FromHex("#d7c7f2"));
                    if (_stage == Stage.Sew)
                    {
                        foreach (var dot in _seam.Skip(_sewn))
                            C.Rect(dot.X - 3f, dot.Y - 3f, 6f, 6f, Color.FromHex("#8d5a3f"));
                        C.Rect(_seam[_sewn].X - 6f, _seam[_sewn].Y - 6f, 12f, 12f, Green);
                    }

                    break;
                default:
                    C.Blit(_piece, Vector2.Zero, new Vector2(Line, Mid), _stage == Stage.Saw ? Math.Clamp((_deep - 0.72f) / 0.28f, 0f, 1f) * 0.05f : 0f);
                    if (_stage == Stage.Skin)
                    {
                        Dash(Line, top, Line, Mid + _h, Bad);
                        C.Rect(Line - 3f, top, 6f, MathF.Max(0f, _cut - top), Color.FromHex("#8a1a14"));
                        if (!Held)
                            Ring(Line, MathF.Max(_cut, top + 4f), 12f, Green);
                        break;
                    }

                    DrawSawCut(top, el);
                    break;
            }
        }

        private void DrawSawCut(float top, float el)
        {
            var w = 6f + MathF.Round(_deep * 3f) * 3f;
            C.Rect(Line - w / 2f, top, w, _h * 2f, Color.FromHex("#5e0b0b"));
            if (_deep >= 0.3f)
            {
                C.Rect(Line - w / 2f, Mid - 12f, w, 24f, Bone ? BoneColor : Color.FromHex("#7d6f58"));
                if (Bone)
                    C.Rect(Line - w / 2f, Mid - 12f, w, 24f * (_deep - 0.3f) / 0.42f, Color.FromHex("#5e0b0b"));
            }

            if (_on && Speed > 60f)
                for (var i = 0; i < 5; i++)
                {
                    var q = Mod(el * 3f + i * 0.2f, 1f);
                    C.Rect(Line - 9f - q * 30f + i % 2 * 6f, Mid + (i - 2) * 12f + q * 24f, 6f, 6f, Bone ? BoneColor : Blood);
                }

            if (!_tourniquet)
                G.Drip(Line - 10f, Mid + _h - 4f, el, 4);
            // Left: how far through. Right: how fast, red is too fast.
            C.Rect(8f, 162f, 90f, 8f, Shade);
            C.Rect(8f, 162f, 90f * _deep, 8f, Lime);
            if (_on)
                Bar(306f, 162f, 90f, Speed / SawLimit, Speed > SawLimit * 0.8f);
        }

        private void DrawStump(float el)
        {
            C.Ellipse(Stump.X, Stump.Y, StumpR + 12f, StumpR + 12f, 0f, Color.FromHex("#5b3a2a"));
            C.Ellipse(Stump.X, Stump.Y, StumpR + 9f, StumpR + 9f, 0f, Skin[0]);
            C.Ellipse(Stump.X, Stump.Y, StumpR + 3f, StumpR + 3f, 0f, Color.FromHex("#e3bd6e"));
            C.Ellipse(Stump.X, Stump.Y, StumpR - 3f, StumpR - 3f, 0f, Color.FromHex("#8f2720"));
            for (var i = 0; i < 9; i++)
            {
                var dir = Rot(1f, 0f, i * 0.7f + 0.3f);
                C.Line(Stump.X + dir.X * 24f, Stump.Y + dir.Y * 24f, Stump.X + dir.X * 54f, Stump.Y + dir.Y * 54f, 3f, Color.FromHex("#6d1c17"));
            }

            C.Ellipse(Stump.X, Stump.Y, 18f, 18f, 0f, Color.FromHex("#b9ab8a"));
            C.Ellipse(Stump.X, Stump.Y, 15f, 15f, 0f, BoneColor);
            C.Ellipse(Stump.X, Stump.Y, 7f, 7f, 0f, Color.FromHex("#b5524a"));

            if (_stage == Stage.Burn)
            {
                foreach (var i in _burned)
                    C.Rect(Stump.X + Burnable[i].X - 6f, Stump.Y + Burnable[i].Y - 6f, 12f, 12f, Color.FromHex(i % 3 == 0 ? "#5d3020" : "#4a2418"));
                return;
            }

            foreach (var (at, t) in _bleeders)
                Bleeder(at, t, el, _tourniquet ? 10f : 26f);
        }

        private void DrawTool(float top, float el)
        {
            var at = HandAt(330f, 120f);
            switch (_stage)
            {
                case Stage.Skin:
                    if (_on)
                        Tool("scalpel", Line + (Mx - Line) * 0.5f, _cut);
                    else
                        Tool("scalpel", Mx > 0f ? Mx : Line, Mx > 0f ? My : top);
                    break;
                case Stage.Saw:
                    Tool("saw", _on ? Line : Mx > 0f ? Mx : Line + 6f, Mx > 0f ? Math.Clamp(My, Mid - 36f, Mid + 36f) : Mid, 2f);
                    break;
                case Stage.Clamp: Tool("hemostat", at.X, at.Y); break;
                case Stage.Sew: Tool("suture", at.X, at.Y); break;
                case Stage.Burn or Stage.Seal:
                    Tool("cautery", at.X, at.Y);
                    if (Held)
                        Smoke(at.X, at.Y, el);
                    break;
            }
        }

        #endregion
    }

    #endregion

    #region Organs: out and in

    private sealed class OrganScene : Scene
    {
        private enum Stage { Cut, Open, Clamp, Free, Lift, Place, Join, Seal }

        private static readonly HashSet<string> Organs = new() { "brain", "eyes", "heart", "lungs", "liver", "kidneys", "stomach", "appendix" };
        private static readonly Vector2 Middle = new(202f, 98f), Dish = new(350f, 112f);
        /// <summary>The three vessels that hold it, seen from their far ends.</summary>
        private static readonly Vector2[] Vessels = { new(118f, 62f), new(288f, 66f), new(206f, 150f) };

        private readonly bool _in;
        private readonly string _organ;
        private readonly float _tolerance, _limit;
        private readonly float[] _clamped = new float[3];
        /// <summary>Vessel cut through (taking out) or connected (putting in).</summary>
        private readonly bool[] _done = new bool[3];

        private Stage _stage = Stage.Cut;
        private bool _on, _right;
        private float _cut = 38f, _openL, _openR, _seal = 148f;
        private double _fast;
        private Vector2 _at, _grab;

        public OrganScene(SelfTreatGame game, SelfTreatStartMessage msg) : base(game)
        {
            _in = msg.Kind == SelfTreatKind.PutIn;
            _organ = "organ-" + (Organs.Contains(msg.Look) ? msg.Look : "stomach");
            _tolerance = Easy ? 22f : 13f;
            _limit = Easy ? 620f : 420f;
            _at = _in ? Dish : Middle;
        }

        public override string FirstStatus => L(_in ? "op-status-in" : "op-status-out", ("n", 1));

        private static Vector2 Along(int vessel, float k) => Middle + (Vessels[vessel] - Middle) * k;

        private void Next(Stage stage, string sayKey, int number)
        {
            _stage = stage;
            _on = false;
            Say(sayKey, true);
            Status(_in ? "op-status-in" : "op-status-out", ("n", number));
        }

        protected override void OnDown(float x, float y)
        {
            _fast = 0;
            switch (_stage)
            {
                case Stage.Cut: _on = Dist(x, y, 202f, _cut) < 26f; break;
                case Stage.Open: _right = x >= 202f; break;
                case Stage.Lift or Stage.Place:
                    _on = Dist(x, y, _at.X, _at.Y) < 34f;
                    _grab = _at - new Vector2(x, y);
                    break;
                case Stage.Seal: _on = Dist(x, y, 202f, _seal) < 28f; break;
                default: _on = true; break;
            }
        }

        protected override void OnUp(float x, float y)
        {
            var held = _on;
            _on = false;
            if (!held || _stage is not (Stage.Lift or Stage.Place))
                return;

            var goal = _in ? Middle : Dish;
            if (Vector2.Distance(_at, goal) < (_in ? Easy ? 30f : 20f : 44f))
            {
                _at = goal;
                if (_in)
                    Next(Stage.Join, "op-place-done", 4);
                else
                    Next(Stage.Seal, "op-lift-done", 6);
                return;
            }

            _at = _in ? Dish : Middle;
            Say(_in ? "op-place-missed" : "op-lift-missed", false);
        }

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
                    if (_openL < 58f || _openR < 58f)
                        break;
                    Held = false;
                    Next(_in ? Stage.Place : Stage.Clamp, "surgery-open-done", 3);
                    break;
                case Stage.Free or Stage.Join when _on: Vessel(x, y); break;
                case Stage.Lift or Stage.Place when _on: Carry(x, y); break;
                case Stage.Seal when _on:
                    if (MathF.Abs(x - 202f) > _tolerance + 4f)
                    {
                        _on = false;
                        Ouch("op-burned");
                        return;
                    }

                    _seal = MathF.Min(_seal, MathF.Max(38f, y));
                    if (_seal <= 40f)
                        Win(_in ? "op-in-done" : "op-out-done");
                    break;
            }
        }

        private void Vessel(float x, float y)
        {
            for (var i = 0; i < 3; i++)
            {
                var spot = Along(i, 0.52f);
                if (_done[i] || Dist(x, y, spot.X, spot.Y) >= 12f)
                    continue;
                _done[i] = true;
                if (_done.All(d => d))
                    Next(_in ? Stage.Seal : Stage.Lift, _in ? "op-connected" : "op-snip", 5);
                else
                    Say(_in ? "op-connected" : "op-snip", true);
                return;
            }

            // The blade must stay off the organ itself.
            if (_in || Dist(x, y, Middle.X, Middle.Y) >= 16f)
                return;
            _on = false;
            Ouch("op-nicked");
        }

        private void Carry(float x, float y)
        {
            _at = new Vector2(Math.Clamp(x + _grab.X, 30f, 380f), Math.Clamp(y + _grab.Y, 40f, 150f));
            if (Speed <= _limit)
            {
                _fast = 0;
                return;
            }

            if (_fast <= 0)
                _fast = G.Now;
            if (G.Now - _fast <= 0.11)
                return;
            _fast = 0;
            _on = false;
            _at = _in ? Dish : Middle;
            Ouch("op-tore");
        }

        protected override void OnStep(float dt, float el)
        {
            if (_stage != Stage.Clamp || !Held)
                return;
            for (var i = 0; i < 3; i++)
            {
                var spot = Along(i, 0.8f);
                if (_clamped[i] >= 1f || Dist(Mx, My, spot.X, spot.Y) >= 17f)
                    continue;
                _clamped[i] += dt * (Easy ? 2.2f : 1.4f);
                if (_clamped[i] < 1f)
                    return;
                if (_clamped.All(c => c >= 1f))
                {
                    Held = false;
                    Next(Stage.Free, "surgery-clamped", 4);
                }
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
            if (_in || _stage is not (Stage.Cut or Stage.Open))
                DrawDish();

            if (_stage == Stage.Cut)
            {
                Dash(202f, 38f, 202f, 150f, Bad);
                C.Line(202f, 36f, 202f, _cut, 6f, Color.FromHex("#8a1a14"));
            }
            else if (_stage == Stage.Seal)
            {
                C.Line(202f, 38f, 202f, _seal, 7f, Color.FromHex("#8a1a14"));
                C.Line(202f, _seal, 202f, 148f, 5f, Color.FromHex("#b98a6a"));
            }
            else
                DrawInside(left, right, el);

            // Loose: in the dish, or on its way.
            if (_in ? _stage is Stage.Cut or Stage.Open or Stage.Place : _stage is Stage.Lift or Stage.Seal)
                Picture(_organ, _at.X, _at.Y, 2f);
            if (_stage is Stage.Lift or Stage.Place)
            {
                if (_on)
                    Bar(10f, 160f, 90f, Speed / _limit, Speed > _limit * 0.8f);
                else if (_in)
                    Dash(Dish.X - 36f, Dish.Y, Middle.X + 24f, Middle.Y, Lime);
                else
                    Dash(Middle.X + 24f, Middle.Y, Dish.X - 30f, Dish.Y, Lime);
            }

            if (!Over)
                DrawTool(left, right, el);
            Message(_stage switch
            {
                Stage.Cut => "surgery-cut",
                Stage.Open => "surgery-open",
                Stage.Clamp => "op-clamp",
                Stage.Free => "op-free",
                Stage.Lift => "op-lift",
                Stage.Place => "op-place",
                Stage.Join => "op-connect",
                _ => "surgery-seal",
            }, true);
        }

        private void DrawDish()
        {
            C.Ellipse(Dish.X, Dish.Y + 4f, 48f, 40f, 0f, Color.FromHex("#4d555b"));
            C.Ellipse(Dish.X, Dish.Y, 48f, 40f, 0f, Color.FromHex("#c3ccd2"));
            C.Ellipse(Dish.X, Dish.Y + 2f, 39f, 31f, 0f, Color.FromHex("#8d979e"));
        }

        private void DrawInside(float left, float right, float el)
        {
            C.RoundRect(left - 7f, 30f, right - left + 14f, 126f, 22f, Color.FromHex("#7a1f1a"));
            C.RoundRect(left, 36f, right - left, 114f, 18f, Color.FromHex("#2e0707"));
            if (_stage != Stage.Open || _openL + _openR > 70f)
            {
                C.Clip = (x, y) => PixelCanvas.InRoundRect(x, y, left, 36f, right - left, 114f, 18f);
                for (var i = 0; i < 3; i++)
                {
                    // Cut through, or not connected yet: only the outer end is there.
                    var from = Along(i, _done[i] != _in ? 0.62f : 0f);
                    C.Line(from.X, from.Y, Vessels[i].X, Vessels[i].Y, 15f, Color.FromHex("#4a0c0c"));
                    C.Line(from.X, from.Y, Vessels[i].X, Vessels[i].Y, 9f, Color.FromHex("#b3362c"));
                }

                if (_in ? _stage == Stage.Join : _stage != Stage.Lift)
                    Picture(_organ, Middle.X, Middle.Y, 2f);
                for (var i = 0; i < 3; i++)
                {
                    var clamp = Along(i, 0.8f);
                    if (_in || _clamped[i] >= 1f)
                        Clamped(clamp);
                    else
                    {
                        C.Rect(clamp.X - 6f, clamp.Y - 6f, 12f, 12f, MathF.Sin(el * 9f) > 0f ? Color.FromHex("#ff5a4a") : Color.FromHex("#d3231c"));
                        if (_clamped[i] > 0f)
                            C.Rect(clamp.X - 12f, clamp.Y + 10f, 24f * _clamped[i], 5f, Green);
                    }

                    var spot = Along(i, 0.52f);
                    if (_stage is Stage.Free or Stage.Join && !_done[i])
                        C.Rect(spot.X - 6f, spot.Y - 6f, 12f, 12f, Green);
                }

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

        private void DrawTool(float left, float right, float el)
        {
            var at = _stage == Stage.Cut ? HandAt(202f, _cut) : HandAt(330f, 60f);
            if (_stage == Stage.Open && Held)
                at.X = _right ? right : left;
            Tool(_stage switch
            {
                Stage.Cut or Stage.Free => "scalpel",
                Stage.Open => "retractor",
                Stage.Join => "suture",
                Stage.Seal => "cautery",
                _ => "hemostat",
            }, at.X, at.Y, 1f, _stage == Stage.Open && at.X < 202f);
            if (_stage == Stage.Seal && _on)
                Smoke(202f, _seal, el);
        }
    }

    #endregion
}
