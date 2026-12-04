using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Shared.Construction.Steps;

[DataDefinition]
public sealed partial class FilledItemConstructionGraphStep : ArbitraryInsertConstructionGraphStep
{
    [DataField(required: true)] public EntProtoId FilledItem;
    [DataField(required: true)] public string Solution = string.Empty;
    [DataField(required: true)] public ProtoId<ReagentPrototype> Reagent;
    [DataField(required: true)] public FixedPoint2 Quantity;

    public override bool EntityValid(EntityUid uid, IEntityManager entityManager, IComponentFactory compFactory)
    {
        return entityManager.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == FilledItem.Id
            && entityManager.System<SharedSolutionContainerSystem>().TryGetSolution(uid, Solution, out _, out var contents)
            && contents.GetTotalPrototypeQuantity(Reagent) >= Quantity;
    }
}
