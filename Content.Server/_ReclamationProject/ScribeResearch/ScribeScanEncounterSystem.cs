using System.Numerics;
using Content.Server._ReclamationProject.Encounters;
using Content.Server.Xenoarchaeology.Equipment.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribeScanEncounterComponent : Component
{
    [DataField(required: true)] public List<ScribeWaveFamily> CommonFamilies = new();
    [DataField(required: true)] public ScribeWaveFamily Mutants = default!;
    [DataField] public float MutantChance = 0.05f;
    [DataField] public float BossChance = 0.05f;
    [DataField] public float DefendedBossChance = 0.8f;
    [DataField] public float TurretRange = 30f;
}

[DataDefinition]
public sealed partial class ScribeWaveFamily
{
    [DataField(required: true)] public List<EntProtoId> Members = new();
    [DataField(required: true)] public EntProtoId Boss;
}

public sealed class ScribeScanEncounterSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly WastelandEncounterSystem _encounters = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeScanEncounterComponent, ArtifactScanPulseEvent>(OnPulse);
    }

    private void OnPulse(Entity<ScribeScanEncounterComponent> ent, ref ArtifactScanPulseEvent pulse)
    {
        var family = _random.Prob(ent.Comp.MutantChance) ? ent.Comp.Mutants : _random.Pick(ent.Comp.CommonFamilies);
        var boss = pulse.Number == 2 && _random.Prob(GetBossChance(ent));
        var count = _random.Next(4, 9);
        _encounters.SpawnWave(ent, pulse.Artifact, count, index =>
            boss && index == 0 ? family.Boss : _random.Pick(family.Members));
    }

    public float GetBossChance(Entity<ScribeScanEncounterComponent> scanner)
    {
        var origin = _transform.GetMapCoordinates(scanner.Owner);
        var turrets = EntityQueryEnumerator<ScribeFieldTurretComponent, TransformComponent>();
        while (turrets.MoveNext(out var uid, out var turret, out var transform))
        {
            if (turret.Spent || !transform.Anchored)
                continue;

            var position = _transform.GetMapCoordinates(uid, transform);
            if (origin.MapId == position.MapId &&
                Vector2.DistanceSquared(origin.Position, position.Position) <= scanner.Comp.TurretRange * scanner.Comp.TurretRange)
                return scanner.Comp.DefendedBossChance;
        }

        return scanner.Comp.BossChance;
    }
}
