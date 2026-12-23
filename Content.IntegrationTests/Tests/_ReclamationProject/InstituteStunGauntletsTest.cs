using System.Collections.Generic;
using Content.Server._ReclamationProject.Institute;
using Content.Shared._Goobstation.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Inventory;
using Content.Shared.Jittering;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>The Institute MOD gauntlets taze for 5 seconds, by touch and by punch (user, 2026-12-23).</summary>
[TestFixture]
public sealed class InstituteStunGauntletsTest
{
    [Test]
    [TestCase("ReclamationClothingModsuitInstitute", "ReclamationClothingModsuitGauntletsInstitute", false)]
    [TestCase("InstituteCommandMODSuit", "InstituteCommandMODGauntlets", true)]
    public async Task TazesForFiveSeconds(string suit, string gauntlets, bool punch)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid user = default, target = default;

        void Hit()
        {
            if (punch)
                em.EventBus.RaiseLocalEvent(user, new MeleeHitEvent(new List<EntityUid> { target }, user, user, new DamageSpecifier(), null));
            else
                em.EventBus.RaiseLocalEvent(user, new Content.Shared.Interaction.BeforeInteractHandEvent(target));
        }

        await server.WaitAssertion(() =>
        {
            var inventory = em.System<InventorySystem>();
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            target = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(inventory.TryEquip(user, em.SpawnEntity(suit, map.GridCoords), "back", true, true));
            var gloves = em.SpawnEntity(gauntlets, map.GridCoords);
            Assert.That(inventory.TryEquip(user, gloves, "gloves", true, true));
            Hit();
            Assert.That(em.HasComponent<StunnedComponent>(target), Is.False, "unsealed gauntlets taze");

            // Sealing needs the whole suit and a wearer who presses the button. Only the result matters here.
            typeof(SealableClothingComponent).GetField(nameof(SealableClothingComponent.IsSealed))!
                .SetValue(em.GetComponent<SealableClothingComponent>(gloves), true);
            Hit();
            Assert.That(em.HasComponent<StunnedComponent>(target), "no stun");
            Assert.That(em.HasComponent<KnockedDownComponent>(target), "not on the ground");
            Assert.That(em.HasComponent<JitteringComponent>(target), "no shaking");
        });
        await pair.RunSeconds(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<StunnedComponent>(target), "the taze ended early");
            Hit(); // starts again instead of adding up
        });
        await pair.RunSeconds(4);
        await server.WaitAssertion(() => Assert.That(em.HasComponent<StunnedComponent>(target), "the second hit did nothing"));
        await pair.RunSeconds(1.5f);
        await server.WaitAssertion(() => Assert.That(em.HasComponent<StunnedComponent>(target), Is.False, "the taze lasted too long"));
        await pair.CleanReturnAsync();
    }
}
