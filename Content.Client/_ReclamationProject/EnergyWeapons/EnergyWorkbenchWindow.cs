using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>#Reclamation Project - the all-in-one desk: your gun on the left, parts on the right, and the soldering.</summary>
public sealed class EnergyWorkbenchWindow : FancyWindow
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private static readonly Color Good = Color.FromHex("#6fe08a");
    private static readonly Color Bad = Color.FromHex("#ff8a78");
    private static readonly Color Dim = Color.FromHex("#9aa8a2");

    public event Action<ProtoId<EnergyPartPrototype>, bool>? OnFit;
    public event Action<EnergyPartSlot>? OnRemove;
    public event Action<ProtoId<EnergyPartPrototype>, bool>? OnTake;
    public event Action? OnTakeAll;
    public event Action<ProtoId<EnergyPartPrototype>>? OnMake;
    public event Action? OnMakeGuns;
    public event Action<bool>? OnSide;
    public event Action? OnEject;
    public event Action? OnScrap;
    public event Action? OnBurn;
    public event Action? OnCancel;
    public event Action<List<List<int>>, List<float>, List<bool>, float>? OnFinish;

    private EnergyWorkbenchState _state = new();
    private EnergyPartSlot _slot = EnergyPartSlot.Lens;
    private bool _scrapSure;

    /// <summary>Showing the loose parts in the desk instead of the parts for one place on the gun.</summary>
    private bool _drawer;

    private readonly BoxContainer _bench = new() { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 12, VerticalExpand = true };
    private readonly SpriteView _gun = new() { Scale = new Vector2(6, 6), MinSize = new Vector2(330, 200), Stretch = SpriteView.StretchMode.None, OverrideDirection = Direction.South };
    private readonly Label _gunName = new() { HorizontalAlignment = HAlignment.Center };
    private readonly GridContainer _stats = new() { Columns = 3, HSeparationOverride = 16 };
    private readonly BoxContainer _slots = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 3, MinWidth = 220 };
    private readonly BoxContainer _parts = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
    private readonly BoxContainer _sides = new() { SeparationOverride = 4, Visible = false };
    private readonly Button[] _side = new Button[2];
    private readonly Button _eject;
    private readonly Button _scrap;

    private readonly BoxContainer _solder = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, Visible = false };
    private readonly Label _job = new();
    private readonly Label _how = new() { FontColorOverride = Dim };
    private readonly Label _message = new() { MinHeight = 20 };
    private readonly Label _gaugeText = new();
    private readonly SolderCanvas _board = new();
    private readonly SolderGauges _gauges = new();
    private readonly WaveCanvas _wave = new() { Visible = false };
    private readonly BoxContainer _dials = new() { Orientation = LayoutOrientation.Vertical, Visible = false };
    private readonly Slider[] _dial = new Slider[3];
    private readonly Label _match = new();
    private readonly Button _clear;
    private readonly Button _wick;
    private readonly Button _power;
    private readonly Button _lock;
    private readonly Button _leave;

    /// <summary>False while a board is being worked on.</summary>
    private bool _finished = true;

    public EnergyWorkbenchWindow()
    {
        IoCManager.InjectDependencies(this);
        Title = Loc.GetString("energy-workbench-title");
        SetSize = new Vector2(960, 660);
        MinSize = new Vector2(820, 640);

        var root = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(10) };
        ContentsContainer.AddChild(root);
        root.AddChild(_bench);
        root.AddChild(_solder);

        var left = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, MinWidth = 340 };
        left.AddChild(new PanelContainer
        {
            PanelOverride = new Robust.Client.Graphics.StyleBoxFlat(Color.FromHex("#4a5a55")),
            Children = { _gun },
        });
        left.AddChild(_gunName);
        for (var i = 0; i < 2; i++)
        {
            var plasma = i == 1;
            _side[i] = new Button { Text = Loc.GetString(plasma ? "energy-workbench-side-plasma" : "energy-workbench-side-laser"), ToggleMode = true, HorizontalExpand = true };
            _side[i].OnPressed += _ =>
            {
                RefreshSides(); // the desk says when it has switched
                OnSide?.Invoke(plasma);
            };
            _sides.AddChild(_side[i]);
        }

        left.AddChild(_sides);
        left.AddChild(_stats);
        left.AddChild(new Control { VerticalExpand = true });
        var guns = new Button { Text = Loc.GetString("energy-workbench-materials") };
        guns.OnPressed += _ => OnMakeGuns?.Invoke();
        _eject = new Button { Text = Loc.GetString("energy-workbench-eject") };
        _eject.OnPressed += _ => OnEject?.Invoke();
        _scrap = new Button { Text = Loc.GetString("energy-workbench-scrap") };
        _scrap.OnPressed += _ => Scrap();
        left.AddChild(guns);
        left.AddChild(_eject);
        left.AddChild(_scrap);
        _bench.AddChild(left);
        _bench.AddChild(_slots);
        _bench.AddChild(new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false, Children = { _parts } });

        _solder.AddChild(_job);
        _solder.AddChild(_how);
        _solder.AddChild(_board);
        _solder.AddChild(_wave);
        _solder.AddChild(_gaugeText);
        _gauges.Source = _board;
        _solder.AddChild(_gauges);
        for (var i = 0; i < 3; i++)
        {
            var slider = _dial[i] = new Slider { MinValue = 0, MaxValue = 100, MinWidth = 400, HorizontalExpand = true };
            slider.OnValueChanged += _ => _wave.Dials = new Vector3(_dial[0].Value, _dial[1].Value, _dial[2].Value);
            _dials.AddChild(new BoxContainer
            {
                SeparationOverride = 8,
                Children = { new Label { Text = Loc.GetString($"energy-solder-dial-{i}"), MinWidth = 60 }, slider },
            });
        }

        _dials.AddChild(_match);
        _solder.AddChild(_dials);
        _solder.AddChild(_message);
        _clear = Button("energy-solder-clear", _board.ClearWires);
        _wick = Button("energy-solder-wick", () => _board.Wick = !_board.Wick);
        _wick.ToggleMode = true;
        _power = Button("energy-solder-power", StartTuning);
        _lock = Button("energy-solder-lock", LockIn);
        _leave = Button("energy-solder-cancel", Leave);
        _solder.AddChild(new BoxContainer { SeparationOverride = 6, Children = { _clear, _wick, _power, _lock, _leave } });

        _board.OnChanged += RefreshSolder;
        _board.OnSay += Say;
        _board.OnBurn += () => OnBurn?.Invoke();
        Refresh();

        static Button Button(string text, Action act)
        {
            var button = new Button { Text = Loc.GetString(text) };
            button.OnPressed += _ => act();
            return button;
        }
    }

    #region Bench

    public void UpdateState(EnergyWorkbenchState state)
    {
        if (state.Gun != _state.Gun || state.Plasma != _state.Plasma)
            _slot = state.Plasma ? EnergyPartSlot.Nozzle : state.Bolts ? EnergyPartSlot.Emitter : EnergyPartSlot.Lens;
        if (state.Gun != _state.Gun)
        {
            _scrapSure = false;
            if (!_finished)
                Leave();
        }

        _state = state;
        Refresh();
    }

    private void Scrap()
    {
        if (!_scrapSure)
        {
            _scrapSure = true;
            _scrap.Text = Loc.GetString("energy-workbench-scrap-sure");
            return;
        }

        _scrapSure = false;
        _drawer = true; // to see what came out
        OnScrap?.Invoke();
    }

    private string PartName(ProtoId<EnergyPartPrototype> part, bool institute) =>
        _entities.System<EnergyWeaponSystem>().PartName(part, institute);

    private bool Fits(EnergyPartPrototype part) =>
        EnergyWeaponMath.FitsGun(part.Slot, _state.Plasma, _state.Bolts) && (!_state.Dual || EnergyWeaponMath.FitsArm(part));

    private void RefreshSides()
    {
        _sides.Visible = _state.Dual;
        _side[0].Pressed = !_state.Plasma;
        _side[1].Pressed = _state.Plasma;
    }

    private void Refresh()
    {
        RefreshSides();
        var gun = _entities.GetEntity(_state.Gun);
        var has = gun != null && _entities.EntityExists(gun);
        _gun.SetEntity(has ? gun : null);
        _gunName.Text = has ? _entities.GetComponent<MetaDataComponent>(gun!.Value).EntityName : Loc.GetString("energy-workbench-no-gun");
        _eject.Disabled = _scrap.Disabled = !has;
        _eject.Text = Loc.GetString(_state.Dual ? "energy-workbench-eject-arm" : "energy-workbench-eject");
        _scrap.Visible = !_state.Dual;
        _scrap.Text = Loc.GetString(_scrapSure ? "energy-workbench-scrap-sure" : "energy-workbench-scrap");
        _stats.RemoveAllChildren();
        _slots.RemoveAllChildren();
        _parts.RemoveAllChildren();
        if (has)
            ShowStats();

        foreach (var slot in Enum.GetValues<EnergyPartSlot>())
        {
            if (has && !EnergyWeaponMath.FitsGun(slot, _state.Plasma, _state.Bolts))
                continue;

            var fitted = _state.Fitted.GetValueOrDefault(slot);
            var name = Loc.GetString($"energy-part-slot-{slot.ToString().ToLowerInvariant()}");
            var button = new Button { ToggleMode = true, Pressed = !_drawer && slot == _slot };
            button.AddChild(new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                Children =
                {
                    new Label { Text = name },
                    new Label
                    {
                        Text = fitted == null ? Loc.GetString("energy-workbench-standard") : PartName(fitted.Part, fitted.Institute),
                        FontColorOverride = fitted == null ? Dim : Good,
                    },
                },
            });
            button.OnPressed += _ =>
            {
                _slot = slot;
                _drawer = false;
                Refresh();
            };
            _slots.AddChild(button);
        }

        var count = _state.Loose.Values.Sum(c => c.X + c.Y);
        var drawer = new Button { ToggleMode = true, Pressed = _drawer, Margin = new Thickness(0, 8, 0, 0) };
        drawer.AddChild(new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            Children =
            {
                new Label { Text = Loc.GetString("energy-workbench-drawer") },
                new Label
                {
                    Text = Loc.GetString("energy-workbench-drawer-count", ("count", count), ("max", _state.MaxParts)),
                    FontColorOverride = count == 0 ? Dim : Good,
                },
            },
        });
        drawer.OnPressed += _ =>
        {
            _drawer = true;
            Refresh();
        };
        _slots.AddChild(drawer);

        if (_drawer)
            ShowDrawer(has);
        else
            ShowParts(has);
    }

    /// <summary>Every loose part in the desk, to fit or to take with you.</summary>
    private void ShowDrawer(bool hasGun)
    {
        var loose = _state.Loose.Select(l => (Part: _prototypes.Index(l.Key), l.Value))
            .OrderBy(l => l.Part.Slot).ThenBy(l => Loc.GetString(l.Part.Name)).ToList();
        if (loose.Count == 0)
        {
            _parts.AddChild(new Label { Text = Loc.GetString("energy-workbench-drawer-empty"), FontColorOverride = Dim });
            return;
        }

        var all = new Button { Text = Loc.GetString("energy-workbench-take-all"), HorizontalAlignment = HAlignment.Left };
        all.OnPressed += _ => OnTakeAll?.Invoke();
        _parts.AddChild(all);

        foreach (var (part, count) in loose)
        {
            if (count.X > 0)
                Row(part, false, count.X);
            if (count.Y > 0)
                Row(part, true, count.Y);
        }

        void Row(EnergyPartPrototype part, bool institute, int count)
        {
            var icon = new EntityPrototypeView { Scale = new Vector2(1.5f, 1.5f), MinSize = new Vector2(48, 48), VerticalAlignment = VAlignment.Center };
            icon.SetPrototype(institute ? part.InstituteItem ?? part.Item : part.Item);
            var row = new BoxContainer { SeparationOverride = 8, Margin = new Thickness(6, 4) };
            row.AddChild(icon);
            row.AddChild(new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                HorizontalExpand = true,
                VerticalAlignment = VAlignment.Center,
                Children =
                {
                    new Label { Text = Loc.GetString("energy-workbench-drawer-part", ("part", PartName(part.ID, institute)), ("count", count)), ClipText = true },
                    new Label { Text = Loc.GetString($"energy-part-slot-{part.Slot.ToString().ToLowerInvariant()}"), FontColorOverride = Dim },
                },
            });
            if (hasGun && Fits(part))
            {
                var fit = new Button { Text = Loc.GetString("energy-workbench-drawer-fit"), VerticalAlignment = VAlignment.Center };
                fit.OnPressed += _ => OnFit?.Invoke(part.ID, institute);
                row.AddChild(fit);
            }

            var take = new Button { Text = Loc.GetString("energy-workbench-take"), VerticalAlignment = VAlignment.Center };
            take.OnPressed += _ => OnTake?.Invoke(part.ID, institute);
            row.AddChild(take);
            _parts.AddChild(new PanelContainer
            {
                PanelOverride = new Robust.Client.Graphics.StyleBoxFlat(Color.FromHex("#212b29")),
                Children = { row },
            });
        }
    }

    private void ShowStats()
    {
        Row(_state.Stuns ? "stun" : "damage", _state.Stock.Damage, _state.Now.Damage, "0.#", false);
        Row("rate", _state.Stock.FireRate, _state.Now.FireRate, "0.##", false);
        Row(_state.Stuns ? "stun-second" : "dps", _state.Stock.Damage * _state.Stock.FireRate, _state.Now.Damage * _state.Now.FireRate, "0", false);
        Row("shots", _state.Stock.Shots, _state.Now.Shots, "0", false);
        Row("spread", 100f, _state.Now.Spread * 100f, "0", true, "%");
        Row("speed", 100f, _state.Now.Speed * 100f, "0", false, "%");

        _stats.AddChild(new Label { Text = Loc.GetString("energy-workbench-stat-overheat"), FontColorOverride = Dim });
        _stats.AddChild(new Label());
        _stats.AddChild(new Label
        {
            Text = _state.Now.OverheatTime is { } time
                ? Loc.GetString("energy-workbench-overheat-after", ("seconds", time.ToString("0.#")))
                : Loc.GetString("energy-workbench-overheat-never"),
            FontColorOverride = _state.Now.OverheatTime == null ? null : Bad,
        });

        void Row(string id, float stock, float now, string format, bool lessIsBetter, string unit = "")
        {
            var (before, after) = (stock.ToString(format) + unit, now.ToString(format) + unit);
            _stats.AddChild(new Label { Text = Loc.GetString($"energy-workbench-stat-{id}"), FontColorOverride = Dim });
            _stats.AddChild(new Label { Text = before });
            _stats.AddChild(new Label
            {
                Text = before == after ? "" : $"→ {after}",
                FontColorOverride = now > stock != lessIsBetter ? Good : Bad,
            });
        }
    }

    private void ShowParts(bool hasGun)
    {
        foreach (var part in _prototypes.EnumeratePrototypes<EnergyPartPrototype>().Where(p => p.Slot == _slot && (!_state.Dual || EnergyWeaponMath.FitsArm(p))).OrderBy(p => Loc.GetString(p.Name)))
        {
            var loose = _state.Loose.GetValueOrDefault(part.ID);
            var fitted = _state.Fitted.GetValueOrDefault(part.Slot);
            var here = fitted?.Part == part.ID ? fitted : null;
            var institute = here?.Institute ?? false;
            var card = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(8, 6) };
            var title = PartName(part.ID, institute);
            if (here != null && part.Joints > 0)
                title = Loc.GetString("energy-workbench-fitted-solder", ("part", title), ("grade", Loc.GetString($"energy-solder-grade-{here.Grade.ToString().ToLowerInvariant()}")));
            else if (here != null)
                title = Loc.GetString("energy-workbench-fitted", ("part", title));
            card.AddChild(new Label { Text = title, FontColorOverride = here == null ? null : Good });

            var (good, bad) = EnergyWeaponMath.Describe(part, institute, here?.Grade ?? SolderGrade.Good, here?.Director ?? false);
            AddText(string.Join(". ", good), Good);
            AddText(string.Join(". ", bad), Bad);
            AddText(Loc.GetString(part.Joints > 0 ? "energy-workbench-needs-solder" : "energy-workbench-no-solder"), Dim);

            var buttons = new BoxContainer { SeparationOverride = 6 };
            if (here != null)
                AddButton(Loc.GetString("energy-workbench-take-out"), false, () => OnRemove?.Invoke(part.Slot));
            if (loose.X > 0)
                AddButton(Loc.GetString("energy-workbench-fit", ("count", loose.X)), !hasGun, () => OnFit?.Invoke(part.ID, false));
            if (loose.Y > 0)
                AddButton(Loc.GetString("energy-workbench-fit-institute", ("count", loose.Y)), !hasGun, () => OnFit?.Invoke(part.ID, true));
            AddButton(Loc.GetString("energy-workbench-make"), !_state.CanMake.Contains(part.ID), () => OnMake?.Invoke(part.ID),
                MaterialsText(part));
            card.AddChild(buttons);
            _parts.AddChild(new PanelContainer
            {
                PanelOverride = new Robust.Client.Graphics.StyleBoxFlat(Color.FromHex("#212b29")),
                Children = { card },
            });

            void AddText(string text, Color color)
            {
                if (text == "")
                    return;
                var label = new RichTextLabel { HorizontalExpand = true };
                label.SetMessage(text, defaultColor: color);
                card.AddChild(label);
            }

            void AddButton(string text, bool disabled, Action act, string? tip = null)
            {
                var button = new Button { Text = text, Disabled = disabled, ToolTip = tip };
                button.OnPressed += _ => act();
                buttons.AddChild(button);
            }
        }
    }

    /// <summary>"2 x copper" for the tooltip of Make.</summary>
    private string MaterialsText(EnergyPartPrototype part)
    {
        if (!_prototypes.TryIndex<Content.Shared.Research.Prototypes.LatheRecipePrototype>(part.Item, out var recipe))
            return "";

        return string.Join("\n", recipe.Materials.Select(m =>
        {
            var material = _prototypes.Index(m.Key);
            var volume = _entities.System<Content.Shared.Materials.SharedMaterialStorageSystem>().GetSheetVolume(material);
            return Loc.GetString("energy-workbench-material", ("amount", (m.Value / (float) volume).ToString("0.#")), ("material", Loc.GetString(material.Name)));
        }));
    }

    #endregion

    #region Soldering

    public void StartSolder(EnergySolderStartMessage start)
    {
        _finished = false;
        _bench.Visible = false;
        _solder.Visible = true;
        _board.Visible = _gauges.Visible = _gaugeText.Visible = true;
        _wave.Visible = _dials.Visible = false;
        var part = _prototypes.Index(start.Part);
        _job.Text = Loc.GetString("energy-solder-job", ("part", PartName(start.Part, start.Institute)));
        _message.Text = "";
        _wave.Board = start.Board;
        HoldWave(false);
        _wave.Wave = part.Color ?? Color.FromHex("#6fe08a");
        _dial[0].Value = 10;
        _dial[1].Value = 20;
        _dial[2].Value = 50;
        _wick.Pressed = false;
        _leave.Text = Loc.GetString("energy-solder-cancel");
        _board.Start(start.Board);
        if (start.Board.Easy)
            Say(Loc.GetString("energy-solder-easy"), true);
        RefreshSolder();
    }

    public void ShowResult(EnergySolderResultMessage result)
    {
        if (!_solder.Visible)
            return;

        _finished = true;
        _board.Locked = true;
        _board.Rest();
        RefreshSolder();
        _leave.Text = Loc.GetString("energy-solder-back");
        if (result.Grade is { } grade)
            Say(Loc.GetString($"energy-solder-result-{grade.ToString().ToLowerInvariant()}", ("score", result.Score)), grade != SolderGrade.Messy);
        else
            Say(Loc.GetString("energy-solder-ruined"), false);
    }

    private void Say(string text, bool good)
    {
        _message.Text = text;
        _message.FontColorOverride = good ? Good : Bad;
    }

    private void RefreshSolder()
    {
        if (_board.Board is not { } board)
            return;

        var tuning = _wave.Visible;
        _clear.Visible = !_board.Soldering && !_finished;
        _wick.Visible = _power.Visible = _board.Soldering && !tuning && !_finished;
        _gauges.Visible = _gaugeText.Visible = _board.Soldering && !tuning && !_finished;
        _lock.Visible = tuning && !_finished;
        _power.Disabled = !_board.AllSoldered;
        _how.Text = _finished ? ""
            : tuning ? Loc.GetString("energy-solder-how-tune")
            : _board.Soldering ? Loc.GetString("energy-solder-how-solder", ("burns", _board.Burns), ("max", SolderBoard.MaxBurns),
                ("good", _board.Pads.Count(p => _board.Judge(p) == SolderJoint.Good)), ("total", _board.Pads.Count))
            : Loc.GetString("energy-solder-how-wire", ("done", Enumerable.Range(0, board.Wires.Count).Count(_board.Wired)),
                ("total", board.Wires.Count), ("left", board.Spool - _board.WireUsed));
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!_solder.Visible || _finished)
            return;

        if (_wave.Visible)
        {
            _match.Text = Loc.GetString("energy-solder-match", ("percent", (int) _wave.Match));
            return;
        }

        _power.Disabled = !_board.AllSoldered;
        _gaugeText.Text = _board.Current is not { } pad ? Loc.GetString("energy-solder-heat-none")
            : Loc.GetString(pad.Heat < SolderBoard.MeltHeat ? "energy-solder-heat-low" : pad.Heat < SolderBoard.HotHeat ? "energy-solder-heat-good" : "energy-solder-heat-high",
                ("heat", (int) pad.Heat)) + (_board.Dirt > 0.6f ? " " + Loc.GetString("energy-solder-dirty") : "");
    }

    private void StartTuning()
    {
        if (!_board.AllSoldered)
            return;
        _board.Rest();
        _board.Locked = true;
        _board.Visible = false;
        _wave.Visible = _dials.Visible = true;
        Say(Loc.GetString("energy-solder-powered"), true);
        RefreshSolder();
    }

    private void LockIn()
    {
        var match = _wave.Match;
        if (match < SolderBoard.MinMatch)
        {
            _board.AddBurn(Loc.GetString("energy-solder-bad-match", ("percent", (int) match)));
            return;
        }

        _lock.Visible = false;
        HoldWave(true);
        OnFinish?.Invoke(_board.Routes, _board.Pads.Select(p => p.Solder).ToList(), _board.Pads.Select(p => p.Cold).ToList(), match);
    }

    /// <summary>Locked in: both waves stop where they were and the dials let go.</summary>
    private void HoldWave(bool hold)
    {
        _wave.Held = hold;
        foreach (var dial in _dial)
            dial.Disabled = hold;
    }

    private void Leave()
    {
        _board.Rest();
        if (!_finished)
            OnCancel?.Invoke();
        _finished = true;
        _solder.Visible = false;
        _bench.Visible = true;
    }

    #endregion
}
