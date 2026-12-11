// #Reclamation Project - augments come out only by surgery (user, 2026-12-10): open the patient up, then each
// "Remove an augment" step takes one augment out. The step counts as done once none are left.
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared.Implants.Components;
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Cyberware;

[RegisterComponent, NetworkedComponent]
public sealed partial class SurgeryStepRemoveAugmentComponent : Component;

public sealed class SharedCyberSurgerySystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SurgeryStepRemoveAugmentComponent, SurgeryStepCompleteCheckEvent>(OnCheck);
    }

    private void OnCheck(Entity<SurgeryStepRemoveAugmentComponent> ent, ref SurgeryStepCompleteCheckEvent args)
    {
        if (HasAugments(args.Body))
            args.Cancelled = true;
    }

    public bool HasAugments(EntityUid body)
    {
        if (!TryComp<ImplantedComponent>(body, out var implanted) || implanted.ImplantContainer == null)
            return false;

        foreach (var implant in implanted.ImplantContainer.ContainedEntities)
        {
            if (HasComp<CyberAugmentComponent>(implant))
                return true;
        }

        return false;
    }
}
