// #Reclamation Project - the ground a fallout charge leaves is burning hot for the first minute: anything standing
// in it catches fire. The radiation is laid separately and sits there for half an hour (user, 2026-12-27).
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared.Mobs.Components;

namespace Content.Server._ReclamationProject.Bombs;

public sealed class BurningGroundSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly FlammableSystem _flammable = default!;

    private readonly HashSet<Entity<MobStateComponent>> _caught = new();

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<BurningGroundComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var hot, out var xform))
        {
            hot.Next -= frameTime;
            if (hot.Next > 0f)
                continue;
            hot.Next = hot.Interval;

            _caught.Clear();
            _lookup.GetEntitiesInRange(xform.Coordinates, hot.Radius, _caught);
            foreach (var mob in _caught)
            {
                if (!TryComp<FlammableComponent>(mob, out var flammable))
                    continue;

                _flammable.AdjustFireStacks(mob, hot.Stacks, flammable);
                _flammable.Ignite(mob, uid, flammable);
            }
        }
    }
}
