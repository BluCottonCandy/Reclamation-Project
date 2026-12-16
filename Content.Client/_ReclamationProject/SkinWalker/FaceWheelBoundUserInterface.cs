using System.Numerics;
using Content.Client._ReclamationProject.Magic;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Content.Shared._ReclamationProject.SkinWalker;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.SkinWalker;

[UsedImplicitly]
public sealed class FaceWheelBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private FaceWheelWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<FaceWheelWindow>();
        _window.Request += request => SendMessage(request);
        SendMessage(new FaceRequest());
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is FaceWheelPage page)
            _window?.Display(page);
    }
}

public sealed class FaceWheelWindow : DefaultWindow
{
    private const int PerPage = 6;
    private static readonly Color Brass = Color.FromHex("#D0AD69");
    private static readonly Color Ivory = Color.FromHex("#F2E8CA");
    private static readonly Color Rust = Color.FromHex("#EA9479");
    private static readonly Color Ink = Color.FromHex("#101E1D");
    private readonly Dial _wheel = new() { SetSize = new Vector2(640, 390) };

    private sealed class Dial : LayoutContainer
    {
        public bool Warning;
        public int Count;

        protected override void Draw(DrawingHandleScreen h)
        {
            base.Draw(h);
            Vector2 P(float x, float y) => new Vector2(x, y) * UIScale;
            Vector2 Orbit(float a, float rx, float ry) =>
                P(320 + rx * MathF.Sin(a), 195 - ry * MathF.Cos(a));
            var edge = Warning ? Rust : Brass;
            h.DrawRect(new UIBox2(P(0, 0), P(640, 390)), Ink);
            for (var i = 0; i < 390; i += 4)
                h.DrawLine(P(0, i), P(640, i), Color.Black.WithAlpha(0.09f));
            for (var inset = 3; inset <= 7; inset += 4)
                h.DrawRect(new UIBox2(P(inset, inset), P(640 - inset, 390 - inset)), edge.WithAlpha(0.48f), false);
            for (var x = 16; x <= 624; x += 608)
            for (var y = 16; y <= 374; y += 358)
            {
                h.DrawCircle(P(x, y), 3 * UIScale, edge);
                h.DrawLine(P(x - 2, y + 1), P(x + 2, y - 1), Ink);
            }

            if (Warning)
            {
                h.DrawRect(new UIBox2(P(50, 82), P(590, 284)), Color.FromHex("#302421"));
                h.DrawRect(new UIBox2(P(50, 82), P(590, 284)), Rust.WithAlpha(0.7f), false);
                h.DrawLine(P(110, 189), P(530, 189), Rust.WithAlpha(0.35f));
                return;
            }

            for (var i = 0; i < 120; i++)
            {
                var a = i * MathF.Tau / 120;
                var tick = i % 10 == 0 ? 12 : i % 5 == 0 ? 7 : 3;
                h.DrawLine(Orbit(a, 208, 158), Orbit(a + MathF.Tau / 120, 208, 158), Brass.WithAlpha(0.45f));
                h.DrawLine(Orbit(a, 204, 154), Orbit(a, 204 - tick, 154 - tick), Brass.WithAlpha(0.48f));
            }
            for (var i = 0; i < Count; i++)
            {
                var a = i * MathF.Tau / Count;
                h.DrawLine(Orbit(a, 111, 111), Orbit(a, 208, 158), Brass.WithAlpha(0.4f));
            }
            var center = P(320, 195);
            h.DrawCircle(center, 109 * UIScale, Color.FromHex("#19332F"));
            h.DrawCircle(center, 110 * UIScale, Brass.WithAlpha(0.7f), false);
            h.DrawCircle(center, 105 * UIScale, Brass.WithAlpha(0.32f), false);
            // An engraved eye above the identity currently worn.
            for (var i = 0; i < 32; i++)
            {
                var a = i * MathF.PI / 32;
                var b = (i + 1) * MathF.PI / 32;
                for (var side = -1; side <= 1; side += 2)
                    h.DrawLine(P(292 + i * 1.75f, 120 + side * 11 * MathF.Sin(a)),
                        P(292 + (i + 1) * 1.75f, 120 + side * 11 * MathF.Sin(b)), Brass);
            }
            h.DrawCircle(P(320, 120), 8 * UIScale, Brass);
            h.DrawCircle(P(320, 120), 4 * UIScale, Ink);
            h.DrawLine(P(266, 211), P(374, 211), Brass.WithAlpha(0.45f));
        }
    }

    private sealed class Plate : Button
    {
        public bool Selected;
        public bool Danger;

