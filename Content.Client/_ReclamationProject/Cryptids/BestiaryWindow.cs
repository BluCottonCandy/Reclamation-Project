using System.Numerics;
using Content.Shared._ReclamationProject.Cryptids;
using Content.Client._ReclamationProject.Magic;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Shared.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Cryptids;

[UsedImplicitly]
public sealed class BestiaryBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private BestiaryWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<BestiaryWindow>();
        _window.RequestJournal += request => SendMessage(request);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is HuntJournalPage page)
            _window?.ShowJournal(page);
    }
}

public sealed class BestiaryWindow : BaseWindow
{
    private static readonly string[] Files =
    [
        "harbor",
        "whale",
        "alien",
        "dunwich",
        "cabot",
        "mirelurk",
        "razorclaw",
        "maypole",
        "swan",
        "shroud",
        "deathclaw",
        "lucy",
        "gatorclaw",
        "bloodworm",
        "nukalurk",
        "reddeath",
        "mist",
        "mother",
        "fog",
        "angler",
        "gulper",
        "hermit",
        "wolf",
        "wendigo"
    ];

    private static readonly Color Leather = Color.FromHex("#233f35");
    private static readonly Color Brass = Color.FromHex("#d8b66b");
    private static readonly Color Ink = Color.FromHex("#352b20");
    private static readonly Color Rust = Color.FromHex("#853722");
    private readonly MagicClosedBook _cover = new() { CoverArt = DrawCover };
    private readonly MagicPageFlip _flip = new();
    private readonly PanelContainer _spread = new() { Visible = false };
    private readonly BoxContainer _index = Column();
    private readonly BoxContainer _entry = Column();
    private readonly List<int> _matches = new();
    private readonly Label _folio = Heading("", 14, Rust);
    private readonly ScrollContainer _reader;
    private int _selected;
    private bool _closing;
    private bool _journal;
    public event Action<HuntJournalRequest>? RequestJournal;

