using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Store;

namespace Content.Server._ReclamationProject.Institute.Uplink;

/// <summary>Show exactly one price for a blank ID. Rechecked by the store on purchase.</summary>
public sealed partial class InstituteFieldIdCondition : ListingCondition
{
    [DataField] public bool Free;

    public override bool Condition(ListingConditionArgs args)
    {
        var entities = args.EntityManager;
        var eligible = args.StoreEntity is { } implant &&
                       entities.TryGetComponent<HumanoidAppearanceComponent>(args.Buyer, out var body) &&
                       body.Species.Id == "Courser" &&
                       entities.System<SharedMindSystem>().TryGetMind(args.Buyer, out var mind, out _) &&
                       entities.TryGetComponent<InstituteMemberComponent>(mind, out var member) &&
                       member.Implant == implant &&
                       member.Job.Id == "Wastelander";

        return Free == eligible;
    }
}
