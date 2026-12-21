using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Chemistry;

[TestFixture]
public sealed class ContainedSolutionOwnershipTest
{
    [Test]
    public async Task DetachedSolutionsAreRecheckedBeforeCleanup()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var chemistry = em.System<SharedSolutionContainerSystem>();
        var containers = em.System<SharedContainerSystem>();
        EntityUid orphan = default;
        EntityUid owner = default;
        EntityUid previous = default;
        EntityUid replacement = default;
        EntityUid reinserted = default;
        EntityUid abandoned = default;

        EntityUid MakeSolution(EntityUid parent, string name)
        {
            Assert.That(chemistry.EnsureSolutionEntity((parent, null), name, out var solution), Is.True);
            return solution!.Value.Owner;
        }

        ContainedSolutionState ReadState(EntityUid uid)
        {
            var component = em.GetComponent<ContainedSolutionComponent>(uid);
            return (ContainedSolutionState) em.GetComponentState(em.EventBus, component, null, GameTick.Zero)!;
        }

        await pair.Server.WaitAssertion(() =>
        {
            var doomed = em.SpawnEntity(null, map.GridCoords);
            orphan = MakeSolution(doomed, "water");
            Assert.That(ReadState(orphan).Container, Is.EqualTo(em.GetNetEntity(doomed)));
            Assert.That(containers.Remove(orphan, containers.GetContainer(doomed, "solution@water"), force: true), Is.True);
            em.DeleteEntity(doomed);

            // Reproduce a state request between owner deletion and the next simulation update.
            Assert.That(ReadState(orphan).Container, Is.EqualTo(NetEntity.Invalid));
            Assert.That(ReadState(orphan).ContainerName, Is.EqualTo("water"));

            owner = em.SpawnEntity(null, map.GridCoords);
            abandoned = MakeSolution(owner, "empty");
            Assert.That(containers.Remove(abandoned, containers.GetContainer(owner, "solution@empty"), force: true), Is.True);
            previous = MakeSolution(owner, "buffer");
            Assert.That(containers.Remove(previous, containers.GetContainer(owner, "solution@buffer"), force: true), Is.True);
            replacement = MakeSolution(owner, "buffer");
            reinserted = MakeSolution(owner, "keep");
            var slot = containers.GetContainer(owner, "solution@keep");
            Assert.That(containers.Remove(reinserted, slot, force: true), Is.True);
            Assert.That(containers.Insert(reinserted, slot, force: true), Is.True);
        });

        await pair.RunTicksSync(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(orphan), Is.False);
            Assert.That(em.EntityExists(abandoned), Is.False);
            Assert.That(containers.TryGetContainer(owner, "solution@empty", out _), Is.False);
            Assert.That(em.EntityExists(previous), Is.False);
            Assert.That(MakeSolution(owner, "buffer"), Is.EqualTo(replacement));
            Assert.That(MakeSolution(owner, "keep"), Is.EqualTo(reinserted));
            Assert.That(ReadState(replacement).Container, Is.EqualTo(em.GetNetEntity(owner)));
            em.RemoveComponent<SolutionContainerManagerComponent>(owner);
            Assert.That(em.EntityExists(replacement), Is.False);
            Assert.That(em.EntityExists(reinserted), Is.False);
            em.DeleteEntity(owner);
        });

        await pair.CleanReturnAsync();
    }
}
