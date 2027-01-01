using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._ReclamationProject.GunPlatforms;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._ReclamationProject.GunPlatforms;

/// <summary>
/// #Reclamation Project - the gunsmith bench. The same window as the energy weapon desk, for guns that fire bullets: your
/// gun on the left, a button for every place a part goes, and the parts on the right (user, 2026-12-29).
/// </summary>
public sealed class GunsmithBenchWindow : FancyWindow
{
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private static readonly Color Good = Color.FromHex("#6fe08a");
    private static readonly Color Bad = Color.FromHex("#ff8a78");
    private static readonly Color Dim = Color.FromHex("#9aa8a2");

    public event Action<EntProtoId, bool>? OnFit;
    public event Action<string>? OnRemove;
    public event Action<EntProtoId, bool>? OnTake;
    public event Action? OnTakeAll;
    public event Action? OnEject;
    public event Action? OnSlip;
    public event Action? OnCancel;
    public event Action<List<float>, float>? OnFinish;

    private GunsmithBenchState _state = new();
    private string _place = nameof(BallisticPartSlot.Barrel);

    /// <summary>Showing the loose parts in the drawer instead of the parts for one place on the gun.</summary>
    private bool _drawer;

    private readonly BoxContainer _bench = new() { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 12, VerticalExpand = true };
    private readonly SpriteView _gun = new() { Scale = new Vector2(4, 4), MinSize = new Vector2(340, 200), Stretch = SpriteView.StretchMode.None, OverrideDirection = Direction.South };
    private readonly Label _gunName = new() { HorizontalAlignment = HAlignment.Center };
    private readonly RichTextLabel _warning = new() { MaxWidth = 330, Visible = false };
    private readonly GridContainer _stats = new() { Columns = 3, HSeparationOverride = 16 };
    private readonly BoxContainer _places = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 2, MinWidth = 330 };
    private readonly BoxContainer _parts = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
    private readonly Button _eject;

    private readonly BoxContainer _work = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, Visible = false };
    private readonly Label _job = new();
    private readonly Label _how = new() { FontColorOverride = Dim, MinHeight = 20 };
    private readonly Label _message = new() { MinHeight = 20 };
    private readonly FitCanvas _canvas = new();
    private readonly Button _lock;
    private readonly Button _leave;

    /// <summary>False while a part is being worked in.</summary>
    private bool _finished = true;

    public GunsmithBenchWindow()
    {
        IoCManager.InjectDependencies(this);
        Title = Loc.GetString("gunsmith-bench-title");
        SetSize = new Vector2(1100, 680);
        MinSize = new Vector2(1000, 660);

        var root = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(10) };
        ContentsContainer.AddChild(root);
        root.AddChild(_bench);
        root.AddChild(_work);

        var left = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, MinWidth = 340 };
        left.AddChild(new PanelContainer { PanelOverride = new StyleBoxFlat(Color.FromHex("#4a5a55")), Children = { _gun } });
        left.AddChild(_gunName);
        left.AddChild(_warning);
        left.AddChild(_stats);
        left.AddChild(new Control { VerticalExpand = true });
        _eject = Button("gunsmith-bench-eject", () => OnEject?.Invoke());
        left.AddChild(_eject);
        _bench.AddChild(left);
        _bench.AddChild(_places);
        _bench.AddChild(new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false, Children = { _parts } });

        _work.AddChild(_job);
        _work.AddChild(_how);
        _work.AddChild(_canvas);
        _work.AddChild(_message);
        _lock = Button("gunsmith-job-lock", _canvas.LockIn);
        _leave = Button("gunsmith-job-stop", Leave);
        _work.AddChild(new BoxContainer { SeparationOverride = 6, Children = { _lock, _leave } });

        _canvas.OnChanged += RefreshJob;
        _canvas.OnSay += Say;
        _canvas.OnSlip += () => OnSlip?.Invoke();
        _canvas.OnFinish += (bolts, depth) => OnFinish?.Invoke(bolts, depth);
        Refresh();

        static Button Button(string text, Action act)
        {
            var button = new Button { Text = Loc.GetString(text) };
            button.OnPressed += _ => act();
            return button;
        }
    }

    #region Bench

    public void UpdateState(GunsmithBenchState state)
    {
        if (state.Gun != _state.Gun && !_finished)
            Leave();

        _state = state;
        if (_state.Places.Count > 0 && _state.Places.All(p => p.Id != _place))
            _place = _state.Places[0].Id;
        Refresh();
    }

    private string ItemName(EntProtoId item, bool match = false)
    {
        var name = _prototypes.TryIndex(item, out var prototype) ? prototype.Name : item.Id;
        name = name.Length > 0 ? name[..1].ToUpperInvariant() + name[1..] : name;
        return match ? Loc.GetString("gunsmith-bench-part-match", ("part", name)) : name;
    }

    private static string PlaceName(string place) => Loc.GetString($"gunsmith-place-{place.ToLowerInvariant().Replace('_', '-')}");

    private bool NeedsWork(EntProtoId item) =>
        _prototypes.TryIndex(item, out var prototype) && prototype.TryGetComponent<BallisticPartComponent>(out var loose, _factory) &&
        _prototypes.TryIndex(loose.Part, out var part) && part.BenchOnly;

    private void Refresh()
    {
        var gun = _entities.GetEntity(_state.Gun);
        var has = gun != null && _entities.EntityExists(gun);
        _gun.SetEntity(has ? gun : null);
        _gunName.Text = has ? _entities.GetComponent<MetaDataComponent>(gun!.Value).EntityName : Loc.GetString("gunsmith-bench-no-gun");
        _eject.Disabled = !has;
        _warning.Visible = _state.Mismatched;
        if (_state.Mismatched)
            _warning.SetMessage(Loc.GetString("gun-platform-mismatched"), defaultColor: Bad);
        _stats.RemoveAllChildren();
        _places.RemoveAllChildren();
        _parts.RemoveAllChildren();
        if (has)
            ShowStats();

        foreach (var place in _state.Places)
        {
            var button = new Button { ToggleMode = true, Pressed = !_drawer && place.Id == _place };
            button.AddChild(new BoxContainer
            {
                SeparationOverride = 6,
                Children =
                {
                    new Label { Text = PlaceName(place.Id), MinWidth = 96 },
                    new Label
                    {
                        Text = place.Fitted is { } fitted ? ItemName(fitted, place.Match) : Loc.GetString("gunsmith-bench-standard"),
                        FontColorOverride = place.Fitted == null ? Dim : Good,
                        ClipText = true,
                        HorizontalExpand = true,
                    },
                },
            });
            button.OnPressed += _ =>
            {
                _place = place.Id;
                _drawer = false;
                Refresh();
            };
            _places.AddChild(button);
        }

        var count = _state.Loose.Sum(l => l.Count);
        var drawer = new Button { ToggleMode = true, Pressed = _drawer, Margin = new Thickness(0, 8, 0, 0) };
        drawer.AddChild(new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            Children =
            {
                new Label { Text = Loc.GetString("gunsmith-bench-drawer") },
                new Label
                {
                    Text = Loc.GetString("gunsmith-bench-drawer-count", ("count", count), ("max", _state.MaxParts)),
                    FontColorOverride = count == 0 ? Dim : Good,
                },
            },
        });
        drawer.OnPressed += _ =>
        {
            _drawer = true;
            Refresh();
        };
        _places.AddChild(drawer);

        if (_drawer || !has)
            ShowDrawer();
        else
            ShowParts();
    }

    private void ShowStats()
    {
        var (stock, now) = (_state.Stock, _state.Now);
        Row("damage", stock.Damage, now.Damage, "0.#", false);
        Row(now.Fastest ? "rate-fastest" : "rate", stock.FireRate, now.FireRate, "0.##", false);
        Row("dps", stock.Damage * stock.FireRate, now.Damage * now.FireRate, "0", false);
        Row("rounds", stock.Rounds, now.Rounds, "0", false);
        Row("aimed", stock.Aimed, now.Aimed, "0.#", true, "°");
        Row("hip", stock.Hip, now.Hip, "0.#", true, "°");
        Row("recoil", stock.Recoil * 100f, now.Recoil * 100f, "0", true, "%");
        Row("speed", stock.Speed * 100f, now.Speed * 100f, "0", false, "%");

        void Row(string id, float before, float after, string format, bool lessIsBetter, string unit = "")
        {
            var (was, become) = (before.ToString(format) + unit, after.ToString(format) + unit);
            _stats.AddChild(new Label { Text = Loc.GetString($"gunsmith-bench-stat-{id}"), FontColorOverride = Dim });
            _stats.AddChild(new Label { Text = was });
            _stats.AddChild(new Label
            {
                Text = was == become ? "" : $"→ {become}",
                FontColorOverride = after > before != lessIsBetter ? Good : Bad,
            });
        }
    }

    private static PanelContainer Card(Control inside) => new()
    {
        PanelOverride = new StyleBoxFlat(Color.FromHex("#212b29")),
        Children = { inside },
    };

    private static EntityPrototypeView Icon(EntProtoId item)
    {
        var icon = new EntityPrototypeView { Scale = new Vector2(1.5f, 1.5f), MinSize = new Vector2(48, 48), VerticalAlignment = VAlignment.Center };
        icon.SetPrototype(item);
        return icon;
    }

    /// <summary>Every loose part in the bench, to fit or to take with you.</summary>
    private void ShowDrawer()
    {
        if (_state.Loose.Count == 0)
        {
            _parts.AddChild(new Label { Text = Loc.GetString("gunsmith-bench-drawer-empty"), FontColorOverride = Dim });
            return;
        }

        var all = new Button { Text = Loc.GetString("gunsmith-bench-take-all"), HorizontalAlignment = HAlignment.Left };
        all.OnPressed += _ => OnTakeAll?.Invoke();
        _parts.AddChild(all);

        var order = _state.Places.Select(p => p.Id).ToList();
        foreach (var loose in _state.Loose.OrderBy(l => l.Place == null ? int.MaxValue : order.IndexOf(l.Place)).ThenBy(l => ItemName(l.Item)))
        {
            var row = new BoxContainer { SeparationOverride = 8, Margin = new Thickness(6, 4) };
            row.AddChild(Icon(loose.Item));
            row.AddChild(new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                HorizontalExpand = true,
                VerticalAlignment = VAlignment.Center,
                Children =
                {
                    new Label { Text = Loc.GetString("gunsmith-bench-drawer-part", ("part", ItemName(loose.Item, loose.Match)), ("count", loose.Count)), ClipText = true },
                    new Label
                    {
                        Text = loose.Place != null ? PlaceName(loose.Place) : _state.Gun != null ? Loc.GetString("gunsmith-bench-wrong-gun") : "",
                        FontColorOverride = Dim,
                        ClipText = true,
                    },
                },
            });
            if (loose.Place != null)
            {
                var fit = new Button { Text = Loc.GetString("gunsmith-bench-drawer-fit"), VerticalAlignment = VAlignment.Center };
                fit.OnPressed += _ => OnFit?.Invoke(loose.Item, loose.Match);
                row.AddChild(fit);
            }

            var take = new Button { Text = Loc.GetString("gunsmith-bench-take"), VerticalAlignment = VAlignment.Center };
            take.OnPressed += _ => OnTake?.Invoke(loose.Item, loose.Match);
            row.AddChild(take);
            _parts.AddChild(Card(row));
        }
    }

    /// <summary>Everything that goes in the chosen place. What is fitted comes first, then what is in the drawer.</summary>
    private void ShowParts()
    {
        if (_state.Places.FirstOrDefault(p => p.Id == _place) is not { } place)
            return;

        var options = place.Options.ToList();
        if (place.Fitted is { } on && !options.Contains(on))
            options.Insert(0, on);
        foreach (var item in options.OrderBy(o => o == place.Fitted ? 0 : _state.Loose.Any(l => l.Item == o) ? 1 : 2))
        {
            if (!_prototypes.TryIndex(item, out var prototype))
                continue;

            var here = place.Fitted == item;
            var (match, grade) = here ? (place.Match, place.Grade) : (false, FitGrade.Fitted);
            var work = NeedsWork(item);
            var card = new BoxContainer { Orientation = LayoutOrientation.Vertical, HorizontalExpand = true };
            var title = ItemName(item, match);
            if (here && place.BuiltIn)
                title = Loc.GetString("gunsmith-bench-built-in", ("part", title));
            else if (here && work)
                title = Loc.GetString("gunsmith-bench-fitted-work", ("part", title), ("grade", Loc.GetString($"gun-platform-grade-{grade.ToString().ToLowerInvariant()}")));
            else if (here)
                title = Loc.GetString("gunsmith-bench-fitted", ("part", title));
            AddText(title, here ? Good : Color.White);

            var (good, bad) = GunPartText.Describe(prototype, _factory, _prototypes, match, grade);
            AddText(string.Join(". ", good), Good);
            AddText(string.Join(". ", bad), Bad);
            AddText(Loc.GetString(work ? "gunsmith-bench-needs-work" : "gunsmith-bench-no-work"), Dim);

            var buttons = new BoxContainer { SeparationOverride = 6 };
            if (here && !place.BuiltIn)
                AddButton(Loc.GetString("gunsmith-bench-take-out"), () => OnRemove?.Invoke(place.Id));
            var loose = _state.Loose.Where(l => l.Item == item && l.Place == place.Id).ToList();
            foreach (var kind in loose)
            {
                AddButton(Loc.GetString(kind.Match ? "gunsmith-bench-fit-match" : "gunsmith-bench-fit", ("count", kind.Count)),
                    () => OnFit?.Invoke(item, kind.Match));
            }

            if (!here && loose.Count == 0)
                buttons.AddChild(new Label { Text = Loc.GetString("gunsmith-bench-none"), FontColorOverride = Dim });
            card.AddChild(buttons);
            _parts.AddChild(Card(new BoxContainer { SeparationOverride = 8, Margin = new Thickness(8, 6), Children = { Icon(item), card } }));

            void AddText(string text, Color color)
            {
                if (text == "")
                    return;
                var label = new RichTextLabel { HorizontalExpand = true };
                label.SetMessage(text, defaultColor: color);
                card.AddChild(label);
            }

            void AddButton(string text, Action act)
            {
                var button = new Button { Text = text };
                button.OnPressed += _ => act();
                buttons.AddChild(button);
            }
        }
    }

    #endregion

    #region Fitting a barrel or a chamber

    public void StartJob(GunsmithFitStartMessage start)
    {
        if (_entities.GetEntity(_state.Gun) is not { } gun || !_prototypes.TryIndex(start.Part, out var part))
            return;

        _finished = false;
        _bench.Visible = false;
        _work.Visible = true;
        _job.Text = Loc.GetString("gunsmith-job-title", ("part", ItemName(part.Item)));
        _message.Text = "";
        _leave.Text = Loc.GetString("gunsmith-job-stop");
        _canvas.Start(gun, part, start.Board);
        if (start.Board.Easy)
            Say(Loc.GetString("gunsmith-job-easy"), true);
        RefreshJob();
    }

    public void ShowResult(GunsmithFitResultMessage result)
    {
        if (!_work.Visible)
            return;

        _finished = true;
        _canvas.Stop();
        RefreshJob();
        _leave.Text = Loc.GetString("gunsmith-job-back");
        if (result.Grade is { } grade)
            Say(Loc.GetString($"gunsmith-job-result-{grade.ToString().ToLowerInvariant()}", ("score", result.Score)), grade != FitGrade.Rough);
        else
            Say(Loc.GetString("gunsmith-job-ruined"), false);
    }

    private void Say(string text, bool good)
    {
        _message.Text = text;
        _message.FontColorOverride = good ? Good : Bad;
    }

    private void RefreshJob()
    {
        _lock.Visible = !_finished && _canvas.Pressing;
        if (_canvas.Board is not { } board)
            return;
        _how.Text = _finished ? ""
            : _canvas.Pressing ? Loc.GetString("gunsmith-job-how-press", ("slips", _canvas.Slips), ("max", FitBoard.MaxSlips))
            : Loc.GetString(_canvas.Pins ? "gunsmith-job-how-pins" : "gunsmith-job-how-screws", ("done", _canvas.Pulls.Count), ("total", board.Bolts), ("slips", _canvas.Slips), ("max", FitBoard.MaxSlips));
    }

    private void Leave()
    {
        _canvas.Stop();
        if (!_finished)
            OnCancel?.Invoke();
        _finished = true;
        _work.Visible = false;
        _bench.Visible = true;
    }

    #endregion
}