        protected override void Draw(DrawingHandleScreen h)
        {
            var hot = DrawMode == BaseButton.DrawModeEnum.Hover;
            var edge = Danger ? Rust : Brass;
            var fill = Danger ? Color.FromHex("#472B28") : Color.FromHex("#25413B");
            var rect = new UIBox2(0, 0, PixelSize.X, PixelSize.Y);
            h.DrawRect(rect, Selected ? Brass : fill);
            if (hot || DrawMode == BaseButton.DrawModeEnum.Pressed)
                h.DrawRect(rect, (hot ? Ivory : Color.Black).WithAlpha(0.16f));
            h.DrawRect(rect, hot || Selected ? Ivory : edge.WithAlpha(0.65f), false);
        }
    }
    private FaceWheelPage? _state;
    private int _page;
    public event Action<FaceRequest>? Request;

    public FaceWheelWindow()
    {
        Title = Loc.GetString("face-wheel-title");
        Contents.AddChild(_wheel);
    }

    public void Display(FaceWheelPage state)
    {
        if (_state == null)
            _page = state.Current / PerPage;
        _state = state;
        DrawPage();
    }

    private void Place(Control item, float x, float y, float width)
    {
        item.SetSize = new Vector2(width, 38);
        _wheel.AddChild(item);
        LayoutContainer.SetPosition(item, new Vector2(x - width / 2, y - 19));
    }

    private static Label Caption(string text, Color color, int size) => new()
    {
        Text = text,
        ClipText = true,
        ToolTip = text,
        Align = Label.AlignMode.Center,
        VAlign = Label.VAlignMode.Center,
        FontOverride = MagicFonts.Serif(size, 1f),
        FontColorOverride = color,
    };

    private void AddChoice(string text, float x, float y, float width, Action action, string? tip = null,
        bool selected = false, bool danger = false)
    {
        var button = new Plate
        {
            Text = text, ClipText = true, ToolTip = tip ?? text,
            StyleBoxOverride = new StyleBoxEmpty(),
            Selected = selected, Danger = danger, TextAlign = Label.AlignMode.Center,
        };
        button.Label.FontColorOverride = selected ? Ink : danger ? Rust : Ivory;
        button.Label.Margin = new Thickness(4, 0);
        button.OnPressed += _ => action();
        Place(button, x, y, width);
    }

    private void DrawPage()
    {
        if (_state is not { } state || state.Names.Length == 0)
            return;
        _wheel.RemoveAllChildren();
        var pages = (state.Names.Length + PerPage - 1) / PerPage;
        _page = Math.Clamp(_page, 0, pages - 1);
        var start = _page * PerPage;
        var count = Math.Min(PerPage, state.Names.Length - start);
        _wheel.Warning = false;
        _wheel.Count = count;
        for (var i = 0; i < count; i++)
        {
            var index = start + i;
            var name = state.Names[index];
            var angle = MathF.Tau * i / count;
            var x = 320 + 208 * MathF.Sin(angle);
            var y = 195 - 158 * MathF.Cos(angle);
            var label = index == state.Current ? "✓ " + name : name;
            var tip = index == 0 ? Loc.GetString("face-wheel-original", ("name", name)) : name;
            AddChoice(label, x - (index == 0 ? 0 : 20), y, index == 0 ? 200 : 160,
                () => Request?.Invoke(new FaceRequest(index, name)), tip, selected: index == state.Current);
            if (index != 0)
                AddChoice("X", x + 82, y, 36, () => ConfirmRemoval(index, name),
                    Loc.GetString("face-wheel-forget", ("name", name)), danger: true);
        }

        Place(Caption(Loc.GetString("face-wheel-wearing").ToUpperInvariant(), Brass, 11), 320, 155, 156);
        var current = state.Names[state.Current];
        Place(Caption(current, Ivory, 16), 320, 184, 190);
        if (pages > 1)
        {
            AddChoice("<", 260, 242, 36, () => { _page = (_page + pages - 1) % pages; DrawPage(); });
            Place(Caption($"{_page + 1} / {pages}", Brass, 13), 320, 242, 74);
            AddChoice(">", 380, 242, 36, () => { _page = (_page + 1) % pages; DrawPage(); });
        }
        else
        {
            Place(Caption($"{state.Current + 1:00} / {state.Names.Length:00}", Brass, 13), 320, 242, 120);
        }
    }

    private void ConfirmRemoval(int index, string name)
    {
        _wheel.RemoveAllChildren();
        _wheel.Warning = true;
        Place(Caption(Loc.GetString("face-wheel-forget", ("name", name)), Rust, 18), 320, 119, 500);
        var warning = _state?.Current == index ? "face-wheel-revert" : "face-wheel-warning";
        Place(Caption(Loc.GetString(warning), Ivory, 13), 320, 158, 510);
        AddChoice(Loc.GetString("face-wheel-cancel"), 233, 234, 154, DrawPage);
        AddChoice(Loc.GetString("face-wheel-confirm"), 407, 234, 154, () =>
        {
            _wheel.RemoveAllChildren();
            Request?.Invoke(new FaceRequest(index, name, true));
        }, danger: true);
    }
}
