using Content.Shared._ReclamationProject.EnergyWeapons;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>#Reclamation Project - opens the energy weapon workbench window.</summary>
[UsedImplicitly]
public sealed class EnergyWorkbenchBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private EnergyWorkbenchWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<EnergyWorkbenchWindow>();
        _window.OnFit += (part, institute) => SendMessage(new EnergyFitPartMessage(part, institute));
        _window.OnRemove += slot => SendMessage(new EnergyRemovePartMessage(slot));
        _window.OnTake += (part, institute) => SendMessage(new EnergyTakePartMessage(part, institute));
        _window.OnTakeAll += () => SendMessage(new EnergyTakeAllPartsMessage());
        _window.OnMake += part => SendMessage(new EnergyMakePartMessage(part));
        _window.OnMakeGuns += () => SendMessage(new EnergyOpenLatheMessage());
        _window.OnSide += plasma => SendMessage(new EnergySideMessage(plasma));
        _window.OnEject += () => SendMessage(new EnergyEjectGunMessage());
        _window.OnScrap += () => SendMessage(new EnergyScrapGunMessage());
        _window.OnBurn += () => SendMessage(new EnergySolderBurnMessage());
        _window.OnCancel += () => SendMessage(new EnergySolderCancelMessage());
        _window.OnFinish += (routes, solder, cold, match) => SendMessage(new EnergySolderFinishMessage(routes, solder, cold, match));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is EnergyWorkbenchState bench)
            _window?.UpdateState(bench);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        switch (message)
        {
            case EnergySolderStartMessage start:
                _window?.StartSolder(start);
                break;
            case EnergySolderResultMessage result:
                _window?.ShowResult(result);
                break;
        }
    }
}
