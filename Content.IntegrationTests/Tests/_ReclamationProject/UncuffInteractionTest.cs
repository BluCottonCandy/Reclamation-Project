using Content.Shared.ActionBlocker;
using Content.Shared.Cuffs;
using Content.Shared.Cuffs.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class UncuffInteractionTest
{
    [Test]
    public async Task StaleSelfUncuffDoesNotDisableInteractions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var looseCuffs = em.SpawnEntity("Handcuffs", map.GridCoords);
            var state = em.GetComponent<CuffableComponent>(user);
            var blocker = em.System<ActionBlockerSystem>();
            Assert.That(state.CuffedHandCount, Is.Zero);
            Assert.That(blocker.CanInteract(user, null), Is.True);

            em.System<SharedCuffableSystem>().TryUncuff(user, user, looseCuffs);

            Assert.That(state.CanStillInteract, Is.True);
            Assert.That(blocker.CanInteract(user, null), Is.True);
            Assert.That(blocker.CanPickup(user, looseCuffs), Is.True);
        });

        await pair.CleanReturnAsync();
    }
}
