using Content.Server.Stack;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribeFieldTurretComponent : Component
{
    [DataField] public bool Spent;
}

public sealed class ScribeFieldTurretSystem : EntitySystem
{
    [Dependency] private readonly StackSystem _stacks = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeFieldTurretComponent, GunShotEvent>(OnShot);
    }

    private void OnShot(Entity<ScribeFieldTurretComponent> turret, ref GunShotEvent args)
    {
        if (turret.Comp.Spent || !TryComp<BasicEntityAmmoProviderComponent>(turret, out var ammo) || ammo.Count != 0)
            return;

        turret.Comp.Spent = true;
        var position = Transform(turret).Coordinates;
        _stacks.SpawnMultiple("N14Scrap1", 5, position);
        _stacks.SpawnMultiple("N14ScrapSteel1", 10, position);
        QueueDel(turret);
    }
}
