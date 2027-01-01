using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.EnergyWeapons;
using Content.Shared._ReclamationProject.GunPlatforms;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Input;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._ReclamationProject.GunPlatforms;

/// <summary>
/// #Reclamation Project - fitting a barrel or a chamber. It is your own gun in the vice. Hold the mouse to press the part
/// in and watch it slide home, check the depth with the gauges, then hammer the pins in. That is how a barrel really goes
/// on. A stock has screws instead, which are tightened (user, 2026-12-29).
/// </summary>
public sealed class FitCanvas : Control
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IResourceCache _resources = default!;

    private static readonly SoundSpecifier Ding = new SoundPathSpecifier("/Audio/Machines/ding.ogg");
    private static readonly SoundSpecifier Click = new SoundPathSpecifier("/Audio/Machines/button.ogg");
    private static readonly SoundSpecifier Ratchet = new SoundPathSpecifier("/Audio/Items/ratchet.ogg");
    private static readonly SoundSpecifier Hit = new SoundPathSpecifier("/Audio/_RMC/Structures/metalhit.ogg");
    private static readonly SoundSpecifier Snap = new SoundPathSpecifier("/Audio/Effects/sparks4.ogg");

    // The picture is 170 by 142 pixels, like the soldering board, and the gun is drawn at two of those pixels to one of its own.
    private const int GunScale = 2;
    private const int GunLeft = 12;
    private const int GunTop = 14;
    private const int BarTop = 116;
    private const int BarLeft = 14;
    private const int BarWidth = 142;
    private const int BoltY = 88;

    /// <summary>How far out the part starts, in pixels of the gun's own picture.</summary>
    private const float Gap = 12f;

    // Where the Dragunov's stock ends in its picture, and the row its scope reaches down to.
    private const int StockEnd = 16;
    private const int ScopeEnd = 20;

    /// <summary>The torque the whole bar stands for.</summary>
    private const float FullPull = 1.6f;

    private readonly HardCanvas _canvas = new(170, 142, 1f);
    private Texture? _texture;
    private Texture? _gunPicture;
    private Texture? _partPicture;
    private readonly List<Texture> _covers = new();

    public FitBoard? Board { get; private set; }
    public bool Pressing { get; private set; }
    public int Slips { get; private set; }
    public List<float> Pulls { get; } = new();

    private bool _running;
    private bool _in;
    private bool _out;
    private float _depth;
    private float _speed;
    private float _pull;
    private float _clicked;
    private float _shake;

    /// <summary>How far the pin under the hammer has gone in, from 0 to 1.</summary>
    private float _driven;

    /// <summary>A loose chamber's picture is about twice the size the chamber is in the gun.</summary>
    private const float PartScale = 0.5f;

    /// <summary>The middle of the receiver on the gun's picture.</summary>
    private static readonly Vector2 ReceiverAt = new(27f, 15.5f);

    /// <summary>The hammer is on its way back down.</summary>
    private bool _falling;

    /// <summary>Barrels and chambers are held by pins. A stock is held by screws.</summary>
    public bool Pins => Board is { Headspace: > 0f };

    /// <summary>Where the gun's picture is cut in two: the receiver on the left, the barrel on the right.</summary>
    private int _split;

    public event Action? OnChanged;
    public event Action? OnSlip;
    public event Action<List<float>, float>? OnFinish;
    /// <summary>A line of text for under the picture, and whether it's good news.</summary>
    public event Action<string, bool>? OnSay;

    public FitCanvas()
    {
        IoCManager.InjectDependencies(this);
        MinSize = new Vector2(510, 426);
        SetSize = new Vector2(510, 426);
        HorizontalAlignment = HAlignment.Center;
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
    }

    public void Start(EntityUid gun, BallisticPartPrototype part, FitBoard board)
    {
        Board = board;
        Pulls.Clear();
        Slips = 0;
        _depth = _speed = _pull = _clicked = _shake = _driven = 0f;
        _in = _out = _falling = false;
        _running = true;
        Pressing = board.Headspace > 0f;
        LoadPictures(gun, part);
        OnChanged?.Invoke();
    }

    public void Stop()
    {
        _running = _in = _out = false;
        OnChanged?.Invoke();
    }

    /// <summary>The gun as it will look with the part on it, so what slides in is the real thing.</summary>
    private void LoadPictures(EntityUid gun, BallisticPartPrototype part)
    {
        _gunPicture = _partPicture = null;
        _covers.Clear();
        if (!_entities.TryGetComponent<GunPlatformComponent>(gun, out var platform) || !_entities.TryGetComponent<SpriteComponent>(gun, out var sprite))
            return;

        var after = new GunPlatformComponent { Platform = platform.Platform, Looks = platform.Looks, Bare = platform.Bare, Fitted = new(platform.Fitted) };
        after.Fitted[part.Slot] = new FittedBallisticPart { Part = part.ID };
        var look = GunPlatformMath.Resolve(after).State;
        var platforms = _entities.System<ClientGunPlatformSystem>();
        var rsi = platforms.Pack(after);
        if ((rsi.TryGetState($"{look}-icon", out var state) || rsi.TryGetState(look, out state)))
        {
            _gunPicture = state.Frame0;
            var stocked = _entities.TryGetComponent<Content.Shared._ReclamationProject.GunAttachments.GunAttachmentsComponent>(gun, out var attached) && attached.StockSlot.HasItem;
            foreach (var (_, cover) in platforms.Covers(after, rsi, stocked))
            {
                if (rsi.TryGetState(cover, out var picture))
                    _covers.Add(picture.Frame0);
            }
        }
        _split = platform.Platform == "svd" ? 25 : look switch { "svd" => 30, "vss" or "vsslong" => 33, _ => 34 };

        // A chamber goes inside, so it is shown coming down into the receiver.
        if (part.Slot == BallisticPartSlot.Chamber && _entities.ComponentFactory is { } factory &&
            IoCManager.Resolve<Robust.Shared.Prototypes.IPrototypeManager>().TryIndex(part.Item, out var item) &&
            item.TryGetComponent<SpriteComponent>(out var icon, factory) && icon.BaseRSI is { } parts &&
            icon.AllLayers.FirstOrDefault()?.RsiState is { IsValid: true } id && parts.TryGetState(id, out var piece))
            _partPicture = piece.Frame0;
    }

    private void Play(SoundSpecifier sound, float volume, float pitch = 1f) =>
        _entities.System<SharedAudioSystem>().PlayGlobal(sound, Filter.Local(), false, AudioParams.Default.WithVolume(volume).WithPitchScale(pitch));

    private void Slip(string why)
    {
        Slips++;
        _shake = 0.35f;
        _in = _out = false;
        Play(Snap, -8f);
        OnSay?.Invoke(Loc.GetString("gunsmith-job-slip", ("why", Loc.GetString(why)), ("count", Slips), ("max", FitBoard.MaxSlips)), false);
        OnSlip?.Invoke();
        if (Slips >= FitBoard.MaxSlips)
            _running = false;
        OnChanged?.Invoke();
    }

    #region Doing the work

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (!_running)
            return;

        if (args.Function == EngineKeyFunctions.UIClick)
            _in = true;
        else if (args.Function == EngineKeyFunctions.UIRightClick && Pressing)
            _out = true;
        else
            return;
        args.Handle();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function == EngineKeyFunctions.UIRightClick)
            _out = false;
        if (args.Function != EngineKeyFunctions.UIClick || !_in)
            return;

        _in = false;
        if (_running && !Pressing)
            LetGo();
        args.Handle();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        Advance(MathF.Min(args.DeltaSeconds, 0.1f));
        Paint();
    }

    public void Advance(float time)
    {
        _shake = MathF.Max(0f, _shake - time);
        if (!_running || Board == null)
            return;

        if (Pressing)
            Press(time);
        else if (Pins)
            Swing(time);
        else if (_in)
            Tighten(time);
    }

    /// <summary>The press starts slow and picks up. It coasts for a moment when you let go.</summary>
    private void Press(float time)
    {
        var push = _in ? 42f : _out ? -60f : 0f;
        _speed = push != 0f ? Math.Clamp(_speed + push * time, -26f, 34f) : _speed * MathF.Max(0f, 1f - 9f * time);
        _depth = MathF.Max(0f, _depth + _speed * time);
        if (_depth <= 0f && _speed < 0f)
            _speed = 0f;
        if (MathF.Abs(_depth - _clicked) >= 6f)
        {
            _clicked = _depth;
            Play(Click, -16f, 0.7f + _depth / 200f);
        }

        if (_depth < FitBoard.MaxDepth)
            return;
        _depth = Board!.Headspace * 0.6f;
        _speed = 0f;
        Slip("gunsmith-job-jammed");
    }

    /// <summary>Check the depth. In the green it stays there; outside it that costs a slip.</summary>
    public void LockIn()
    {
        if (!_running || !Pressing || Board == null)
            return;

        switch (Board.Call(_depth))
        {
            case GaugeCall.Shallow:
                // The gauge only tells you to keep going. Going too deep is the mistake.
                Play(Click, -8f, 0.6f);
                OnSay?.Invoke(Loc.GetString("gunsmith-job-shallow"), false);
                return;
            case GaugeCall.Deep:
                Slip("gunsmith-job-deep");
                return;
        }

        Pressing = false;
        _in = _out = false;
        _clicked = 0f;
        Play(Ding, -9f);
        OnSay?.Invoke(Loc.GetString("gunsmith-job-seated"), true);
        OnChanged?.Invoke();
    }

    private void Tighten(float time)
    {
        // It gets stiffer the tighter it is.
        _pull += time * (_pull < 0.5f ? 0.95f : 0.6f);
        if (_pull - _clicked >= 0.13f)
        {
            _clicked = _pull;
            Play(Click, -12f, 0.8f + _pull * 0.4f);
        }

        if (_pull < Board!.Stretch)
            return;
        _pull = _clicked = 0f;
        Slip("gunsmith-job-stretched");
    }

    /// <summary>Holding lifts the hammer: the higher, the harder it hits. Held too long, it sinks and comes up again.</summary>
    private void Swing(float time)
    {
        if (_falling)
        {
            _pull = MathF.Max(0f, _pull - time * 9f);
            _falling = _pull > 0f;
        }
        else if (_in)
        {
            _clicked += time * 0.95f;
            var swing = _clicked % (FullPull * 2f);
            _pull = swing > FullPull ? FullPull * 2f - swing : swing;
        }
    }

    /// <summary>A soft hit moves the pin a little. A good one sinks it. Far too hard bends it.</summary>
    private void Strike()
    {
        if (Board == null || _falling || _pull < 0.15f)
        {
            _clicked = 0f;
            return;
        }

        var hit = _pull;
        _falling = true;
        _clicked = 0f;
        if (hit < Board.SpecLow)
        {
            Play(Hit, -14f, 1.2f);
            _driven = MathF.Min(0.7f, _driven + hit * 0.35f);
            OnSay?.Invoke(Loc.GetString("gunsmith-job-pin-soft"), false);
            return;
        }

        if (hit >= Board.Stretch)
        {
            _driven = 0f;
            Slip("gunsmith-job-pin-bent");
            return;
        }

        var good = Board.Judge(hit) == BoltTorque.Spec;
        Play(Hit, -5f, 0.9f + 0.08f * Pulls.Count);
        _shake = 0.15f;
        _driven = 0f;
        Done(hit, good ? "gunsmith-job-pin-good" : "gunsmith-job-pin-hard", good);
    }

    /// <summary>One more pin or screw is home. After the last one the part is on.</summary>
    private void Done(float pull, string text, bool good)
    {
        Pulls.Add(pull);
        OnSay?.Invoke(Loc.GetString(text), good);
        if (Pulls.Count >= Board!.Bolts)
        {
            _running = false;
            Play(Ding, -9f);
            OnFinish?.Invoke(new List<float>(Pulls), _depth);
        }

        OnChanged?.Invoke();
    }

    /// <summary>Not tight yet: leave the screwdriver and pull again. Tight enough: on to the next one.</summary>
    private void LetGo()
    {
        if (Pins)
        {
            Strike();
            return;
        }

        if (Board == null || _pull < Board.SpecLow)
        {
            if (_pull > 0f)
                OnSay?.Invoke(Loc.GetString("gunsmith-job-loose"), false);
            return;
        }

        var (pull, good) = (_pull, Board.Judge(_pull) == BoltTorque.Spec);
        _pull = _clicked = 0f;
        Play(Ratchet, -9f);
        Done(pull, good ? "gunsmith-job-screw-good" : "gunsmith-job-screw-tight", good);
    }

    #endregion

    #region Drawing

    /// <summary>How far out the part still is, in pixels of the gun's own picture.</summary>
    private float Out()
    {
        if (Board is not { } board)
            return 0f;
        if (board.Headspace > 0f)
            return Pressing ? Math.Clamp((board.Headspace - _depth) / board.Headspace, -0.1f, 1f) * Gap : 0f;
        return Gap * (1f - Pulls.Count / (float) board.Bolts) * 0.35f;
    }

    private void Paint()
    {
        var c = _canvas;
        // The bench top.
        c.Pixels(0, 0, 170, 142, HardCanvas.Hex("#36424a"));
        for (var x = 0; x < 170; x += 2)
        for (var y = 0; y < 142; y += 2)
            c.Pixels(x + y / 2 % 2, y, 1, 1, HardCanvas.Hex("#2e3a41"));
        // The mat the gun lies on, and the vice that holds it.
        c.Box(8, 6, 154, 70, "#4a5a55", "#5d6f69", "#35423e", "#161c1a");
        c.Box(40, 56, 34, 20, "#59636b", "#7d8991", "#3a4249", "#14181b");
        c.Box(37, 53, 40, 5, "#6f7b84", "#98a5ae", "#464f56", "#14181b");
        c.Box(48, 63, 18, 7, "#454d54", "#5f6970", "#2c3237", null);

        if (Board is not { } board)
        {
            _texture = c.Upload(_clyde);
            return;
        }

        if (Pressing)
            PaintPress(c, board);
        else if (Pins)
            PaintPins(c, board);
        else
            PaintScrews(c, board);
        _texture = c.Upload(_clyde);
    }

    private static void Bar(HardCanvas c, float from, float to, float now, float redFrom)
    {
        c.Box(BarLeft, BarTop, BarWidth, 12, "#101614", "#050807", "#2c3633", "#0a0d0c");
        Zone(redFrom, 1f, "#5e2a26");
        Zone(from, to, "#2f8f4e");
        Zone((from + to) / 2f - 0.004f, (from + to) / 2f + 0.004f, "#8ff0a8");
        var needle = BarLeft + 1 + (int) (Math.Clamp(now, 0f, 1f) * (BarWidth - 3));
        c.Pixels(needle - 1, BarTop - 4, 3, 19, HardCanvas.Hex("#0a0d0c"));
        c.Pixels(needle, BarTop - 3, 1, 17, HardCanvas.Hex("#ffffff"));

        void Zone(float a, float b, string color)
        {
            var left = BarLeft + 1 + (int) (Math.Clamp(a, 0f, 1f) * (BarWidth - 2));
            var right = BarLeft + 1 + (int) (Math.Clamp(b, 0f, 1f) * (BarWidth - 2));
            if (right > left)
                c.Pixels(left, BarTop + 1, right - left, 10, HardCanvas.Hex(color));
        }
    }

    private void PaintPress(HardCanvas c, FitBoard board)
    {
        // The press: a screw that turns as it drives the part in.
        c.Box(30, 86, 110, 14, "#59636b", "#7d8991", "#3a4249", "#14181b");
        var reach = 20 + (int) (_depth / FitBoard.MaxDepth * 74f);
        c.Box(34, 90, reach, 6, "#b9c3ca", "#e6edf1", "#7c868d", "#14181b");
        for (var x = (int) (_depth * 1.5f) % 4; x < reach - 1; x += 4)
            c.Pixels(35 + x, 90, 1, 6, HardCanvas.Hex("#6c767d"));
        c.Box(34 + reach, 87, 6, 12, "#c8963a", "#efc06a", "#8d6520", "#14181b");
        Bar(c, (board.Headspace - board.Band) / 100f, (board.Headspace + board.Band) / 100f, _depth / 100f, (board.Headspace + board.Band * 2.4f) / 100f);
    }

    /// <summary>The pins stand up out of the steel until they are hit home, and the hammer hangs over the next one.</summary>
    private void PaintPins(HardCanvas c, FitBoard board)
    {
        c.Box(24, 95, 122, 13, "#59636b", "#7d8991", "#3a4249", "#14181b");
        for (var i = 0; i < board.Bolts; i++)
        {
            var x = 85 + (int) ((i - (board.Bolts - 1) / 2f) * 38f);
            var done = i < Pulls.Count;
            var now = i == Pulls.Count && _running;
            // The hole the pin goes down.
            c.Box(x - 3, 95, 6, 13, "#1c2226", null, null, "#14181b");
            var up = done ? 0 : now ? (int) MathF.Round(11f * (1f - _driven)) : 11;
            c.Box(x - 2, 95 - up, 4, 12, done ? "#57c178" : now ? "#e3b257" : "#a4afb7", done ? "#8ff0a8" : now ? "#ffdc8c" : "#dfe7ea", null, "#14181b");
            if (!now)
                continue;
            var head = 95 - up - 10 - (int) MathF.Round(_pull * 13f);
            c.Box(x + 6, head + 3, 30, 4, "#8a5a2c", "#b57c43", "#5c3a19", "#14181b");
            c.Box(x - 7, head, 14, 10, "#9aa5ad", "#d6dee3", "#667078", "#14181b");
        }

        Bar(c, board.SpecLow / FullPull, board.SpecHigh / FullPull, _pull / FullPull, board.Stretch / FullPull);
    }

    private void PaintScrews(HardCanvas c, FitBoard board)
    {
        c.Box(24, 80, 122, 24, "#59636b", "#7d8991", "#3a4249", "#14181b");
        for (var i = 0; i < board.Bolts; i++)
        {
            var x = 85 + (int) ((i - (board.Bolts - 1) / 2f) * 38f);
            var done = i < Pulls.Count;
            var now = i == Pulls.Count && _running;
            var turn = done ? Pulls[i] : now ? _pull : 0f;
            c.Disc(x, BoltY + 4, 9, "#22282c");
            c.Disc(x, BoltY + 4, 8, done ? "#3f9a5c" : now ? "#c8963a" : "#828d95");
            c.Disc(x, BoltY + 4, 6, done ? "#57c178" : now ? "#e3b257" : "#a4afb7");
            // The slot across the head shows it turning.
            var (sin, cos) = MathF.SinCos(turn * 4f + i);
            c.Line(new Vector2(x - cos * 5f, BoltY + 4 - sin * 5f), new Vector2(x + cos * 5f, BoltY + 4 + sin * 5f), "#22282c", 2);
            if (!now)
                continue;
            // The screwdriver's handle swings round with it.
            var (up, along) = MathF.SinCos(-1.9f + turn * 1.3f);
            var end = new Vector2(x + along * 25f, BoltY + 4 + up * 25f);
            c.Line(new Vector2(x + along * 9f, BoltY + 4 + up * 9f), end, "#14181b", 6);
            c.Line(new Vector2(x + along * 9f, BoltY + 4 + up * 9f), end, "#c3ccd2", 4);
            c.Disc(end.X, end.Y, 3, "#b03a2e");
        }

        Bar(c, board.SpecLow / FullPull, board.SpecHigh / FullPull, _pull / FullPull, board.Stretch / FullPull);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (_texture == null)
            return;

        handle.DrawTextureRect(_texture, UIBox2.FromDimensions(Vector2.Zero, PixelSize));
        if (_gunPicture is not { } gun || Board is not { } board)
            return;

        var scale = PixelWidth / 170f;
        var shake = _shake > 0f ? MathF.Sin(_shake * 90f) * 2f * _shake : 0f;
        var top = GunTop - (gun.Height == 48 ? 10 : 0);
        var away = Out();
        switch (board.Slot)
        {
            case BallisticPartSlot.Barrel:
                DrawGun(0, _split, 0f);
                DrawGun(_split, gun.Width, away);
                break;
            case BallisticPartSlot.Stock:
                // The scope hangs over the stock, and stays with the gun.
                DrawGun(0, StockEnd, -away, ScopeEnd);
                DrawGun(0, StockEnd, 0f, 0, ScopeEnd);
                DrawGun(StockEnd, gun.Width, 0f);
                break;
            default:
                // It goes down behind the gun's side, at the size it is in the gun, and fades out as it goes home.
                if (_partPicture is { } piece && Pressing)
                {
                    var left = Math.Clamp(away / Gap, 0f, 1f);
                    var size = piece.Size * PartScale;
                    var at = new Vector2(GunLeft + shake + (ReceiverAt.X - size.X / 2f) * GunScale, top + (ReceiverAt.Y - 12f * left - size.Y / 2f) * GunScale) * scale;
                    handle.DrawTextureRect(piece, UIBox2.FromDimensions(at, size * GunScale * scale), Color.White.WithAlpha(Math.Clamp(left * 2.5f, 0f, 1f)));
                }
                DrawGun(0, gun.Width, 0f);
                break;
        }

        // The gun with its fitted parts on top.
        void DrawGun(int from, int to, float x, int first = 0, int last = 0)
        {
            Draw(gun, from, to, x, 0f, first, last);
            foreach (var cover in _covers)
                Draw(cover, from, to, x, 0f, first, last);
        }

        // One upright strip of a picture, or the rows of it from first to last.
        void Draw(Texture texture, int from, int to, float x, float y, int first = 0, int last = 0)
        {
            var size = new Vector2(to - from, (last > 0 ? last : texture.Height) - first);
            var at = new Vector2(GunLeft + shake + (from + x) * GunScale, top + (first + y) * GunScale) * scale;
            handle.DrawTextureRectRegion(texture, UIBox2.FromDimensions(at, size * GunScale * scale), UIBox2.FromDimensions(new Vector2(from, first), size));
        }
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        _texture = null;
        _canvas.Dispose();
    }

    #endregion
}
