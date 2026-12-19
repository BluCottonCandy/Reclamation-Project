using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - someone dragged by a Muscle Booster user can't break away, unless they have one too (user, 2026-12-19).
/// </summary>
[TestFixture]
public sealed class MuscleHoldTest
{
    [Test]
    public async Task DraggedCantBreakAwayFromMuscleBooster()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var entities = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var pulling = entities.System<PullingSystem>();
            var strong = entities.SpawnEntity("MobHuman", map.GridCoords);
            var victim = entities.SpawnEntity("MobHuman", map.GridCoords);
            entities.EnsureComponent<CyberBodyComponent>(strong).GrabStrengthBonus = 2;

            Assert.That(pulling.TryStartPull(strong, victim), "couldn't start the drag");
            Assert.That(pulling.TryStopPull(victim, user: victim), Is.False, "the victim broke away from a Muscle Booster drag");
            Assert.That(entities.GetComponent<PullableComponent>(victim).BeingPulled, "the drag ended");

            // The dragger can still let go.
            Assert.That(pulling.TryStopPull(victim, user: strong), "the dragger can't let go");

            // A victim with their own Muscle Booster breaks away.
            entities.EnsureComponent<CyberBodyComponent>(victim).GrabStrengthBonus = 2;
            Assert.That(pulling.TryStartPull(strong, victim), "couldn't start the second drag");
            Assert.That(pulling.TryStopPull(victim, user: victim), "a victim with a Muscle Booster couldn't break away");
        });
        await pair.CleanReturnAsync();
    }
}
