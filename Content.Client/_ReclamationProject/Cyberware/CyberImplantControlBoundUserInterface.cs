// #Reclamation Project - augments: the Director's Implant Control window.
using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Cyberware;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Cyberware;

[UsedImplicitly]
public sealed class CyberImplantControlBoundUserInterface : BoundUserInterface
{
    private CyberImplantControlWindow? _window;

    public CyberImplantControlBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CyberImplantControlWindow>();
        _window.OnToggle += (aug, off) => SendMessage(new CyberImplantControlToggleMessage(aug, off));
        _window.OnAll += (body, off) => SendMessage(new CyberImplantControlAllMessage(body, off));
        _window.OnRefresh += () => SendMessage(new CyberImplantControlRefreshMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is CyberImplantControlState s)
            _window?.Update(s);
    }
}

public sealed class CyberImplantControlWindow : DefaultWindow
{
    public event Action<NetEntity, bool>? OnToggle;
    public event Action<NetEntity, bool>? OnAll;
    public event Action? OnRefresh;

    private readonly LineEdit _search;
    private readonly Label _count;
    private readonly BoxContainer _list;
    private readonly BoxContainer _log;
    private CyberImplantControlState? _last;

    public CyberImplantControlWindow()
    {
        Title = Loc.GetString("cyber-control-title");
        MinSize = new Vector2(520, 520);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        var top = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _search = new LineEdit { PlaceHolder = Loc.GetString("cyber-control-search"), HorizontalExpand = true };
        _search.OnTextChanged += _ => Rebuild();
        var refresh = new Button { Text = Loc.GetString("cyber-control-refresh") };
        refresh.OnPressed += _ => OnRefresh?.Invoke();
        top.AddChild(_search);
        top.AddChild(refresh);
        root.AddChild(top);

        _count = new Label();
        root.AddChild(_count);

        _list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        root.AddChild(new ScrollContainer { VerticalExpand = true, HScrollEnabled = false, Children = { _list } });

        root.AddChild(new Label { Text = Loc.GetString("cyber-control-log-title") });
        _log = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        root.AddChild(new ScrollContainer { MinSize = new Vector2(0, 110), HScrollEnabled = false, Children = { _log } });

        Contents.AddChild(root);
    }

    public void Update(CyberImplantControlState state)
    {
        _last = state;
        Rebuild();
    }

    private void Rebuild()
    {
        _list.RemoveAllChildren();
        _log.RemoveAllChildren();
        if (_last == null)
            return;

        var filter = _search.Text.Trim();
        var people = _last.Entries
            .Where(e => filter.Length == 0 || e.Person.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(e => e.Body)
            .ToList();

        _count.Text = Loc.GetString("cyber-control-count",
            ("people", people.Count), ("implants", people.Sum(p => p.Count())));

        foreach (var person in people)
        {
            var first = person.First();
            var header = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
            header.AddChild(new Label { Text = first.Person, HorizontalExpand = true, StyleClasses = { "LabelHeading" } });
            var body = first.Body;
            var offAll = new Button { Text = Loc.GetString("cyber-control-all-off") };
            offAll.OnPressed += _ => OnAll?.Invoke(body, true);
            var onAll = new Button { Text = Loc.GetString("cyber-control-all-on") };
            onAll.OnPressed += _ => OnAll?.Invoke(body, false);
            header.AddChild(offAll);
            header.AddChild(onAll);
            _list.AddChild(header);

            foreach (var entry in person)
            {
                var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
                var status = entry.Broken ? Loc.GetString("cyber-control-status-broken")
                    : entry.SignalLost ? Loc.GetString("cyber-control-status-lost")
                    : entry.ShutDown ? Loc.GetString("cyber-control-status-off")
                    : Loc.GetString("cyber-control-status-on");
                row.AddChild(new Label { Text = "    " + entry.AugmentName, HorizontalExpand = true });
                row.AddChild(new Label { Text = status, MinWidth = 110 });
                var aug = entry.Augment;
                var off = !entry.ShutDown;
                var button = new Button
                {
                    Text = Loc.GetString(entry.ShutDown ? "cyber-control-turn-on" : "cyber-control-shut-off"),
                    Disabled = entry.SignalLost || entry.Broken,
                    MinWidth = 90,
                };
                button.OnPressed += _ => OnToggle?.Invoke(aug, off);
                row.AddChild(button);
                _list.AddChild(row);
            }
        }

        foreach (var line in _last.Log.AsEnumerable().Reverse())
            _log.AddChild(new Label { Text = line });
    }
}
