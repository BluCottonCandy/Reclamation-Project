using System.Linq;
using System.Numerics;
using Content.Client.Research;
using Content.Client.Resources;
using Content.Client.Stylesheets;
using Robust.Client.ResourceManagement;
using Content.Client.UserInterface.Controls;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.ScribeResearch;

public class ScribeResearchWindow : FancyWindow
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IPlayerManager _players = default!;

    public event Action<string>? OnPurchase;
    public event Action? OnSelectServer;

    private readonly ScribeResearchGraph _tree = new();
    private readonly string _pointsKey;
    private readonly Label _points = new();
    private readonly Label _project = new();
    private readonly RichTextLabel _details = new();
    private readonly ScribeBubbleButton _purchase = new();
    private readonly TextureRect _projectIcon = new() { CanShrink = true, Stretch = TextureRect.StretchMode.KeepAspectCentered };
    private string _discipline = "BoSSalvage";
    private TechnologyPrototype? _selected;
    private EntityUid _terminal;
    private ResearchConsoleBoundInterfaceState? _state;

    public ScribeResearchWindow() : this(false) { }

    protected ScribeResearchWindow(bool militia)
    {
        IoCManager.InjectDependencies(this);
        _pointsKey = militia ? "mm-support-total" : "bos-scribe-tree-points";
        Title = Loc.GetString(militia ? "mm-settlement-title" : "bos-scribe-tree-title");
        MinSize = new Vector2(470, 375);
        SetSize = new Vector2(820, 570);

        var mask = IoCManager.Resolve<IResourceCache>().GetTexture("/Textures/Interface/Nano/rounded_button.svg.96dpi.png");
        _tree.SetStyles(mask);
        var badge = new ScribeBubbleStyle(mask, "#223C38", "#587B6C", 16, 13, 4);
        var button = new ScribeBubbleStyle(mask, "#32484B", "#668082", 16, 14, 5);
        var well = new ScribeBubbleStyle(mask, "#17252A", "#364B50", 18, 7, 6);
        var detail = new ScribeBubbleStyle(mask, "#26363A", "#53696A", 17, 12, 7);
        _purchase.StyleBoxOverride = new ScribeBubbleStyle(mask, "#735638", "#D8AE74", 16, 14, 5);
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 7,
            Margin = new Thickness(8), VerticalExpand = true,
        };
        ContentsContainer.AddChild(body);
        var header = new BoxContainer();
        _points.FontColorOverride = Color.FromHex("#C3E7CE");
        header.AddChild(new PanelContainer { PanelOverride = badge, Children = { _points } });
        header.AddChild(new Control { HorizontalExpand = true });
        var server = new ScribeBubbleButton { Text = Loc.GetString("research-console-menu-server-selection-button"), StyleBoxOverride = button };
        server.OnPressed += _ => OnSelectServer?.Invoke();
        header.AddChild(server);
        body.AddChild(header);

        var paths = new BoxContainer { SeparationOverride = 6 };
        var group = new ButtonGroup();
        if (militia)
        {
            _discipline = "MilitiaEquipment";
            AddPath("MilitiaEquipment", "mm-equipment-tab");
            AddPath("MilitiaSettlement", "mm-settlement-tab");
            AddPath("MilitiaInfrastructure", "mm-infrastructure");
        }
        else
        {
            AddPath("BoSSalvage", "bos-scribe-path-equipment");
            AddPath("BoSFieldDefense", "bos-scribe-path-defense");
            AddPath("BoSExpeditionPower", "bos-scribe-path-power");
        }
        body.AddChild(paths);

        void AddPath(string discipline, string label)
        {
            var tab = new Button
            {
                Text = Loc.GetString(label), ToggleMode = true, Group = group, Pressed = _discipline == discipline,
            };
            tab.OnPressed += _ =>
            {
                _discipline = discipline;
                BuildTree();
                if (_state != null)
                    Refresh(_terminal, _state);
            };
            paths.AddChild(tab);
        }

        var scroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true };
        scroll.AddChild(_tree);
        body.AddChild(new PanelContainer { PanelOverride = well, VerticalExpand = true, Children = { scroll } });

        var details = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        body.AddChild(new PanelContainer { PanelOverride = detail, Children = { details } });
        var footer = new BoxContainer { SeparationOverride = 8 };
        var medallion = new PanelContainer
        {
            PanelOverride = new ScribeBubbleStyle(mask, "#1A292D", "#657875", 17, 4, 4),
            SetSize = new Vector2(36), VerticalAlignment = VAlignment.Center,
            Children = { _projectIcon },
        };
        footer.AddChild(medallion);
        _project.AddStyleClass(StyleBase.StyleClassLabelHeading);
        _project.HorizontalExpand = true;
        _project.ClipText = true;
        footer.AddChild(_project);
        _purchase.Disabled = true;
        _purchase.OnPressed += _ =>
        {
            if (_selected != null)
                OnPurchase?.Invoke(_selected.ID);
        };
        footer.AddChild(_purchase);
        details.AddChild(footer);
        var detailScroll = new ScrollContainer { MinHeight = 102, MaxHeight = 102, HScrollEnabled = false };
        detailScroll.AddChild(_details);
        details.AddChild(detailScroll);
        BuildTree();
    }

    public void BuildTree()
    {
        var projects = _prototypes.EnumeratePrototypes<TechnologyPrototype>()
            .Where(t => t.Discipline == _discipline && !t.Hidden).ToArray();
        _selected = projects.FirstOrDefault(t => t.ID == _selected?.ID) ??
                    projects.OrderBy(t => t.Cost).FirstOrDefault();
        _tree.Build(projects, _entities.System<SpriteSystem>(), tech =>
        {
            _selected = tech;
            if (_state != null)
                Refresh(_terminal, _state);
        });
    }

    public void Refresh(EntityUid terminal, ResearchConsoleBoundInterfaceState state)
    {
        _terminal = terminal;
        _state = state;
        var research = _entities.System<ResearchSystem>();
        _entities.TryGetComponent<TechnologyDatabaseComponent>(terminal, out var db);
        var online = db != null && research.SupportsDiscipline(db, _discipline) && state.SoftCapMultiplier > 0;
        _points.Text = online ? Loc.GetString(_pointsKey, ("points", state.Points)) :
            Loc.GetString("bos-scribe-tree-offline");
        var eligible = online ? research.GetAvailableTechnologies(terminal, db).Select(t => t.ID).ToHashSet() : new HashSet<string>();
        _tree.SetStatus(db?.UnlockedTechnologies, eligible, _selected?.ID);
        if (_selected == null)
            return;

        var cost = (int) (_selected.Cost * (online ? state.SoftCapMultiplier : 1));
        var unlocked = research.IsTechnologyUnlocked(terminal, _selected, db);
        var hasAccess = _players.LocalEntity is {} user &&
            (!_entities.TryGetComponent<AccessReaderComponent>(terminal, out var access) ||
             _entities.System<AccessReaderSystem>().IsAllowed(user, terminal, access));
        _project.Text = Loc.GetString(_selected.Name);
        _projectIcon.Texture = _entities.System<SpriteSystem>().Frame0(_selected.Icon);
        _details.SetMessage(research.GetTechnologyDescription(_selected, includeCost: false, includeTier: false,
            includePrereqs: true, databaseComponent: db));
        _purchase.Text = unlocked ? Loc.GetString("bos-scribe-tree-complete") :
            Loc.GetString("bos-scribe-tree-buy", ("cost", cost));
        _purchase.Disabled = !online || !hasAccess || unlocked || !eligible.Contains(_selected.ID) || state.Points < cost;
        _purchase.ToolTip = !online ? Loc.GetString("bos-scribe-tree-offline") :
            !hasAccess ? Loc.GetString("research-console-no-access-popup") :
            !unlocked && !eligible.Contains(_selected.ID) ? Loc.GetString("bos-scribe-tree-locked") :
            !unlocked && state.Points < cost ? Loc.GetString("bos-scribe-tree-short", ("points", cost - state.Points)) : null;
    }
}

public sealed class SettlementResearchWindow() : ScribeResearchWindow(true);
