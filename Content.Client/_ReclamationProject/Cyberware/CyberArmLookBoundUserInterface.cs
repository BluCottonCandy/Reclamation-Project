// #Reclamation Project - the window to pick how an arm gun looks.
using System.Linq;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Humanoid;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.Cyberware;

[UsedImplicitly]
public sealed class CyberArmLookBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CyberArmLookWindow? _window;
    private NetEntity _augment;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CyberArmLookWindow>();
        _window.OnSave += (look, metal, light) => SendMessage(new CyberArmLookSaveMessage(_augment, look, metal, light));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not CyberArmLookState s)
            return;

        _augment = s.Augment;
        _window?.Load(s, EntMan.TryGetComponent<HumanoidAppearanceComponent>(Owner, out var looks) ? looks.SkinColor : null);
    }
}

public sealed class CyberArmLookWindow : DefaultWindow
{
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public event Action<ProtoId<CyberArmLookPrototype>, Color?, Color?>? OnSave;

    public readonly List<Button> Looks = new();
    public readonly Button Save;
    public readonly Button OwnColours;
    public readonly ColorSelectorSliders Metal;
    public readonly ColorSelectorSliders Light;
    public readonly ArmLookPreview Preview;

    private readonly GridContainer _list;
    private bool _laser;
    private Color _skin = new(224, 172, 132);
    private string _look = "OpenArm";
    private Color? _metal;
    private Color? _light;

    public CyberArmLookWindow()
    {
        IoCManager.InjectDependencies(this);
        MinSize = new Vector2(720, 520);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 10 };
        _list = new GridContainer { Columns = 2 };
        root.AddChild(_list);

        var right = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
        Preview = new ArmLookPreview(7, true) { HorizontalAlignment = HAlignment.Center };
        right.AddChild(Preview);

        right.AddChild(new Label { Text = Loc.GetString("cyber-arm-look-metal"), StyleClasses = { "LabelHeading" } });
        Metal = new ColorSelectorSliders { SelectorType = ColorSelectorSliders.ColorSelectorType.Hsv };
        Metal.OnColorChanged += c => { _metal = c; Redraw(); };
        right.AddChild(Metal);

        right.AddChild(new Label { Text = Loc.GetString("cyber-arm-look-light"), StyleClasses = { "LabelHeading" } });
        Light = new ColorSelectorSliders { SelectorType = ColorSelectorSliders.ColorSelectorType.Hsv };
        Light.OnColorChanged += c => { _light = c; Redraw(); };
        right.AddChild(Light);

        var buttons = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        OwnColours = new Button { Text = Loc.GetString("cyber-arm-look-own-colours"), HorizontalExpand = true };
        OwnColours.OnPressed += _ => Pick(_look);
        Save = new Button { Text = Loc.GetString("cyber-arm-look-save"), HorizontalExpand = true, StyleClasses = { "ButtonColorGreen" } };
        Save.OnPressed += _ => OnSave?.Invoke(_look, _metal, _light);
        buttons.AddChild(OwnColours);
        buttons.AddChild(Save);
        right.AddChild(buttons);
        root.AddChild(right);
        Contents.AddChild(root);
    }

    public void Load(CyberArmLookState state, Color? skin)
    {
        _laser = state.Laser;
        _skin = skin ?? _skin;
        _look = state.Look;
        _metal = state.Metal;
        _light = state.Light;
        Title = Loc.GetString(_laser ? "cyber-arm-look-title-laser" : "cyber-arm-look-title-rifle");

        _list.RemoveAllChildren();
        Looks.Clear();
        var group = new ButtonGroup();
        foreach (var look in _proto.EnumeratePrototypes<CyberArmLookPrototype>().OrderBy(l => l.Order))
        {
            var id = look.ID;
            var button = new Button { ToggleMode = true, Group = group, Pressed = id == _look, Name = id };
            var card = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
            var small = new ArmLookPreview(4, false) { HorizontalAlignment = HAlignment.Center };
            small.Set(id, _laser, look.Metal, look.Light(_laser), _skin);
            card.AddChild(small);
            card.AddChild(new Label { Text = Loc.GetString(look.Name), HorizontalAlignment = HAlignment.Center });
            button.AddChild(card);
            button.OnPressed += _ => Pick(id);
            _list.AddChild(button);
            Looks.Add(button);
        }

        ShowColours();
    }

    /// <summary>A new look starts with its own colours.</summary>
    private void Pick(string look)
    {
        _look = look;
        _metal = null;
        _light = null;
        ShowColours();
    }

    private void ShowColours()
    {
        if (!_proto.TryIndex<CyberArmLookPrototype>(_look, out var look))
            return;

        Metal.Color = _metal ?? look.Metal;
        Light.Color = _light ?? look.Light(_laser);
        Redraw();
    }

    private void Redraw()
    {
        if (_proto.TryIndex<CyberArmLookPrototype>(_look, out var look))
            Preview.Set(_look, _laser, _metal ?? look.Metal, _light ?? look.Light(_laser), _skin);
    }
}

/// <summary>A close-up of the right arm, from the front and (when there is room) from the side.</summary>
public sealed class ArmLookPreview : Control
{
    private static readonly string[] Body = { "torso_m", "r_arm", "r_hand" };
    private const string BodyRsi = "/Textures/Mobs/Species/Human/parts.rsi";

    private readonly IResourceCache _cache = IoCManager.Resolve<IResourceCache>();
    private readonly int _zoom;
    private readonly bool _side;
    private string _look = string.Empty;
    private bool _laser;
    private Color _metal;
    private Color _light;
    private Color _skin;

    /// <summary>The bit of the 32 by 32 sprite that shows.</summary>
    private static readonly UIBox2 Front = new(4, 7, 22, 24);
    private static readonly UIBox2 Side = new(7, 7, 25, 24);

    public ArmLookPreview(int zoom, bool side)
    {
        _zoom = zoom;
        _side = side;
        RectClipContent = true;
        MouseFilter = MouseFilterMode.Ignore;
        SetSize = new Vector2(Front.Width * zoom * (side ? 2 : 1) + (side ? 8 : 0), Front.Height * zoom);
    }

    public void Set(string look, bool laser, Color metal, Color light, Color skin) =>
        (_look, _laser, _metal, _light, _skin) = (look, laser, metal, light, skin);

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (_look.Length == 0)
            return;

        DrawFrom(handle, Front, RsiDirection.South, 0f);
        if (_side)
            DrawFrom(handle, Side, RsiDirection.East, Front.Width * _zoom + 8);
    }

    private void DrawFrom(DrawingHandleScreen handle, UIBox2 crop, RsiDirection direction, float x)
    {
        var target = UIBox2.FromDimensions(new Vector2(x, 0f) * UIScale, crop.Size * _zoom * UIScale);
        handle.DrawRect(target, new Color(0.17f, 0.2f, 0.21f));
        foreach (var part in Body)
            Layer(BodyRsi, part, _skin);
        foreach (var layer in CyberArmLookPrototype.Layers)
        {
            Layer(CyberArmLookPrototype.Rsi, CyberArmLookPrototype.State(_look, _laser, layer, false),
                layer switch { "metal" => _metal, "light" => _light, _ => Color.White });
        }

        void Layer(string rsi, string state, Color colour)
        {
            if (_cache.GetResource<RSIResource>(rsi).RSI.TryGetState(state, out var found))
                handle.DrawTextureRectRegion(found.GetFrame(direction, 0), target, crop, colour);
        }
    }
}
