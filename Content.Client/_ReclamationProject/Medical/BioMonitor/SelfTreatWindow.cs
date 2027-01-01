// #Reclamation Project - self-treatment minigames: wrap a bandage, set a bone, pull something out, pack internal bleeding.
// Ported from the approved mock-up (cyber-sprites/augment-ui/health-scan.html): same scenes, same speed rules,
// same SS14 pixel look (drawn full size, shrunk to 1/3, colours flattened, scaled back up with hard pixels).
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed class SelfTreatWindow : DefaultWindow
{
    public readonly int Id;
    /// <summary>A result (or cancel) has been sent already, so closing doesn't send "gave up".</summary>
    public bool Sent;
    public event Action? OnMistake;
    public event Action<float>? OnDone;
    /// <summary>The player wants to do it the ordinary way instead of playing the minigame.</summary>
    public event Action? OnNormalWay;

    private readonly SelfTreatGame _game;

    public SelfTreatWindow(SelfTreatStartMessage msg)
    {
        Id = msg.Id;
        BioMonitorColors.SetTheme(msg.InstituteStyle);
        Title = Loc.GetString($"self-treat-title-{msg.Kind.ToString().ToLowerInvariant()}");
        SetSize = new Vector2(680, 470);
        Resizable = false;

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        // Wraps onto more lines: the longer explanations don't fit on one.
        var hint = new RichTextLabel { HorizontalExpand = true };
        hint.SetMessage(Loc.GetString($"self-treat-hint-{msg.Kind.ToString().ToLowerInvariant()}", ("steps", Math.Max(1, msg.Steps))),
            BioMonitorColors.Text);
        var status = new Label { FontColorOverride = BioMonitorColors.Dim };
        var time = new Label { FontColorOverride = BioMonitorColors.Dim, HorizontalExpand = true, Align = Label.AlignMode.Right };

        _game = new SelfTreatGame(msg) { VerticalExpand = true, HorizontalExpand = true };
        _game.Status += text => status.Text = text;
        _game.Clock += seconds => time.Text = $"{seconds:0.0} s";
        _game.Mistake += () => OnMistake?.Invoke();
        _game.Done += rough =>
        {
            if (Sent)
                return;
            Sent = true;
            OnDone?.Invoke(rough);
        };
        status.Text = _game.StartStatus;

        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        row.AddChild(status);
        row.AddChild(time);
        if (msg.NormalWay)
        {
            var normal = new Button
            {
                Text = Loc.GetString("self-treat-normal-way"),
                ToolTip = Loc.GetString("self-treat-normal-way-tooltip"),
                Margin = new Thickness(10, 0, 0, 0),
            };
            normal.OnPressed += _ =>
            {
                if (Sent)
                    return;
                Sent = true;
                OnNormalWay?.Invoke();
            };
            row.AddChild(normal);
        }

        var background = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = BioMonitorColors.Background },
            VerticalExpand = true,
            HorizontalExpand = true,
        };
        box.AddChild(hint);
        box.AddChild(_game);
        box.AddChild(row);
        box.Margin = new Thickness(8);
        background.AddChild(box);
        Contents.AddChild(background);
    }
}

/// <summary>The play area: a 404 x 176 scene, the same size and coordinates as the mock-up's canvas.</summary>
public sealed partial class SelfTreatGame : Control
{
    private const float SW = 404f, SH = 176f;
    private const float CY = 92f, HR = 27f, STEP = 29f;
    private const int PXF = PixelCanvas.F;

    private static readonly Color[] Skin =
    {
        Color.FromHex("#f2c9a8"), Color.FromHex("#dba27f"), Color.FromHex("#b97c5a"), Color.FromHex("#8d5a3f"),
    };

    private static readonly Color Ok = Color.FromHex("#4cc94c");
    private static readonly Color Crit = Color.FromHex("#e2483a");
    private static readonly Color Dim = Color.FromHex("#9aa39a");
    private static readonly Color Ink = Color.FromHex("#2b1a12");

    public event Action<string>? Status;
    public event Action<float>? Clock;
    public event Action? Mistake;
    public event Action<float>? Done;
    public readonly string StartStatus;

    private readonly IGameTiming _timing;
    private readonly IClyde _clyde;
    private readonly PixelCanvas _cv = new(SW, SH);
    private readonly List<(string Text, float X, float Y, float Size, Color Color, bool Center)> _texts = new();

    private readonly SelfTreatKind _kind;
    private readonly bool _easy;
    private readonly int _need;
    private readonly bool _deep;
    private readonly bool _shrapnel;
    private readonly double _t0;

    private Vector2 _mouse;
    private bool _finished;

    /// <summary>Draw the current scene into the pixel canvas without a screen (used by the render test).</summary>
    public SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32> RenderScene()
    {
        var now = Now;
        _cv.Clear();
        _texts.Clear();
        switch (_kind)
        {
            case SelfTreatKind.Wrap: DrawWrap(now, (float) (now - _t0)); break;
            case SelfTreatKind.SetBone: DrawBone(now); break;
            case SelfTreatKind.Pull: DrawPull(now, (float) (now - _t0)); break;
            case SelfTreatKind.Pack: DrawPack(now); break;
            default: _scene?.Draw((float) (now - _t0)); break;
        }

        return _cv.Flatten();
    }
    private double _finishAt = double.MaxValue;
    private float _finishRough;

    private float _scale = 1f;
    private Vector2 _offset;

    /// <summary>The minigames in SelfTreatGame.Scenes.cs. Null for the first four, which live in this file.</summary>
    private readonly Scene? _scene;
    /// <summary>Tests play the games on their own clock.</summary>
    private readonly Func<double>? _clock;
    /// <summary>Won: only the short pause before the window closes is left.</summary>
    public bool Finished => _finished;

    public SelfTreatGame(SelfTreatStartMessage msg, Func<double>? clock = null)
    {
        _clock = clock;
        _timing = IoCManager.Resolve<IGameTiming>();
        _clyde = IoCManager.Resolve<IClyde>();
        _kind = msg.Kind;
        _easy = msg.Easy;
        _need = Math.Max(1, msg.Steps);
        _deep = msg.Deep;
        _shrapnel = msg.Prototype?.Contains("Shrapnel", StringComparison.OrdinalIgnoreCase) == true;
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
        _t0 = Now;

        // Wrap.
        _ry = CY - HR - 26f;
        _wrapLim = _easy ? 1900f : 1300f;
        // Bone.
        _boneRest = (Random.Shared.NextDouble() < 0.5 ? -1f : 1f) * (12f + (float) Random.Shared.NextDouble() * 5f);
        _boneOff = _boneRest;
        _boneCur = _boneRest;
        _boneHoldNeed = _easy ? 0.35f : 0.7f;
        _boneTol = _easy ? 6f : 3.5f;
        _boneShake = _easy ? 0.4f : 1.1f;
        // Pull.
        _pullLim = (_easy ? 650f : 420f) * (_deep ? 0.8f : 1f);
        _pullLen = _deep ? 220f : 150f;
        _seed = (float) Random.Shared.NextDouble() * 10f + 1f;
        // Pack.
        _ibLo = _easy ? 0.35f : 0.45f;
        _ibHi = _easy ? 0.85f : 0.75f;

        _scene = MakeScene(this, msg);
        StartStatus = _scene?.FirstStatus ?? _kind switch
        {
            SelfTreatKind.Wrap => Loc.GetString("self-treat-scene-status-loose", ("n", 0)),
            SelfTreatKind.SetBone => Loc.GetString("self-treat-scene-status-misses", ("n", 0)),
            SelfTreatKind.Pull => Loc.GetString("self-treat-scene-status-extra-bleed", ("n", 0)),
            _ => Loc.GetString("self-treat-scene-pack-packed", ("done", 0), ("need", _need)),
        };
    }

