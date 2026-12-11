// #Reclamation Project - augments: the Loading Panel window.
using System.Numerics;
using Content.Shared._ReclamationProject.Cyberware;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Cyberware;

[UsedImplicitly]
public sealed class CyberLoadingPanelBoundUserInterface : BoundUserInterface
{
    private CyberLoadingPanelWindow? _window;

    public CyberLoadingPanelBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CyberLoadingPanelWindow>();
        _window.OnLoad += target => SendMessage(new CyberLoadingLoadMessage(target));
        _window.OnEject += (target, slot) => SendMessage(new CyberLoadingEjectMessage(target, slot));
        _window.OnOpenInventory += target => SendMessage(new CyberLoadingOpenMessage(target));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is CyberLoadingPanelState s)
            _window?.Update(s);
    }
}

public sealed class CyberLoadingPanelWindow : DefaultWindow
{
    public event Action<NetEntity>? OnLoad;
    public event Action<NetEntity>? OnOpenInventory;
    public event Action<NetEntity, string>? OnEject;

    private readonly Label _held;
    private readonly BoxContainer _list;

    public CyberLoadingPanelWindow()
    {
        Title = Loc.GetString("cyber-loading-title");
        MinSize = new Vector2(380, 300);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        _held = new Label();
        root.AddChild(_held);
        _list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        scroll.AddChild(_list);
        root.AddChild(scroll);
        Contents.AddChild(root);
    }

    public void Update(CyberLoadingPanelState state)
    {
        _held.Text = state.Held is { } held
            ? Loc.GetString("cyber-loading-held", ("item", held))
            : Loc.GetString("cyber-loading-held-none");

        _list.RemoveAllChildren();
        if (state.Entries.Count == 0)
        {
            _list.AddChild(new Label { Text = Loc.GetString("cyber-loading-none") });
            return;
        }

        foreach (var entry in state.Entries)
        {
            var card = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
            var head = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
            head.AddChild(new Label { Text = entry.Name, HorizontalExpand = true, StyleClasses = { "LabelHeading" } });
            var target = entry.Target;
            // #Reclamation Project - the arm rifle opens its 6-slot ammo inventory instead of loading from your hand
            var load = entry.Opens
                ? new Button { Text = Loc.GetString("cyber-loading-open") }
                : new Button { Text = Loc.GetString("cyber-loading-load"), Disabled = state.Held == null };
            if (entry.Opens)
                load.OnPressed += _ => OnOpenInventory?.Invoke(target);
            else
                load.OnPressed += _ => OnLoad?.Invoke(target);
            head.AddChild(load);
            card.AddChild(head);

            if (entry.Ammo is { } ammo)
                card.AddChild(new Label { Text = Loc.GetString("cyber-loading-ammo", ("ammo", ammo)) });

            foreach (var slot in entry.Slots)
            {
                var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
                row.AddChild(new Label
                {
                    Text = $"{slot.Label}: {slot.Content ?? Loc.GetString("cyber-loading-empty")}",
                    HorizontalExpand = true,
                });
                var eject = new Button { Text = Loc.GetString("cyber-loading-eject"), Disabled = slot.Content == null };
                var slotId = slot.Id;
                eject.OnPressed += _ => OnEject?.Invoke(target, slotId);
                row.AddChild(eject);
                card.AddChild(row);
            }

            _list.AddChild(card);
        }
    }
}
