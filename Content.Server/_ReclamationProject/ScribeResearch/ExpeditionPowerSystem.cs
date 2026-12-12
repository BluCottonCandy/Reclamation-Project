using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._ReclamationProject.ScribeResearch;
using Content.Shared.Chemistry.EntitySystems;

namespace Content.Server._ReclamationProject.ScribeResearch;

public sealed class ExpeditionPowerSystem : EntitySystem
{
    [Dependency] private readonly BatterySystem _batteries = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<FieldDeploymentComponent, FieldModuleChangedFormEvent>(OnFormChanged);
    }

    private void OnFormChanged(Entity<FieldDeploymentComponent> previous, ref FieldModuleChangedFormEvent args)
    {
        if (TryComp<BatteryComponent>(previous, out var battery) && TryComp<BatteryComponent>(args.NewForm, out var replacement))
            _batteries.SetCharge(args.NewForm, battery.CurrentCharge, replacement);

        if (_solutions.TryGetSolution(previous.Owner, "tank", out var from, out var fuel) &&
            _solutions.TryGetSolution(args.NewForm, "tank", out var to))
            _solutions.AddSolution(to.Value, _solutions.SplitSolution(from.Value, fuel.Volume));
    }
}
