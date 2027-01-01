using Content.Shared._ReclamationProject.GunPlatforms;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._ReclamationProject.GunPlatforms;

/// <summary>#Reclamation Project - opens the gunsmith bench window.</summary>
[UsedImplicitly]
public sealed class GunsmithBenchBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private GunsmithBenchWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<GunsmithBenchWindow>();
        _window.OnFit += (item, match) => SendMessage(new GunsmithFitMessage(item, match));
        _window.OnRemove += place => SendMessage(new GunsmithRemoveMessage(place));
        _window.OnTake += (item, match) => SendMessage(new GunsmithTakePartMessage(item, match));
        _window.OnTakeAll += () => SendMessage(new GunsmithTakeAllMessage());
        _window.OnEject += () => SendMessage(new GunsmithEjectGunMessage());
        _window.OnFinish += (bolts, depth) => SendMessage(new GunsmithFitFinishMessage(bolts, depth));
        _window.OnSlip += () => SendMessage(new GunsmithFitSlipMessage());
        _window.OnCancel += () => SendMessage(new GunsmithFitCancelMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is GunsmithBenchState bench)
            _window?.UpdateState(bench);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        switch (message)
        {
            case GunsmithFitStartMessage start:
                _window?.StartJob(start);
                break;
            case GunsmithFitResultMessage result:
                _window?.ShowResult(result);
                break;
        }
    }
}