    public BestiaryWindow()
    {
        MinSize = new Vector2(730, 510);
        SetSize = new Vector2(870, 640);
        MouseFilter = MouseFilterMode.Stop;
        var root = new PanelContainer { PanelOverride = new StyleBoxEmpty() };
        AddChild(root);
        root.AddChild(_cover);
        root.AddChild(_spread);
        _spread.PanelOverride = new StyleBoxFlat { BackgroundColor = Leather };
        var pages = new BoxContainer { Margin = new Thickness(10), SeparationOverride = 6 };
        _spread.AddChild(pages);
        var left = Page(pages, "#e6d6af");
        var right = Page(pages, "#f3e6c8");
        _spread.AddChild(_flip);

        left.AddChild(Heading(Loc.GetString("bestiary-title"), 20, Leather));
        var tabs = new BoxContainer();
        tabs.AddChild(Link("entries", ShowEntry));
        tabs.AddChild(Link("active-hunt", OpenJournal));
        left.AddChild(tabs);
        left.AddChild(Link("initiation", ShowInitiation));
        var search = new LineEdit { PlaceHolder = Loc.GetString("bestiary-search") };
        search.OnTextChanged += ev => Filter(ev.Text);
        left.AddChild(search);
        Scroll(left, _index);

        var header = new BoxContainer();
        header.AddChild(_folio);
        header.AddChild(new Control { HorizontalExpand = true });
        header.AddChild(Link("close", Close));
        right.AddChild(header);
        _reader = Scroll(right, _entry);
        var nav = new BoxContainer();
        nav.AddChild(Link("prev", () => Step(-1)));
        nav.AddChild(new Control { HorizontalExpand = true });
        nav.AddChild(Link("next", () => Step(1)));
        right.AddChild(nav);
        Filter("");

        _cover.OnOpened += () => UserInterfaceManager.DeferAction(() =>
        {
            _cover.Visible = false;
            _spread.Visible = true;
        });
        _cover.OnClosed += () => UserInterfaceManager.DeferAction(() => base.Close());
        _cover.PlayOpen();
    }

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 6,
        HorizontalExpand = true
    };

    private static BoxContainer Page(Control parent, string paper)
    {
        var background = new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex(paper) }
        };
        parent.AddChild(background);
        background.AddChild(new WornPaper { MouseFilter = MouseFilterMode.Ignore });
        var box = Column();
        box.Margin = new Thickness(18);
        background.AddChild(box);
        return box;
    }

    private static ScrollContainer Scroll(Control parent, Control contents)
    {
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        parent.AddChild(scroll);
        scroll.AddChild(contents);
        return scroll;
    }

    private static Label Heading(string text, int size, Color color) => new()
    {
        Text = text,
        FontOverride = MagicFonts.Serif(size, 1f),
        FontColorOverride = color
    };

    private static MagicLinkButton Link(string key, Action action)
    {
        var link = new MagicLinkButton(Loc.GetString("bestiary-" + key)) { MinWidth = 84, MinHeight = 26 };
        link.OnPressed += action;
        return link;
    }

    private static string Field(int i, string field) => Loc.GetString($"bestiary-{Files[i]}-{field}");

    private void Filter(string query)
    {
        _matches.Clear();
        _index.RemoveAllChildren();
        query = query.Trim();
        for (var i = 0; i < Files.Length; i++)
        {
            var title = Field(i, "name");
            if (!title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !Field(i, "area").Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            var id = i;
            _matches.Add(id);
            var row = new IndexLine(this, id, title);
            _index.AddChild(row);
        }
        if (_matches.Count == 0)
            _index.AddChild(Heading(Loc.GetString("bestiary-empty"), 13, Rust));
        else if (!_matches.Contains(_selected))
            _selected = _matches[0];
        ShowEntry();
    }

    private void Step(int direction)
    {
        if (_matches.Count > 1)
            Turn(_matches[(_matches.IndexOf(_selected) + direction + _matches.Count) % _matches.Count]);
    }

    private void Turn(int id)
    {
        if (_journal || _initiation)
        {
            _selected = id;
            ShowEntry();
            return;
        }
        if (_flip.Active || id == _selected)
            return;

        _flip.Start(id - _selected, () =>
        {
            if (!_matches.Contains(id))
                return;
            _selected = id;
            ShowEntry();
        });
    }

    private bool _initiation;

    private void ShowInitiation()
    {
        if (_flip.Active)
            return;
        _journal = false;
        _initiation = true;
        _folio.Text = Loc.GetString("bestiary-initiation");
        _entry.RemoveAllChildren();
        _reader.SetScrollValue(Vector2.Zero);
        _entry.AddChild(Heading(Loc.GetString("bestiary-rite"), 19, Leather));
        for (var i = 0; i < 8; i++)
            _entry.AddChild(new MagicWrapLabel { Text = Loc.GetString($"bestiary-rite-{i}"),
                FontColor = i == 0 ? Rust : Leather, LeftAligned = true, FontSize = 16 });
    }

    private void OpenJournal()
    {
        if (_flip.Active)
            return;
        _initiation = false;
        _journal = true;
        _folio.Text = Loc.GetString("bestiary-active-hunt");
        _entry.RemoveAllChildren();
        RequestJournal?.Invoke(new HuntJournalRequest());
    }

    public void ShowJournal(HuntJournalPage page)
    {
        if (!_journal)
            return;

        _entry.RemoveAllChildren();
        _reader.SetScrollValue(Vector2.Zero);
        _entry.AddChild(Heading(Loc.GetString("cryptid-notes", ("number", page.Notes.Length)), 19, Leather));
        _entry.AddChild(new MagicWrapLabel { Text = page.Status, FontColor = Rust, LeftAligned = true, FontSize = 15 });
        for (var i = 0; i < page.Notes.Length; i++)
        {
            _entry.AddChild(new MagicWrapLabel
            {
                Text = $"{i + 1}. {page.Notes[i]}",
                FontColor = Ink,
                LeftAligned = true,
                FontSize = 16,
            });
        }
        _entry.AddChild(Link("refresh-hunt", OpenJournal));
        if (!page.CanGuess)
            return;

        _entry.AddChild(Heading(Loc.GetString("cryptid-identify"), 18, Leather));
        var options = new OptionButton { HorizontalExpand = true };
        options.AddItem(Loc.GetString("cryptid-choose"), 0);
        for (var i = 0; i < HuntJournal.Cases.Count; i++)
            options.AddItem(Loc.GetString($"bestiary-{HuntJournal.Cases[i].Entry}-name"), i + 1);

        var choice = -1;
        var submit = new Button { Text = Loc.GetString("cryptid-submit"), Disabled = true };
        options.OnItemSelected += args =>
        {
            options.SelectId(args.Id);
            choice = args.Id - 1;
            submit.Disabled = choice < 0;
        };
        submit.OnPressed += _ =>
        {
            submit.Disabled = true;
            options.Disabled = true;
            RequestJournal?.Invoke(new HuntJournalRequest(page.Hunt, choice));
        };
        _entry.AddChild(options);
        _entry.AddChild(submit);
    }

    private void ShowEntry()
    {
        _initiation = false;
        _journal = false;
        _reader.SetScrollValue(Vector2.Zero);
        _entry.RemoveAllChildren();
        _folio.Text = $"{_selected + 1:00}   /   {Files.Length:00}";
        _entry.AddChild(Heading(Field(_selected, "name"), 21, Leather));
        _entry.AddChild(new MagicWrapLabel { Text = Field(_selected, "area"), FontColor = Rust, LeftAligned = true, FontSize = 14 });
        foreach (var field in new[] { "sign", "account", "note" })
        {
            _entry.AddChild(Heading(Loc.GetString("bestiary-" + field), 15, Leather));
            _entry.AddChild(new MagicWrapLabel { Text = Field(_selected, field), FontColor = Ink, LeftAligned = true, FontSize = 16 });
        }
    }

    protected override DragMode GetDragModeFor(Vector2 relativeMousePos) => DragMode.Move;

    public override void Close()
    {
        if (_closing || !_spread.Visible || Parent == null)
        {
            base.Close();
            return;
        }
        _closing = true;
        _spread.Visible = false;
        _cover.Visible = true;
        _cover.PlayClose();
    }

    private sealed class IndexLine : Control
    {
        private readonly BestiaryWindow _book;
        private readonly int _id;
        private readonly string _title;

        public IndexLine(BestiaryWindow book, int id, string title)
        {
            _book = book;
            _id = id;
            _title = title;
            MouseFilter = MouseFilterMode.Stop;
            MinHeight = 31;
            HorizontalExpand = true;
        }

        protected override void KeyBindDown(GUIBoundKeyEventArgs args)
        {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick)
                return;
            _book.Turn(_id);
            args.Handle();
        }

        protected override void Draw(DrawingHandleScreen h)
        {
            var selected = _book._selected == _id;
            var w = PixelSize.X;
            var y = PixelSize.Y;
            if (selected || UserInterfaceManager.CurrentlyHovered == this)
                h.DrawRect(new UIBox2(0, 0, w, y), selected ? Leather : Rust.WithAlpha(0.12f));
            h.DrawString(MagicFonts.Serif(13, UIScale), new Vector2(7, 5) * UIScale,
                $"{_id + 1:00}", selected ? Brass : Rust);
            h.DrawString(MagicFonts.Serif(15, UIScale), new Vector2(40, 2) * UIScale,
                _title, selected ? MagicGrimoireWindow.Parchment : Ink);
            h.DrawLine(new Vector2(0, y - 1), new Vector2(w, y - 1), Ink.WithAlpha(0.16f));
        }
    }

    private sealed class WornPaper : Control
    {
        protected override void Draw(DrawingHandleScreen h)
        {
            var w = PixelSize.X;
            var y = PixelSize.Y;
            if (w < 40 || y < 40)
                return;

            for (var i = 0; i < 14; i++)
                h.DrawRect(new UIBox2(i, i, w - i, y - i), Rust.WithAlpha(0.18f / (i + 1)), false);

            var stain = new Vector2(w * 0.77f, y * 0.79f);
            h.DrawCircle(stain, 49 * UIScale, Rust.WithAlpha(0.04f));
            h.DrawCircle(stain, 49 * UIScale, Rust.WithAlpha(0.14f), false);
            h.DrawCircle(stain + new Vector2(2, -1), 48 * UIScale, Rust.WithAlpha(0.09f), false);
            for (var i = 1; i < 75; i++)
            {
                var mark = new Vector2((i * 193 % 79) * w / 79f, (i * i * 13 % 97) * y / 97f);
                h.DrawCircle(mark, (0.65f + i % 4 * 0.46f) * UIScale, Rust.WithAlpha(0.09f));
            }
            h.DrawLine(new Vector2(w - 38, y - 2), new Vector2(w - 2, y - 38), Ink.WithAlpha(0.25f));
        }
    }

    private static void DrawCover(DrawingHandleScreen h, Func<float, float, Vector2> p)
    {
        h.DrawRect(new UIBox2(p(0, 0), p(260, 350)), Leather);
        foreach (var edge in new[] { 10, 15 })
            h.DrawRect(new UIBox2(p(edge, edge), p(260 - edge, 350 - edge)), Brass, false);

        // Worn leather, rubbed corners and the remains of a hand-stitched binding.
        h.DrawRect(new UIBox2(p(0, 0), p(21, 350)), Ink.WithAlpha(0.48f));
        for (var i = 0; i < 34; i++)
            h.DrawLine(p(7, 5 + i * 10), p(10, 10 + i * 10), Brass.WithAlpha(0.7f));

        for (var i = 1; i <= 94; i++)
        {
            var x = 3 + i * 127 % 237;
            var y = 3 + i * 73 % 336;
            var edge = x < 32 || x > 221 || y < 36 || y > 315;
            h.DrawLine(p(x, y), p(x + 3 + i % 13, y + i % 7 - 3),
                Brass.WithAlpha(edge ? 0.43f : 0.12f));
        }

        // A compass rose around a brass eye. Use cover coordinates so it folds with the leather.
        Vector2 Ring(float angle, float radius) =>
            p(130 + MathF.Cos(angle) * radius, 175 + MathF.Sin(angle) * radius);
        for (var i = 0; i < 32; i++)
        {
            var a = i * MathF.PI / 16;
            h.DrawLine(Ring(a, 61), Ring(a, i % 8 == 0 ? 85 : i % 4 == 0 ? 71 : 64), Brass);
            h.DrawLine(Ring(a, 53), Ring(a + MathF.PI / 16, 53), Brass);
        }
        foreach (var side in new[] { -1, 1 })
        {
            h.DrawLine(p(85, 175), p(130, 175 + side * 25), Brass);
            h.DrawLine(p(175, 175), p(130, 175 + side * 25), Brass);
            h.DrawLine(p(70, 175 + side * 109), p(190, 175 + side * 109), Brass);
        }
        h.DrawRect(new UIBox2(p(125, 161), p(135, 189)), Brass);
    }
}


[UsedImplicitly]
public sealed class HunterBadgeBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    protected override void Open()
    {
        base.Open();
        var window = this.CreateWindow<HunterBadgeWindow>();
        window.Save.OnPressed += _ => SendMessage(new HunterBadgeRename(window.Input.Text));
    }
}

public sealed class HunterBadgeWindow : DefaultWindow
{
    public readonly LineEdit Input = new() { MinWidth = 260 };
    public readonly Button Save = new() { Text = Loc.GetString("hunter-badge-save") };

    public HunterBadgeWindow()
    {
        Title = Loc.GetString("hunter-badge-rename");
        var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        column.AddChild(Input);
        column.AddChild(Save);
        Contents.AddChild(column);
    }
}
