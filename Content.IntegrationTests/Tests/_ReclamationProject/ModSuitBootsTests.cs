using Content.Shared._ReclamationProject.Clothing;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Slippery;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - every MOD suit's boots never slip, and have a "quiet steps" toggle.</summary>
[TestFixture]
public sealed class ModSuitBootsTests
{
    [Test]
    [TestCase("ClothingModsuitBootsStandard")]
    [TestCase("ReclamationClothingModsuitBootsInstitute")]
    [TestCase("InstituteResearchMODBoots")]
    [TestCase("InstituteSecurityMODBoots")]
    [TestCase("InstituteCommandMODBoots")]
    public async Task ModBootsNeverSlipAndToggleQuietSteps(string bootsId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var boots = em.SpawnEntity(bootsId, map.GridCoords);
            var toggle = em.System<ItemToggleSystem>();

            Assert.That(em.HasComponent<NoSlipComponent>(boots), "no slip, always on");
            Assert.That(em.HasComponent<ComponentTogglerComponent>(boots), "has the quiet steps toggle");
            Assert.That(em.HasComponent<QuietFootstepsComponent>(boots), Is.False, "starts loud");

            Assert.That(toggle.TryActivate(boots, null, predicted: false));
            Assert.That(em.HasComponent<QuietFootstepsComponent>(boots), "quiet steps on");
            Assert.That(em.HasComponent<NoSlipComponent>(boots), "still no slip");

            Assert.That(toggle.TryDeactivate(boots, null, predicted: false));
            Assert.That(em.HasComponent<QuietFootstepsComponent>(boots), Is.False, "quiet steps off");
            Assert.That(em.HasComponent<NoSlipComponent>(boots), "no slip stays after turning quiet off");
        });

        await pair.CleanReturnAsync();
    }
}
