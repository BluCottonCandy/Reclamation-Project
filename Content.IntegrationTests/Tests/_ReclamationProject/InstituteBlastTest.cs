using Content.Shared.Explosion;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - Coursers and Directors take half damage from explosions, Augmented Humans 40% less (user, 2026-12-24).</summary>
[TestFixture]
public sealed class InstituteBlastTest
{
    [Test]
    public async Task InstituteRacesTakeLessFromExplosions()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            foreach (var (mob, expected) in new[]
                     {
                         ("MobCourser", 0.5f), ("MobInstituteDirector", 0.5f),
                         ("MobHuman", 1f), ("MobGen3Synth", 1f), ("MobAugmentedHuman", 0.6f), ("MobInstituteHuman", 1f),
                     })
            {
                var ev = new GetExplosionResistanceEvent("Default");
                em.EventBus.RaiseLocalEvent(em.SpawnEntity(mob, map.GridCoords), ref ev);
                Assert.That(ev.DamageCoefficient, Is.EqualTo(expected).Within(0.001f), mob);
            }
        });

        await pair.CleanReturnAsync();
    }
}