    private double Now => _clock?.Invoke() ?? _timing.RealTime.TotalSeconds;

    /// <summary>Free the GPU texture when the window closes.</summary>
    protected override void ExitedTree()
    {
        base.ExitedTree();
        _cv.Dispose();
    }

    #region Input

    private void Fit()
    {
        _scale = MathF.Max(0.01f, MathF.Min(PixelSize.X / SW, PixelSize.Y / SH));
        _offset = (PixelSize - new Vector2(SW, SH) * _scale) / 2f;
    }

    private Vector2 ToScene(Vector2 pixel)
    {
        Fit();
        return (pixel - _offset) / _scale;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || _finished)
            return;
        MouseDown(ToScene(args.RelativePixelPosition));
        args.Handle();
    }

    /// <summary>Mouse pressed at a point in the scene (404 x 176). Public so tests can play.</summary>
    public void MouseDown(Vector2 at)
    {
        if (_finished)
            return;
        _mouse = at;
        switch (_kind)
        {
            case SelfTreatKind.Wrap: WrapDown(); break;
            case SelfTreatKind.SetBone: BoneDown(); break;
            case SelfTreatKind.Pull: PullDown(); break;
            case SelfTreatKind.Pack: PackDown(); break;
            default: _scene?.Down(at); break;
        }
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;
        MouseUp(ToScene(args.RelativePixelPosition));
        args.Handle();
    }

    public void MouseUp(Vector2 at)
    {
        _mouse = at;
        switch (_kind)
        {
            case SelfTreatKind.Wrap: _wrapDrag = false; break;
            case SelfTreatKind.SetBone: BoneUp(); break;
            case SelfTreatKind.Pull: _pullDrag = false; break;
            case SelfTreatKind.Pack: PackUp(); break;
            default: _scene?.Up(); break;
        }
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        MouseTo(ToScene(args.RelativePixelPosition));
    }

    public void MouseTo(Vector2 at)
    {
        _mouse = at;
        if (_finished)
            return;
        switch (_kind)
        {
            case SelfTreatKind.Wrap: WrapMove(); break;
            case SelfTreatKind.SetBone: BoneMove(); break;
            case SelfTreatKind.Pull: PullMove(); break;
            case SelfTreatKind.Pack: PackMove(); break;
            default: _scene?.Move(at); break;
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        Tick(args.DeltaSeconds);
    }

    /// <summary>One frame of game time.</summary>
    public void Tick(float seconds)
    {
        var now = Now;
        if (!_finished)
            Clock?.Invoke((float) (now - _t0));

        if (_finished && now >= _finishAt)
        {
            _finishAt = double.MaxValue;
            Done?.Invoke(_finishRough);
        }

        var dt = Math.Min(0.05f, seconds);
        switch (_kind)
        {
            case SelfTreatKind.Wrap:
                if (now - _wrapLastMove > 0.16)
                    _wrapSpd *= 0.85f;
                break;
            case SelfTreatKind.SetBone: BoneStep(now, dt); break;
            case SelfTreatKind.Pack: PackStep(now, dt); break;
            default: _scene?.Step(dt); break;
        }
    }

    /// <summary>Game won: tell the server after a short pause so the player sees the result.</summary>
    private void Finish(double delay, float rough = 0f)
    {
        if (_finished)
            return;
        _finished = true;
        _finishRough = rough;
        _finishAt = Now + delay;
    }

    #endregion

    #region Wrap: drag the roll DOWN over the front, back UP behind = one strip. Too fast = loose strip.

    private int _hits, _miss, _phase;
    private float _ry, _wrapGrab, _wrapSpd, _wrapLim;
    private bool _wrapDrag, _loose;
    private double _wrapLastMove, _fastSince, _flash;
    private string _flashTxt = string.Empty;
    private readonly List<(double T, float D)> _hist = new();
    private readonly List<(float X, bool Good, double T)> _bands = new();

    private float WrapX(int k) => 202f - (_need - 1) * STEP / 2f + k * STEP;

    private void WrapDown()
    {
        if (_hits >= _need)
            return;
        _wrapDrag = true;
        _wrapGrab = _ry - _mouse.Y;
        _hist.Clear();
    }

    private void WrapMove()
    {
        if (!_wrapDrag || _hits >= _need)
            return;

        const float T = CY - HR, B = CY + HR;
        var now = Now;
        var ny = Math.Clamp(_mouse.Y + _wrapGrab, 8f, 170f);
        var dy = ny - _ry;
        _ry = ny;
        _wrapLastMove = now;

        // Speed over the last quarter second, so one jumpy mouse move doesn't count.
        _hist.Add((now, MathF.Abs(dy)));
        _hist.RemoveAll(h => now - h.T >= 0.25);
        _wrapSpd = _hist.Sum(h => h.D) / MathF.Max(0.03f, (float) (now - _hist[0].T) + 0.016f);

        if (_phase == 0 && ny > T)
            _phase = 1;
        if (_phase == 1)
        {
            if (ny < T - 4f)
            {
                _phase = 0;
                _loose = false;
            }
            else
            {
                if (_wrapSpd > _wrapLim)
                {
                    if (_fastSince == 0)
                        _fastSince = now;
                    // Loose only when too fast for a moment, or a really hard flick.
                    if ((now - _fastSince > 0.09 || _wrapSpd > _wrapLim * 1.8f) && !_loose)
                    {
                        _loose = true;
                        _flash = now;
                        _flashTxt = Loc.GetString("self-treat-scene-wrap-flash-fast");
                    }
                }
                else
                {
                    _fastSince = 0;
                }

                if (ny > B + 6f)
                    _phase = 2;
            }
        }

        if (_phase == 2 && ny < T - 6f)
            WrapStripDone(now);
    }

    private void WrapStripDone(double now)
    {
        var x = WrapX(_hits);
        if (_loose)
        {
            _bands.Add((x, false, now));
            _miss++;
            _flashTxt = Loc.GetString("self-treat-scene-wrap-loose");
            Mistake?.Invoke();
        }
        else
        {
            _bands.Add((x, true, now));
            _hits++;
            _flashTxt = Loc.GetString("self-treat-scene-wrap-tight");
        }

        _flash = now;
        _phase = 0;
        _loose = false;
        Status?.Invoke(Loc.GetString("self-treat-scene-status-loose", ("n", _miss)));
        if (_hits >= _need)
        {
            _wrapDrag = false;
            Finish(0.5);
        }
    }

    #endregion

    #region Set bone: drag the broken half into line and hold it there

    private float _boneOff, _boneCur, _boneRest, _boneHold, _boneHoldNeed, _boneTol, _boneShake, _boneGrabY, _boneGrabOff;
    private bool _boneDrag;
    private double _boneSnap, _boneFlash;

    private void BoneDown()
    {
        if (_boneSnap > 0)
            return;
        _boneDrag = true;
        _boneGrabY = _mouse.Y;
        _boneGrabOff = _boneOff;
    }

    private void BoneMove()
    {
        if (!_boneDrag || _boneSnap > 0)
            return;
        _boneOff = Math.Clamp(_boneGrabOff + (_mouse.Y - _boneGrabY) * 0.45f, -24f, 24f);
    }

    private void BoneUp()
    {
        if (!_boneDrag || _boneSnap > 0)
            return;
        _boneDrag = false;
        // Let go before it clicked in, after moving it: the muscle pulls it back. That hurts.
        if (MathF.Abs(_boneOff - _boneRest) > 3f)
        {
            _miss++;
            _boneFlash = Now;
            Mistake?.Invoke();
            Status?.Invoke(Loc.GetString("self-treat-scene-status-misses", ("n", _miss)));
        }

        _boneHold = 0f;
    }

    private void BoneStep(double now, float dt)
    {
        if (_boneSnap > 0)
            return;
        var el = (float) (now - _t0);
        if (!_boneDrag)
            _boneOff += (_boneRest - _boneOff) * 0.06f;
        _boneCur = _boneOff + _boneShake * MathF.Sin(el * 9f) + _boneShake * 0.6f * MathF.Sin(el * 23f);
        if (_boneDrag && MathF.Abs(_boneCur) < _boneTol)
        {
            _boneHold += dt;
            if (_boneHold >= _boneHoldNeed)
            {
                _boneSnap = now;
                _boneOff = 0f;
                _boneCur = 0f;
                _boneDrag = false;
                Finish(0.7);
            }
        }
        else
        {
            _boneHold = MathF.Max(0f, _boneHold - dt * 2f);
        }
    }

    #endregion

    #region Pull: grab it and drag up as fast as you like. Fast = extra bleeding.

    private float _pullF, _pullRip, _pullLim, _pullLen, _pullSpd, _pullLastY, _seed;
    private bool _pullDrag;
    private double _pullTear, _pullOut;

    private void PullDown()
    {
        if (_pullOut > 0)
            return;
        _pullDrag = true;
        _pullLastY = _mouse.Y;
        _hist.Clear();
        _pullSpd = 0f;
    }

    private void PullMove()
    {
        if (!_pullDrag || _pullOut > 0)
            return;
        var now = Now;
        var dy = _pullLastY - _mouse.Y;
        _pullLastY = _mouse.Y;
        if (dy <= 0f)
            return;

        _hist.Add((now, dy));
        _hist.RemoveAll(h => now - h.T >= 0.2);
        _pullSpd = _hist.Sum(h => h.D) / MathF.Max(0.08f, (float) (now - _hist[0].T) + 0.016f);
        if (_pullSpd > _pullLim)
        {
            _pullTear = now;
            _pullRip = MathF.Min(1f, _pullRip + dy / _pullLen * MathF.Min(2f, _pullSpd / _pullLim));
            Status?.Invoke(Loc.GetString("self-treat-scene-status-extra-bleed", ("n", (int) MathF.Round(_pullRip * 100f))));
        }

        _pullF = MathF.Min(1f, _pullF + dy / _pullLen);
        if (_pullF >= 1f)
        {
            _pullOut = now;
            _pullDrag = false;
            Finish(1.2, RipToRough(_pullRip));
        }
    }

    /// <summary>The mock-up's rip (over 0.15 = extra bleeding, over 0.5 = heavy) mapped onto the server's bands (0.34 / 0.7).</summary>
    public static float RipToRough(float rip) =>
        rip <= 0.15f ? rip / 0.15f * 0.3f
        : rip <= 0.5f ? 0.34f + (rip - 0.15f) / 0.35f * 0.35f
        : MathF.Min(1f, 0.7f + (rip - 0.5f) * 0.6f);

    #endregion

    #region Pack: drag gauze from the roll into the wound, then hold pressure in the green

    private static readonly Vector2 Wnd = new(214f, 96f);
    private const float WndRx = 30f, WndRy = 16f;
    private static readonly Vector2 Roll = new(58f, 92f);
    private int _packs;
    private bool _ibCarry, _ibPressing, _ibDone;
    private float _ibPress, _ibPressY, _ibEff, _ibBleed = 1f, _ibLo, _ibHi;
    private double _nextHurt;

    private bool PressPhase => _packs >= _need;

    private static bool InWound(Vector2 p, float k) =>
        MathF.Pow((p.X - Wnd.X) / (WndRx * k), 2) + MathF.Pow((p.Y - Wnd.Y) / (WndRy * k), 2) < 1f;

    private void PackDown()
    {
        if (_ibDone)
            return;
        if (!PressPhase)
        {
            if (Vector2.Distance(_mouse, Roll) < 34f)
                _ibCarry = true;
        }
        else if (InWound(_mouse, 2.2f))
        {
            _ibPressing = true;
            _ibPressY = _mouse.Y;
            _ibPress = 0.12f;
        }
    }

    private void PackMove()
    {
        if (_ibPressing)
            _ibPress = Math.Clamp(0.12f + (_mouse.Y - _ibPressY) / 60f, 0f, 1.2f);
    }

    private void PackUp()
    {
        var now = Now;
        if (_ibCarry)
        {
            _ibCarry = false;
            if (InWound(_mouse, 1.3f))
            {
                _packs++;
                _flash = now;
                _flashTxt = Loc.GetString(PressPhase ? "self-treat-scene-pack-now-press" : "self-treat-scene-pack-packed",
                    ("done", _packs), ("need", _need));
                Status?.Invoke(Loc.GetString("self-treat-scene-pack-packed", ("done", _packs), ("need", _need)));
            }
            else
            {
                _flash = now;
                _flashTxt = Loc.GetString("self-treat-scene-pack-missed");
            }
        }

        _ibPressing = false;
        _ibPress = 0f;
    }

    private void PackStep(double now, float dt)
    {
        if (_ibDone)
            return;
        var t = (float) (now - _t0);
        // Hands wobble a little: keep correcting.
        _ibEff = _ibPressing ? MathF.Max(0f, _ibPress + 0.06f * MathF.Sin(t * 2.3f) + 0.035f * MathF.Sin(t * 5.7f)) : 0f;
        if (!PressPhase)
            return;

        if (_ibEff > _ibHi)
        {
            _ibBleed = MathF.Max(0f, _ibBleed - dt * 0.03f);
            if (now >= _nextHurt)
            {
                _nextHurt = now + 1.0; // at most one mess-up a second
                Mistake?.Invoke();
            }
        }
        else if (_ibEff >= _ibLo)
        {
            _ibBleed = MathF.Max(0f, _ibBleed - dt * (_easy ? 0.15f : 0.11f));
        }
        else
        {
            _ibBleed = MathF.Min(1f, _ibBleed + dt * 0.05f);
        }

        Status?.Invoke(Loc.GetString("self-treat-scene-status-bleeding", ("n", (int) MathF.Round(_ibBleed * 100f))));
        if (_ibBleed <= 0f)
        {
            _ibDone = true;
            _ibPressing = false;
            Finish(0.8);
        }
    }

    #endregion

    #region Drawing

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        Fit();
        var now = Now;
        var el = (float) (now - _t0);

        _cv.Clear();
        _texts.Clear();
        switch (_kind)
        {
            case SelfTreatKind.Wrap: DrawWrap(now, el); break;
            case SelfTreatKind.SetBone: DrawBone(now); break;
            case SelfTreatKind.Pull: DrawPull(now, el); break;
            case SelfTreatKind.Pack: DrawPack(now); break;
            default: _scene?.Draw(el); break;
        }

        var scene = UIBox2.FromDimensions(_offset, new Vector2(SW, SH) * _scale);
        handle.DrawRect(scene, BioMonitorColors.Header);
        var tex = _cv.Upload(_clyde);
        handle.DrawTextureRect(tex, UIBox2.FromDimensions(_offset, new Vector2(_cv.W, _cv.H) * PXF * _scale));
        handle.DrawRect(scene, BioMonitorColors.Border, false);

        // Text stays sharp, drawn over the pixels with a dark shadow.
        var font = BioMonitorColors.Font;
        foreach (var (text, x, y, size, color, center) in _texts)
        {
            var scale = size / 12f * _scale;
            var w = center ? handle.GetDimensions(font, text, scale).X : 0f;
            var pos = _offset + new Vector2(x, y - size * 0.95f) * _scale - new Vector2(w / 2f, 0f);
            handle.DrawString(font, pos + new Vector2(1, 1), text, scale, Color.Black.WithAlpha(0.75f));
            handle.DrawString(font, pos, text, scale, color);
        }
    }

    private void Text(string text, float x, float y, float size, Color color, bool center = false) =>
        _texts.Add((text, x, y, size, color, center));

    private static float Mod(float a, float b) => (a % b + b) % b;

    #region Shared pieces

    private void Limb(float x0, float x1, float cy, float hr, PixelCanvas? on = null)
    {
        var cv = on ?? _cv;
        cv.RoundRect(x0, cy - hr, x1 - x0, hr * 2f, hr,
            PixelCanvas.VGrad(cy - hr, cy + hr, (0f, Skin[1]), (0.28f, Skin[0]), (0.7f, Skin[2]), (1f, Skin[3])));
        cv.RoundRectStroke(x0, cy - hr, x1 - x0, hr * 2f, hr, 1.2f, Color.FromHex("#5b3a2a"));
        // Skin creases.
        cv.Alpha = 0.18f;
        for (var i = 0; i < 14; i++)
        {
            var x = x0 + 20f + i * 26f;
            // Never past the end of the limb.
            if (on != null && x > x1 - hr)
                break;
            cv.Line(x, cy - hr + 6f, x + 6f, cy - hr + 9f, 1.2f, Color.FromHex("#5b3a2a"));
        }

        cv.Alpha = 1f;
    }

    private static Vector2 Rot(float x, float y, float a) =>
        new(x * MathF.Cos(a) - y * MathF.Sin(a), x * MathF.Sin(a) + y * MathF.Cos(a));

    private void Cut(float cx, float cy, float len, float ang)
    {
        _cv.Ellipse(cx, cy, len + 5f, 7f, ang, Color.FromHex("#c9705f"));
        _cv.Ellipse(cx, cy, len, 4f, ang, Color.FromHex("#5e0b0b"));
        var o = Rot(-2f, -1f, ang);
        _cv.Ellipse(cx + o.X, cy + o.Y, len - 6f, 1.8f, ang, Color.FromHex("#b3201c"));
        var h = Rot(-len / 3f, -2f, ang);
        _cv.Ellipse(cx + h.X, cy + h.Y, 4f, 1f, ang, PixelCanvas.Hex("#ff8a7a", 0.53f));
    }

    private void Drip(float x, float y, float el, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var k = Mod(el * 1.1f + i * 0.37f, 1f);
            _cv.Ellipse(x + i * 7f, y + k * 42f, 2.6f, 3.6f + k * 2f, 0f, new Color(160 / 255f, 15 / 255f, 15 / 255f, 0.95f * (1f - k)));
        }
    }

    private static List<Vector2> BandPath(float x, bool sag)
    {
        const float T = CY - HR, B = CY + HR;
        var pts = new List<Vector2> { new(x - 10f, T - 2f), new(x + 20f, T - 2f) };
        if (sag)
        {
            var start = new Vector2(x + 8f, B + 2f);
            pts.Add(start);
            pts.AddRange(PixelCanvas.Bezier(start, new Vector2(x + 2f, B + 26f), new Vector2(x - 14f, B + 30f), new Vector2(x - 22f, B + 2f)));
        }
        else
        {
            pts.Add(new Vector2(x + 4f, B + 2f));
            pts.Add(new Vector2(x - 26f, B + 2f));
        }

        return pts;
    }

    private void Bandage(float x, bool sag, float alpha, bool stain)
    {
        var pts = BandPath(x, sag);
        var grad = PixelCanvas.VGrad(CY - HR, CY + HR + (sag ? 28f : 0f),
            (0f, Color.FromHex("#d8d2c2")), (0.3f, Color.FromHex("#f7f3ea")), (0.75f, Color.FromHex("#ddd6c4")), (1f, Color.FromHex("#b9b19c")));
        var weave = Color.FromHex("#6d6656");
        var blood = PixelCanvas.RGrad(202f, CY, 2f, 22f,
            (0f, new Color(150 / 255f, 10 / 255f, 10 / 255f, 0.75f)), (0.6f, new Color(170 / 255f, 30 / 255f, 25 / 255f, 0.35f)),
            (1f, new Color(170 / 255f, 30 / 255f, 25 / 255f, 0f)));
        _cv.Alpha = alpha;
        _cv.Poly(pts, (px, py) =>
        {
            var c = grad(px, py);
            // Gauze weave.
            if (Mod(px + py * 60f / 176f, 5f) < 1f || Mod(py + px * 14f / 404f, 5f) < 1f)
                c = PixelCanvas.Lerp(c, weave, 0.16f);
            if (stain)
            {
                var s = blood(px, py);
                c = PixelCanvas.Lerp(c, s.WithAlpha(1f), s.A);
            }

            return c;
        });
        _cv.PolyStroke(pts, sag ? 1.6f : 1f, Color.FromHex(sag ? "#c0392b" : "#9c947f"));
        _cv.Alpha = 1f;
    }

    private void RollAt(float x, float y)
    {
        _cv.RoundRect(x - 11f, y - 15f, 22f, 30f, 4f,
            PixelCanvas.HGrad(x - 11f, x + 11f, (0f, Color.FromHex("#cfc8b6")), (0.4f, Color.FromHex("#fbf8f0")), (1f, Color.FromHex("#bdb5a2"))));
        _cv.RoundRectStroke(x - 11f, y - 15f, 22f, 30f, 4f, 1.2f, Color.FromHex("#8f8775"));
        _cv.Ellipse(x + 11f, y, 4f, 15f, 0f, Color.FromHex("#e9e3d4"));
        _cv.EllipseArc(x + 11f, y, 4f, 15f, 1.2f, Color.FromHex("#8f8775"));
        for (var r = 3f; r < 14f; r += 3.5f)
            _cv.EllipseArc(x + 11f, y, 1.1f * r / 3.5f, r, 1f, Color.FromHex("#a8a08c"), -MathF.PI / 2f, MathF.PI / 2f);
    }

    // The game's hand-slot icon shape (Interface/Default/Slots/hand_r) in skin colour, one sprite pixel per screen pixel block.
    private static readonly string[] HandRows =
    {
        ".................OOOOOOOOOO...", "................OSSSSSSSSSSO..", ".............OOOOSSSSSSSSSSOO.", "............OHHHSSSSSSSSSSSSSO",
        ".........OOOOSSSSSSSSSSSSSSSSO", "........OHHHHSSSSSSSSSSSSSSSSO", ".......OOSSSSSSSSSSSSSSSSSSSSO", "......OHHSSSSSSSSSSSSSSSSSSSSO",
        ".....OOSSSSSSSSSSSSSSSSSSSSSSO", "....OHHSSSSSSSSSSSSSSSSSSSSSSO", "...OOSSSSSSSSSSSSSSSSSSSSSSSSO", "..OHHSSSSSSSSSSSSSSSSSSSSSSSSO",
        ".OOSSSSSSSSSSSSSSSSSSSSSSSSSSO", "OHHSSSSSSSSSSSSSSSSSSSSSSSSMMO", "OSSSSSSSSSSSSSSSSSSSSSSSSSSMMO", "OMMSSSSSSSSSSSSSSSSSSSSSSSSOO.",
        "OMMSSSSSSSSSSSSSSSSSSSSSSSSO..", ".OOSSSSSSSSSSSSSSMMSSSSSSSSO..", "..OSSSSSSSSSSSSSSMMSSSSSSSSO..", "..OMMSSSSSSSSSSMMOOSSSSSSSSO..",
        "..OMMSSSSSSSSSSMMOOSSSSSSSSO..", "...OOMMMMSSSSSSOO.OMMSSSSSSO..", "....OMMMMSSSSSSO..OMMSSSSSSO..", ".....OOOOMMMMMMO...OOMMMMMMO..",
        "........OMMMMMMO....OMMMMMMO..", ".........OOOOOO......OOOOOO...",
    };

    private static readonly Color HandO = Color.FromHex("#2a1e18"), HandS = Color.FromHex("#d39a74"),
        HandH = Color.FromHex("#ebbf9c"), HandM = Color.FromHex("#b07a58");

    private void Hand(float sceneX, float sceneY)
    {
        var lx = (int) MathF.Round(sceneX / PXF);
        var ly = (int) MathF.Round(sceneY / PXF);
        for (var y = 0; y < HandRows.Length; y++)
        for (var x = 0; x < HandRows[y].Length; x++)
        {
            switch (HandRows[y][x])
            {
                case 'O': _cv.Pixel(lx + x, ly + y, HandO); break;
                case 'S': _cv.Pixel(lx + x, ly + y, HandS); break;
                case 'H': _cv.Pixel(lx + x, ly + y, HandH); break;
                case 'M': _cv.Pixel(lx + x, ly + y, HandM); break;
            }
        }
    }

    private static Func<float, float, bool> Dashes(float on, float period, bool vertical) =>
        (x, y) => Mod(vertical ? y : x + y, period) < on;

    #endregion

    private void DrawWrap(double now, float el)
    {
        const float T = CY - HR, B = CY + HR;
        var done = _hits >= _need;
        var cx = WrapX(Math.Min(_hits, _need - 1));
        var f = Math.Clamp((_ry - T) / (B - T), 0f, 1f);
        // Front pass slants down the strip; back pass travels behind toward the next strip.
        var behind = _phase == 2;
        var rx = behind ? cx - 11f + (16f + STEP) * (1f - f) : cx + 5f - 16f * f;
        var ry = _ry;

        if (!done && behind)
        {
            // Roll and tail behind the arm: drawn first so the arm covers them.
            _cv.Alpha = 0.75f;
            _cv.Line(cx - 11f, B, rx, ry, 11f, Color.FromHex("#cfc8b6"));
            _cv.Alpha = 1f;
            RollAt(rx, ry);
        }

        Limb(12f, 392f, CY, HR);
        Cut(202f, CY, 24f, -0.35f);
        var tight = _bands.Where(b => b.Good).ToList();
        if (tight.Count < _need)
            Drip(198f, CY + 10f, el, tight.Count > 0 ? 1 : 2);
        foreach (var b in tight)
            Bandage(b.X, false, 1f, MathF.Abs(b.X - 202f) < 30f);

        if (!done)
        {
            // Ghost of where this strip goes.
            _cv.Alpha = 0.7f;
            _cv.PolyStroke(BandPath(cx, false), 1.2f, Dim, Dashes(4f, 8f, false));
            _cv.Alpha = 1f;
            // The strip being laid down the front.
            if (_phase >= 1)
            {
                var clipY = _phase == 2 ? SH : T - 2f + (HR * 2f + 4f) * f;
                _cv.Clip = (_, y) => y < clipY;
                Bandage(cx, false, _loose ? 0.55f : 0.92f, false);
                _cv.Clip = null;
            }
        }

        foreach (var b in _bands)
        {
            if (b.Good)
                continue;
            var age = (float) (now - b.T);
            if (age < 1.4f)
                Bandage(b.X, true, MathF.Max(0f, 1f - age / 1.4f), false);
        }

        if (!done && !behind)
        {
            _cv.Line(cx + 5f, T, rx, ry, 10f, Color.FromHex("#efe9db"));
            RollAt(rx, ry);
            if (_wrapDrag)
            {
                _cv.Alpha = 0.85f;
                _cv.Ellipse(rx + 16f, ry, 10.2f, 14.2f, 0f, Color.FromHex("#7a4c35"));
                _cv.Ellipse(rx + 16f, ry, 9f, 13f, 0f, Skin[1]);
                _cv.Alpha = 1f;
            }
        }

        // Direction arrow next to the strip.
        if (!done)
        {
            var ax = cx + 46f;
            var up = behind;
            var col = up ? Dim : Ok;
            var y0 = up ? B + 14f : T - 14f;
            var y1 = up ? T - 14f : B + 14f;
            _cv.Line(ax, y0, ax, y1, 3f, col, up ? Dashes(5f, 9f, true) : null);
            _cv.Poly(new List<Vector2> { new(ax, y1 + (up ? -6f : 6f)), new(ax - 7f, y1), new(ax + 7f, y1) }, col);
        }

        // Speed bar while laying the strip.
        if (!done && _phase == 1)
        {
            var r = MathF.Min(1f, _wrapSpd / _wrapLim);
            _cv.Rect(14f, 162f, 110f, 8f, Color.Black.WithAlpha(0.4f));
            _cv.Rect(14f, 162f, 110f * r, 8f, r > 0.8f ? Color.FromHex("#dd3333") : Color.FromHex("#44cc44"));
            Text(Loc.GetString("self-treat-scene-speed"), 14f, 159f, 10f, Dim);
        }

        string msg;
        var c = Dim;
        if (done)
        {
            msg = Loc.GetString("self-treat-scene-wrap-done");
            c = Ok;
        }
        else if (now - _flash < 0.9)
        {
            msg = _flashTxt;
            c = _flashTxt == Loc.GetString("self-treat-scene-wrap-tight") ? Ok : Crit;
        }
        else if (!_wrapDrag && _phase == 0)
        {
            msg = Loc.GetString("self-treat-scene-wrap-grab");
        }
        else if (_phase <= 1)
        {
            msg = Loc.GetString(_loose ? "self-treat-scene-wrap-too-fast" : "self-treat-scene-wrap-front");
            c = _loose ? Crit : Ok;
        }
        else
        {
            msg = Loc.GetString("self-treat-scene-wrap-back");
            c = Ok;
        }

        Text(msg, 202f, 16f, 13f, c, true);
    }

    private void DrawBone(double now)
    {
        var off = _boneSnap > 0 ? 0f : _boneCur;
        var ok = _boneSnap <= 0 && MathF.Abs(off) < _boneTol;
        var xray = Color.FromHex("#5d8aa0");

        // X-ray: dark limb, glowing bone.
        _cv.RoundRect(12f, CY - 34f, 380f, 68f, 34f, Color.FromHex("#0d1a22"));
        _cv.Alpha = 0.6f;
        _cv.RoundRectStroke(12f, CY - 34f, 380f, 68f, 34f, 1f, xray);
        _cv.Alpha = 1f;

        Bone(34f, 206f, 0f, -1);
        Bone(206f, 370f, off, 1);

        // Alignment guide.
        _cv.Alpha = 0.8f;
        _cv.Line(206f, CY - 40f, 206f, CY + 40f, 1f, ok || _boneSnap > 0 ? Ok : xray, Dashes(4f, 8f, true));
        _cv.Alpha = 1f;

        // Hand on the broken half + hold ring.
        if (_boneSnap <= 0)
        {
            var hy = CY + off * 1.6f;
            _cv.Alpha = _boneDrag ? 0.9f : 0.45f;
            _cv.Ellipse(300f, hy - 30f, 22f, 11f, 0f, Skin[1]);
            _cv.Ellipse(300f, hy + 30f, 22f, 11f, 0f, Skin[1]);
            _cv.Alpha = 1f;
            if (_boneHold > 0f)
                _cv.EllipseArc(206f, CY, 30f, 30f, 4f, Ok, -MathF.PI / 2f, -MathF.PI / 2f + MathF.Tau * MathF.Min(1f, _boneHold / _boneHoldNeed));
        }

        if (_boneSnap > 0)
        {
            Text(Loc.GetString("self-treat-scene-bone-snap"), 202f, 16f, 13f, Ok, true);
        }
        else if (now - _boneFlash < 0.5)
        {
            Text(Loc.GetString("self-treat-scene-bone-ow"), 202f, 16f, 13f, Crit, true);
            _cv.Rect(0f, 0f, SW, SH, new Color(220 / 255f, 40 / 255f, 40 / 255f, 0.18f));
        }
        else if (ok && _boneDrag)
        {
            Text(Loc.GetString("self-treat-scene-bone-lined"), 202f, 16f, 13f, Ok, true);
        }
        else if (_boneDrag)
        {
            Text(Loc.GetString(off < 0f ? "self-treat-scene-bone-down" : "self-treat-scene-bone-up"), 202f, 16f, 13f, xray, true);
        }
        else
        {
            Text(Loc.GetString("self-treat-scene-bone-grab"), 202f, 16f, 13f, xray, true);
        }
    }

    private static float BoneY(float y) => CY + (y - CY) * 1.6f;

    /// <summary>One half of the bone, squashed 1.6x tall around the limb centre like the mock-up.</summary>
    private void Bone(float x0, float x1, float dy, int dir)
    {
        var grad = PixelCanvas.VGrad(BoneY(CY - 9f + dy), BoneY(CY + 9f + dy),
            (0f, Color.FromHex("#cfe6f2")), (0.5f, Color.White), (1f, Color.FromHex("#9fbccc")));
        var knob = dir < 0 ? x0 + 8f : x1 - 8f;
        var shaft = dir < 0
            ? new List<Vector2> { new(x0 + 8f, BoneY(CY - 8f + dy)), new(x1, BoneY(CY - 7f + dy)), new(x1 - 6f, BoneY(CY + 1f + dy)), new(x1 + 3f, BoneY(CY + 8f + dy)), new(x0 + 8f, BoneY(CY + 8f + dy)) }
            : new List<Vector2> { new(x0 + 2f, BoneY(CY - 7f + dy)), new(x1 - 8f, BoneY(CY - 8f + dy)), new(x1 - 8f, BoneY(CY + 8f + dy)), new(x0 + 5f, BoneY(CY + 8f + dy)), new(x0 - 4f, BoneY(CY + 1f + dy)) };

        // Soft glow first.
        var glow = Color.FromHex("#bfe8ff");
        _cv.Alpha = 0.25f;
        _cv.Ellipse(knob, BoneY(CY - 6f + dy), 15f, 9f * 1.6f + 3f, 0f, glow);
        _cv.Ellipse(knob, BoneY(CY + 6f + dy), 15f, 9f * 1.6f + 3f, 0f, glow);
        _cv.PolyStroke(shaft, 6f, glow);
        _cv.Alpha = 1f;

        _cv.Ellipse(knob, BoneY(CY - 6f + dy), 12f, 9f * 1.6f, 0f, grad);
        _cv.Ellipse(knob, BoneY(CY + 6f + dy), 12f, 9f * 1.6f, 0f, grad);
        _cv.Poly(shaft, grad);
    }

    private void DrawPull(double now, float el)
    {
        const float HX = 202f, HY = 110f;
        var f = _pullF;
        var (len, width) = _shrapnel ? (22f, 9f) : _deep ? (19f, 4.8f) : (11f, 5f);
        var s = MathF.Min(4.6f, 90f / len);
        var hr = MathF.Max(7f, width * s * 0.6f) + 2f;

        // Close-up of skin.
        _cv.RoundRect(4f, 8f, 396f, 164f, 18f, PixelCanvas.RGrad(202f, 96f, 10f, 230f, (0f, Skin[0]), (0.75f, Skin[0]), (1f, Skin[1])));

        // Flat entry wound: faint bruise, thin torn rim, dark sunken hole.
        _cv.Ellipse(HX, HY, hr * 4f, hr * 2.6f, 0f,
            PixelCanvas.RGrad(HX, HY, hr, hr * 4f, (0f, new Color(110 / 255f, 30 / 255f, 40 / 255f, 0.22f)), (1f, new Color(110 / 255f, 30 / 255f, 40 / 255f, 0f))));

        var hole = Hole(HX, HY, hr, 0f);
        _cv.Poly(Hole(HX, HY, hr, 3f), Color.FromHex("#9a3a2c"));
        _cv.Poly(hole, PixelCanvas.VGrad(HY - hr * 0.62f, HY + hr * 0.62f,
            (0f, Color.FromHex("#120202")), (0.7f, Color.FromHex("#3a0707")), (1f, Color.FromHex("#6a1410"))));
        _cv.Ellipse(HX + hr * 0.4f, HY + hr * 0.9f, hr * 0.5f, hr * 0.25f, 0.3f, new Color(150 / 255f, 15 / 255f, 10 / 255f, 0.55f));

        // The round, base first, hidden under the skin until it clears the hole.
        var L = len * s;
        var by = HY + L / 2f - 5f - f * (L + 8f);
        _cv.Clip = (_, y) => y < HY;
        DrawRound(HX, by, s, width);
        _cv.Clip = (x, y) => PixelCanvas.InPoly(x, y, hole);
        _cv.Alpha = 0.5f;
        DrawRound(HX, by, s, width);
        _cv.Alpha = 1f;
        _cv.Clip = null;

        if (f < 1f)
            Drip(HX + hr, HY + 4f, el, 1);
        if (_pullTear > 0 && now - _pullTear < 0.5)
            _cv.Rect(0f, 0f, SW, SH, new Color(220 / 255f, 30 / 255f, 30 / 255f, 0.22f));

        var gy = by - L / 2f + 4f;
        if (_deep)
            Hemostat(HX, gy + 8f, width * s / 2f);
        else
            Hand(HX - 17.5f * PXF, gy + 14f - 25f * PXF);

        string msg;
        if (f >= 1f)
            msg = Loc.GetString("self-treat-scene-pull-out");
        else if (_pullTear > 0 && now - _pullTear < 0.4)
            msg = Loc.GetString("self-treat-scene-pull-ripping");
        else if (!_pullDrag)
            msg = Loc.GetString("self-treat-scene-pull-grab");
        else if (_pullSpd > _pullLim * 0.8f)
            msg = Loc.GetString("self-treat-scene-pull-rough");
        else
            msg = Loc.GetString("self-treat-scene-pull-easy");
        Text(msg, 14f, 26f, 13f, Ink);

        if (f < 1f && _pullDrag)
        {
            var r = MathF.Min(1f, _pullSpd / _pullLim);
            _cv.Rect(14f, 150f, 120f, 8f, Color.Black.WithAlpha(0.4f));
            _cv.Rect(14f, 150f, 120f * r, 8f, _pullSpd > _pullLim * 0.8f ? Color.FromHex("#dd3333") : Color.FromHex("#44cc44"));
            Text(Loc.GetString("self-treat-scene-pull-speed"), 14f, 147f, 10f, Ink);
        }
    }

    private List<Vector2> Hole(float hx, float hy, float hr, float pad)
    {
        var pts = new List<Vector2>();
        for (var k = 0; k < 14; k++)
        {
            var a = k / 14f * MathF.Tau;
            var rr = (hr + pad) * (1f + 0.16f * MathF.Sin(k * 2.7f + _seed));
            pts.Add(new Vector2(hx + MathF.Cos(a) * rr, hy + MathF.Sin(a) * rr * 0.62f));
        }

        return pts;
    }

    private static readonly Color[] Copper =
        { Color.FromHex("#5a3214"), Color.FromHex("#a8683a"), Color.FromHex("#e6ae7c"), Color.FromHex("#b8743f"), Color.FromHex("#4a2810") };
    private static readonly Color[] Lead =
        { Color.FromHex("#35383b"), Color.FromHex("#7d8286"), Color.FromHex("#b9bdc1"), Color.FromHex("#8b9094"), Color.FromHex("#2c2f31") };

    private static Func<float, float, Color> Metal(Color[] cols, float cx, float w) =>
        PixelCanvas.HGrad(cx - w, cx + w, (0f, cols[0]), (0.28f, cols[1]), (0.45f, cols[2]), (0.7f, cols[3]), (1f, cols[4]));

    /// <summary>The bullet or shrapnel, side on, base at the top and nose at the bottom.</summary>
    private void DrawRound(float cx, float cy, float s, float width)
    {
        var outline = Color.FromHex("#140c06").WithAlpha(0.8f);

        if (_shrapnel)
        {
            var pts = new List<Vector2> { new(-9, 4), new(-2, -11), new(8, -4), new(5, 9), new(-4, 11) }
                .Select(p => new Vector2(cx + p.X * s, cy + p.Y * s)).ToList();
            _cv.Poly(pts, Color.FromHex("#6f6a62"));
            _cv.PolyStroke(pts, 0.6f * s, Color.FromHex("#3c3934"));
            return;
        }

        var hw = width / 2f * s;
        var L = (_deep ? 19f : 11f) * s;
        var top = cy - L / 2f;
        var nose = cy + L / 2f;

        if (_deep)
        {
            // Rifle round: copper jacket, straight shank, ogive nose with the tip blunted.
            var sh = top + L * 0.52f;
            var tipCut = 1f - 0.16f * 0.2f / 0.7f;
            var right = new List<Vector2>();
            var left = new List<Vector2>();
            const int n = 26;
            for (var k = 0; k <= n; k++)
            {
                var y = top + (nose - top) * k / n * tipCut;
                var t = y < sh ? 0f : (y - sh) / (nose - sh);
                var w = t <= 0f ? hw : hw * MathF.Pow(MathF.Max(0f, 1f - t * t), 0.62f);
                right.Add(new Vector2(cx + w, y));
                left.Add(new Vector2(cx - w, y));
            }

            var yb = right[^1].Y;
            right.Add(new Vector2(cx + (right[^1].X - cx) * 0.6f, yb + 0.5f * s));
            left.Add(new Vector2(cx + (left[^1].X - cx) * 0.6f, yb + 0.5f * s));
            left.Reverse();
            var body = right.Concat(left).ToList();
            _cv.Poly(body, Metal(Copper, cx, hw));
            _cv.PolyStroke(body, 0.35f * s, outline);
            // Cannelure.
            _cv.Line(cx - hw, top + L * 0.2f, cx + hw, top + L * 0.2f, 0.4f * s, Color.FromHex("#32190a").WithAlpha(0.55f));
            return;
        }

        // Pistol hollow point: the front opens into a mushroom, jacket petals fold back.
        const float d = 0.5f;
        var shank = top + L * (0.6f - 0.15f * d);
        var wide = hw * (1f + 1.35f * d);
        var capH = L * (0.3f - 0.12f * d);
        var y0 = shank - capH * 0.15f;
        var rim = shank + capH * 0.55f;
        var face = shank + capH;

        var shankPts = new List<Vector2>
        {
            new(cx - hw, top + 0.4f * s), new(cx - hw + 0.4f * s, top), new(cx + hw - 0.4f * s, top),
            new(cx + hw, top + 0.4f * s), new(cx + hw, y0 + 0.5f * s), new(cx - hw, y0 + 0.5f * s),
        };
        _cv.Poly(shankPts, Metal(Copper, cx, hw));
        _cv.PolyStroke(shankPts, 0.35f * s, outline);

        // Lead face (the squashed core) peeking under the cap.
        var leadFace = new List<Vector2> { new(cx - wide * 0.8f, rim) };
        for (var k = 0; k <= 10; k++)
        {
            var u = k / 10f;
            leadFace.Add(new Vector2(cx - wide * 0.8f + u * wide * 1.6f, face + MathF.Sin(u * MathF.PI) * capH * 0.12f));
        }

        leadFace.Add(new Vector2(cx + wide * 0.8f, rim));
        _cv.Poly(leadFace, Metal(Lead, cx, wide));
        _cv.PolyStroke(leadFace, 0.35f * s, outline);

        // Copper cap: flares out from the shank, ragged rim where the petals tore.
        var cap = new List<Vector2> { new(cx + hw, y0) };
        const int petals = 7;
        for (var k = 0; k <= petals * 2; k++)
        {
            var u = k / (float) (petals * 2);
            var x = wide - u * 2f * wide;
            var dip = k % 2 == 1 ? capH * 0.22f * d : 0f;
            cap.Add(new Vector2(cx + x, rim + dip));
        }

        cap.Add(new Vector2(cx - hw, y0));
        _cv.Poly(cap, Metal(Copper, cx, wide));
        _cv.PolyStroke(cap, 0.35f * s, outline);
    }

    /// <summary>Hemostat coming in from the upper right, jaw tips clamped on the round.</summary>
    private void Hemostat(float ox, float oy, float hwp)
    {
        const float ang = -1.05f;
        List<Vector2> P(params (float X, float Y)[] pts) => pts.Select(p => new Vector2(ox, oy) + Rot(p.X, p.Y, ang)).ToList();

        var edge = Color.FromHex("#4d555b");
        var light = Color.FromHex("#eef2f5");
        var dark = Color.FromHex("#6f7880");
        var pieces = new[]
        {
            P((-2, -hwp - 1), (60, -4), (60, 0), (-2, -hwp + 2)),   // upper jaw
            P((-2, hwp + 1), (60, 4), (60, 0), (-2, hwp - 2)),      // lower jaw
            P((58, -5), (70, -5), (70, 5), (58, 5)),                // box lock
            P((70, -4), (150, -14), (150, -10), (70, 0)),
            P((70, 4), (150, 14), (150, 10), (70, 0)),
        };
        foreach (var piece in pieces)
        {
            _cv.Poly(piece, (_, y) => PixelCanvas.Lerp(light, dark, Math.Clamp((y - oy + 60f) / 120f, 0f, 1f)));
            _cv.PolyStroke(piece, 0.8f, edge);
        }

        var ringA = new Vector2(ox, oy) + Rot(160f, -16f, ang);
        var ringB = new Vector2(ox, oy) + Rot(160f, 16f, ang);
        _cv.EllipseArc(ringA.X, ringA.Y, 9f, 9f, 3f, Color.FromHex("#7d868d"));
        _cv.EllipseArc(ringB.X, ringB.Y, 9f, 9f, 3f, Color.FromHex("#7d868d"));
    }

    private void DrawPack(double now)
    {
        var pr = PressPhase;
        var pulse = 0.5f + 0.5f * MathF.Sin((float) now * MathF.Tau * 1.3f);

        // Belly skin and bruising.
        _cv.RoundRect(2f, 4f, 400f, 168f, 16f, Skin[0]);
        _cv.Rect(2f, 150f, 400f, 22f, Skin[1]);
        _cv.Ellipse(Wnd.X, Wnd.Y + 4f, WndRx * 2.6f, WndRy * 2.8f, 0f, new Color(90 / 255f, 40 / 255f, 80 / 255f, 0.25f));
        _cv.Ellipse(300f, 120f, 5f, 4f, 0f, Skin[2]);

        // The wound hole and blood welling out.
        var ooze = _ibBleed * (1f - MathF.Min(1f, _packs / (float) _need) * 0.6f) * (pr && _ibEff >= _ibLo ? 0.3f : 1f);
        _cv.Ellipse(Wnd.X, Wnd.Y, WndRx + 4f, WndRy + 4f, 0f, Color.FromHex("#8a1a14"));
        _cv.Ellipse(Wnd.X, Wnd.Y, WndRx, WndRy, 0f, Color.FromHex("#240404"));
        if (ooze > 0.05f)
        {
            var blood = new Color(140 / 255f, 12 / 255f, 10 / 255f, 0.5f + 0.4f * ooze);
            _cv.Ellipse(Wnd.X - 4f, Wnd.Y + WndRy + 6f + ooze * 8f, 10f + ooze * 16f + pulse * 3f * ooze, 5f + ooze * 5f, 0f, blood);
            _cv.Rect(Wnd.X - 6f, Wnd.Y + WndRy, 6f, 8f + ooze * 10f, blood);
        }

        // Gauze packed in, soaking red.
        for (var i = 0; i < _packs; i++)
        {
            var ox = (i - 1) * 9f;
            var oy = -i * 3f;
            _cv.Ellipse(Wnd.X + ox, Wnd.Y + oy, 15f, 9f, i * 0.4f, Color.FromHex("#e9e4d8"));
            _cv.Ellipse(Wnd.X + ox + 2f, Wnd.Y + oy + 2f, 11f, 6f, i * 0.4f, new Color(150 / 255f, 15 / 255f, 12 / 255f, MathF.Max(0.15f, 0.75f - i * 0.2f)));
            _cv.Line(Wnd.X + ox - 9f, Wnd.Y + oy - 2f, Wnd.X + ox + 8f, Wnd.Y + oy + 3f, 1f, Color.FromHex("#b3ab98"));
        }

        // Gauze roll (pack phase) and the wad being carried.
        if (!pr)
        {
            _cv.RoundRect(Roll.X - 20f, Roll.Y - 24f, 40f, 48f, 6f, Color.FromHex("#2a2320"));
            _cv.RoundRect(Roll.X - 17f, Roll.Y - 21f, 34f, 42f, 5f, Color.FromHex("#f2eee4"));
            _cv.Rect(Roll.X - 17f, Roll.Y + 12f, 34f, 9f, Color.FromHex("#d4cdbd"));
            Text(Loc.GetString("self-treat-scene-gauze"), Roll.X - 16f, Roll.Y + 38f, 10f, Ink);
            if (_ibCarry)
            {
                _cv.Ellipse(_mouse.X, _mouse.Y, 17f, 11f, 0f, Color.FromHex("#2a2320"));
                _cv.Ellipse(_mouse.X, _mouse.Y, 15f, 9f, 0f, Color.FromHex("#f2eee4"));
            }
            else
            {
                _cv.Alpha = 0.6f;
                _cv.Line(Roll.X + 26f, Roll.Y, Wnd.X - WndRx - 12f, Wnd.Y, 2f, Ink, Dashes(4f, 8f, false));
                _cv.Alpha = 1f;
            }
        }

        // Pressing: two hands stacked on the packing, pushed down by the pressure.
        if (pr && _ibPressing)
        {
            var push = MathF.Round(_ibEff * 4f) * PXF;
            var sx = MathF.Round((Wnd.X - 14f * PXF) / PXF) * PXF;
            var sy = MathF.Round((Wnd.Y - 20f * PXF) / PXF) * PXF + push;
            Hand(sx, sy);
            Hand(sx + 2f * PXF, sy - 4f * PXF);
        }

        // Gauges: pressure (right, vertical) and bleeding (bottom).
        if (pr)
        {
            const float gx = 372f, gy0 = 30f, gh = 110f;
            static float Gy(float v) => gy0 + gh - gh * MathF.Min(1.2f, v) / 1.2f;
            _cv.Rect(gx, gy0, 14f, gh, Color.Black.WithAlpha(0.5f));
            _cv.Rect(gx, Gy(_ibLo), 14f, gy0 + gh - Gy(_ibLo), new Color(0.47f, 0.47f, 0.47f, 0.6f));
            _cv.Rect(gx, Gy(_ibHi), 14f, Gy(_ibLo) - Gy(_ibHi), Color.FromHex("#44cc44"));
            _cv.Rect(gx, gy0, 14f, Gy(_ibHi) - gy0, Color.FromHex("#dd3333"));
            _cv.Rect(gx - 4f, Gy(_ibEff) - 2f, 22f, 4f, Color.White);
            Text(Loc.GetString("self-treat-scene-push"), gx - 4f, gy0 - 4f, 10f, Ink);

            _cv.Rect(12f, 160f, 120f, 8f, Color.Black.WithAlpha(0.5f));
            _cv.Rect(12f, 160f, 120f * _ibBleed, 8f,
                Color.FromHex(_ibBleed > 0.6f ? "#dd3333" : _ibBleed > 0.25f ? "#dd9933" : "#44cc44"));
            Text(Loc.GetString("self-treat-scene-bleeding"), 12f, 157f, 10f, Ink);
        }

        string msg;
        var c = Ink;
        var good = Color.FromHex("#1d7a2a");
        var bad = Color.FromHex("#b3201c");
        if (_ibDone)
        {
            msg = Loc.GetString("self-treat-scene-pack-done");
            c = good;
        }
        else if (now - _flash < 1.2)
        {
            msg = _flashTxt;
            c = _flashTxt == Loc.GetString("self-treat-scene-pack-missed") ? bad : good;
        }
        else if (!pr)
        {
            msg = _ibCarry
                ? Loc.GetString("self-treat-scene-pack-drop")
                : Loc.GetString("self-treat-scene-pack-drag", ("done", _packs), ("need", _need));
        }
        else if (!_ibPressing)
        {
            msg = Loc.GetString("self-treat-scene-pack-hold");
        }
        else if (_ibEff > _ibHi)
        {
            msg = Loc.GetString("self-treat-scene-pack-hard");
            c = bad;
        }
        else if (_ibEff < _ibLo)
        {
            msg = Loc.GetString("self-treat-scene-pack-harder");
            c = Color.FromHex("#a86a10");
        }
        else
        {
            msg = Loc.GetString("self-treat-scene-pack-good");
            c = good;
        }

        Text(msg, 202f, 16f, 13f, c, true);
    }

    #endregion
}
