// #Reclamation Project - augments: the Augment chamber window. The patient's augment screen on top (the same
// screen as the bio-monitor's AUGMENTS button), and below it everything in the chamber with an Install button
// for each, plus Install all.
using System.Numerics;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Shared._ReclamationProject.Cyberware;
using JetBrains.Annotations;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Cyberware;

[UsedImplicitly]
public sealed class CyberChamberBoundUserInterface : BoundUserInterface
{
    private CyberChamberWindow? _window;

    public CyberChamberBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        BioMonitorColors.SetTheme(true); // Institute machine
        _window = this.CreateWindow<CyberChamberWindow>();
        _window.OnInstall += item => SendMessage(new CyberChamberInstallMessage(item));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is CyberChamberState s)
            _window?.Update(s, EntMan.System<SpriteSystem>());
    }
}

public sealed class CyberChamberWindow : DefaultWindow
{
    /// <summary>Null = install everything inside.</summary>
    public event Action<NetEntity?>? OnInstall;

    private readonly AugmentScreenStage _stage = new();
    private readonly ScrollContainer _stageScroll;
    private readonly Label _noPatient;
    private readonly Label _working;
    private readonly BoxContainer _items;
    private readonly Button _installAll;

    public CyberChamberWindow()
    {
        Title = Loc.GetString("cyber-chamber-window-title");
        MinSize = new Vector2(600, 560);
        SetSize = new Vector2(880, 900);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };

        _noPatient = new Label { Text = Loc.GetString("cyber-chamber-window-no-patient"), Visible = false };
        root.AddChild(_noPatient);

        _stageScroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, HorizontalExpand = true, MinHeight = 320 };
        _stageScroll.AddChild(_stage);
        root.AddChild(_stageScroll);

        var head = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        head.AddChild(new Label
        {
            Text = Loc.GetString("cyber-chamber-window-contents"),
            HorizontalExpand = true,
            StyleClasses = { "LabelHeading" },
        });
        _installAll = new Button { Text = Loc.GetString("cyber-chamber-window-install-all") };
        _installAll.OnPressed += _ => OnInstall?.Invoke(null);
        head.AddChild(_installAll);
        root.AddChild(head);

        _working = new Label { Text = Loc.GetString("cyber-chamber-window-working"), Visible = false, FontColorOverride = Color.FromHex("#7FD3F0") };
        root.AddChild(_working);

        var listScroll = new ScrollContainer { HScrollEnabled = false, MinHeight = 160, MaxHeight = 260 };
        _items = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        listScroll.AddChild(_items);
        root.AddChild(listScroll);

        Contents.AddChild(root);
    }

    public void Update(CyberChamberState state, SpriteSystem sprites)
    {
        var hasPatient = state.Patient != null;
        _noPatient.Visible = !hasPatient;
        _stageScroll.Visible = hasPatient;
        if (state.Patient is { } patient)
            _stage.SetState(patient);

        _working.Visible = state.Working;

        _items.RemoveAllChildren();
        if (state.Items.Count == 0)
            _items.AddChild(new Label { Text = Loc.GetString("cyber-chamber-empty") });

        var installable = 0;
        foreach (var entry in state.Items)
        {
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };

            if (entry.Prototype is { } proto)
            {
                row.AddChild(new TextureRect
                {
                    Texture = sprites.GetPrototypeIcon(proto).Default,
                    TextureScale = new Vector2(2f, 2f),
                    Stretch = TextureRect.StretchMode.KeepCentered,
                    MinSize = new Vector2(64, 64),
                });
            }

            var text = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true, VerticalAlignment = VAlignment.Center };
            text.AddChild(new Label { Text = entry.Name });
            if (entry.Reason is { } reason)
                text.AddChild(new Label { Text = reason, FontColorOverride = Color.FromHex("#e07a5f") });
            row.AddChild(text);

            var install = new Button
            {
                Text = Loc.GetString("cyber-chamber-window-install"),
                Disabled = !entry.CanInstall || state.Working,
                VerticalAlignment = VAlignment.Center,
            };
            var item = entry.Item;
            install.OnPressed += _ => OnInstall?.Invoke(item);
            row.AddChild(install);

            if (entry.CanInstall)
                installable++;

            _items.AddChild(row);
        }

        _installAll.Disabled = installable < 2 || state.Working;
    }
}
