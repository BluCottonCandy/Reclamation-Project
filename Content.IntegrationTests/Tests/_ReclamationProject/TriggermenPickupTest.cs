using Content.Shared._EstacaoPirata.Cards.Stack;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Timing;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class TriggermenPickupTest
{
    [Test]
    public async Task MonitorPickupAndNamedCooldownAreSafeForHandDisplay()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var item = em.SpawnEntity("TriggermenColtMonitor", map.GridCoords);
            var delays = em.System<UseDelaySystem>();
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, item), Is.True);
            if (em.TryGetComponent<UseDelayComponent>(item, out var existing))
                Assert.That(delays.TryGetDelayInfo((item, existing), out _, "WieldDelay"), Is.False);

            // A runtime timer can be the only key, with no default timer from MapInit.
            var testItem = em.SpawnEntity(null, map.GridCoords);
            delays.SetLength((testItem, null), TimeSpan.FromSeconds(2), "WieldDelay");
            var component = em.GetComponent<UseDelayComponent>(testItem);
            Assert.That(delays.TryResetDelay((testItem, component), id: "WieldDelay"), Is.True);
            Assert.That(delays.GetLastEndingDelay((testItem, component))?.Length,
                Is.EqualTo(TimeSpan.FromSeconds(2)));
            em.DeleteEntity(testItem);
            em.DeleteEntity(item);
            em.DeleteEntity(user);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyFamilyDeckHasThrowEffects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var deck = em.SpawnEntity("TriggermenCardDeck", map.GridCoords);
            var cards = em.GetComponent<CardStackComponent>(deck).Cards;
            Assert.That(cards, Has.Count.EqualTo(53));
            foreach (var card in cards)
            {
                var hit = em.GetComponent<DamageOtherOnHitComponent>(card);
                Assert.That(hit.IgnoreResistances, Is.True);
                Assert.That(hit.Damage.DamageDict["Piercing"].Int(), Is.EqualTo(10));
                Assert.That(em.GetComponent<EmbeddableProjectileComponent>(card).EmbedOnThrow, Is.True);
            }

            var ordinary = em.SpawnEntity("CardScAceOfClubsBlack", map.GridCoords);
            Assert.That(em.HasComponent<DamageOtherOnHitComponent>(ordinary), Is.False);
            em.DeleteEntity(ordinary);
            em.DeleteEntity(deck);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task QuickDrawRefillsOnlyOnThrowUntilEmpty()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var deck = em.SpawnEntity("TriggermenCardDeck", map.GridCoords);
            var other = em.SpawnEntity("CardScAceOfClubsBlack", map.GridCoords);
            var stack = em.GetComponent<CardStackComponent>(deck);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, deck), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, other), Is.True);
            hands.TryUseItemInHand(user);
            Assert.That(stack.Cards, Has.Count.EqualTo(53));
            Assert.That(hands.TryDrop(user, other), Is.True);
            Assert.That(hands.TryUseItemInHand(user), Is.True);
            for (var left = 52; left >= 0; left--)
            {
                Assert.That(stack.Cards, Has.Count.EqualTo(left));
                var card = hands.GetActiveItem(user)!.Value;
                Assert.That(card, Is.Not.EqualTo(deck));
                Assert.That(hands.TryDrop(user, card), Is.True);
                Assert.That(hands.GetActiveItem(user), Is.Null);
                em.System<Content.Shared.Throwing.ThrowingSystem>()
                    .TryThrow(card, System.Numerics.Vector2.UnitX, user: user);
                em.DeleteEntity(card);
            }

            Assert.That(hands.GetActiveItem(user), Is.Null);
            em.DeleteEntity(other);
            em.DeleteEntity(user);
        });
        await pair.CleanReturnAsync();
    }
}
