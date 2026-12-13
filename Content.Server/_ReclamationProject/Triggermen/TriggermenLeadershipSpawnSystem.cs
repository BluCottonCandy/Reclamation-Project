using Robust.Shared.Map;
using System.Numerics;

namespace Content.Server._ReclamationProject.Triggermen;

/// <summary>The Lucky 37 office has open carpet on both sides of the Don's chair.</summary>
[RegisterComponent]
public sealed partial class TriggermenLeadershipSpawnsComponent : Component
{
}

public sealed class TriggermenLeadershipSpawnSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TriggermenLeadershipSpawnsComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<TriggermenLeadershipSpawnsComponent> ent, ref MapInitEvent args)
    {
        var office = Transform(ent.Owner).Coordinates;
        SpawnAttachedTo("TriggermenCapoDeiCapiSpawnPoint", office.Offset(new Vector2(-1, 0)));
        SpawnAttachedTo("TriggermenCommissionMemberSpawnPoint", office.Offset(new Vector2(1, 0)));
    }
}
