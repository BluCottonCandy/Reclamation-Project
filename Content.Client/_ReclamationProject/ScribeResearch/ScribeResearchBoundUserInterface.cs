using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.ScribeResearch;

[UsedImplicitly]
public sealed class ScribeResearchBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private ScribeResearchWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = EntMan.TryGetComponent<ResearchClientComponent>(Owner, out var client) && client.Network == "Minutemen"
            ? this.CreateWindow<SettlementResearchWindow>()
            : this.CreateWindow<ScribeResearchWindow>();
        _window.OnPurchase += id => SendMessage(new ConsoleUnlockTechnologyMessage(id));
        _window.OnSelectServer += () => SendMessage(new ConsoleServerSelectionMessage());
        if (State is ResearchConsoleBoundInterfaceState state)
            _window.Refresh(Owner, state);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is ResearchConsoleBoundInterfaceState research)
            _window?.Refresh(Owner, research);
    }

    public override void OnProtoReload(PrototypesReloadedEventArgs args)
    {
        base.OnProtoReload(args);
        if (_window == null || !args.WasModified<TechnologyPrototype>())
            return;

        _window.BuildTree();
        if (State is ResearchConsoleBoundInterfaceState state)
            _window.Refresh(Owner, state);
    }
}
