// #Reclamation Project - gives a job's components only to people who don't have them yet, so a Director in another job
// keeps the stronger version (user, 2026-12-25).
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Powers;

public sealed partial class AddMissingComponentSpecial : JobSpecial
{
    [DataField, AlwaysPushInheritance]
    public ComponentRegistry Components { get; private set; } = new();

    public override void AfterEquip(EntityUid mob)
    {
        IoCManager.Resolve<IEntityManager>().AddComponents(mob, Components, false);
    }
}
