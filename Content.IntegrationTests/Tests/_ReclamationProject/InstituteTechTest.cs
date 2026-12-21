using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Institute tech (user, 2026-12-21): anyone who isn't an Institute race or in the Institute
/// faction sees "???", is told they have no idea what it is, and can't use or wear it. Disguised chameleon gear shows
/// its disguise but still can't be used ("beyond your comprehension"). Augments are never Institute tech.
/// </summary>
[TestFixture]
public sealed class InstituteTechTest
{
    [Test]
    public async Task OutsidersCantMakeSenseOfInstituteTech()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var examine = em.System<ExamineSystemShared>();
            var blocker = em.System<ActionBlockerSystem>();
            var inventory = em.System<InventorySystem>();
            var factions = em.System<NpcFactionSystem>();
            var unknown = server.ResolveDependency<ILocalizationManager>().GetString(InstituteTechSystem.UnknownText);

            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            var synth = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            var staffer = em.SpawnEntity("MobHuman", map.GridCoords);
            factions.AddFaction(staffer, "Institute");

            Assert.That(InstituteTechSystem.KnowsTech(outsider, em), Is.False, "a plain human doesn't know Institute tech");
            Assert.That(InstituteTechSystem.KnowsTech(synth, em), "an Institute race knows it");
            Assert.That(InstituteTechSystem.KnowsTech(staffer, em), "a human in the Institute faction knows it");

            // Weapon: ??? and nothing else for an outsider, the real thing for Institute.
            var rifle = em.SpawnEntity("ReclamationWeaponInstituteAER12", map.GridCoords);
            Assert.That(Identity.Name(rifle, em, outsider), Is.EqualTo("???"));
            Assert.That(Identity.Name(rifle, em, synth), Is.Not.EqualTo("???"));
            Assert.That(Identity.Name(rifle, em, staffer), Is.Not.EqualTo("???"));
            Assert.That(examine.GetExamineText(rifle, outsider).ToString(), Does.Contain(unknown));
            Assert.That(examine.GetExamineText(rifle, synth).ToString(), Does.Not.Contain(unknown));

            Assert.That(blocker.CanUseHeldEntity(outsider, rifle), Is.False, "an outsider can't use it");
            Assert.That(blocker.CanUseHeldEntity(synth, rifle), "an Institute synth can");
            Assert.That(blocker.CanUseHeldEntity(staffer, rifle), "Institute staff can");

            // MOD suit: an outsider can't put it on.
            var suit = em.SpawnEntity("InstituteSecurityMODSuit", map.GridCoords);
            Assert.That(inventory.CanEquip(outsider, suit, "back", out var reason), Is.False, "an outsider can't wear it");
            Assert.That(reason, Is.EqualTo(InstituteTechSystem.UnknownText));
            Assert.That(inventory.CanEquip(staffer, suit, "back", out _), "Institute staff can wear it");

            // Disguised chameleon gear: the disguise shows, but it's beyond them.
            var dogtags = em.SpawnEntity("InstituteChameleonDogtags", map.GridCoords);
            Assert.That(InstituteTechSystem.IsDisguised(dogtags, em), "the field dogtags start disguised");
            Assert.That(Identity.Name(dogtags, em, outsider), Is.Not.EqualTo("???"), "an outsider sees the disguise");
            Assert.That(examine.GetExamineText(dogtags, outsider).ToString(), Does.Not.Contain(unknown));
            Assert.That(blocker.CanUseHeldEntity(outsider, dogtags), Is.False, "an outsider still can't use it");
            // The ID slot needs a jumpsuit on first.
            Assert.That(inventory.TryEquip(outsider, em.SpawnEntity("ClothingUniformJumpsuitColorGrey", map.GridCoords), "jumpsuit", force: true));
            Assert.That(inventory.CanEquip(outsider, dogtags, "id", out var beyond), Is.False);
            Assert.That(beyond, Is.EqualTo(InstituteTechSystem.BeyondText));

            // The Institute chameleon mutator is left out on purpose: anyone can use it.
            var mutator = em.SpawnEntity("InstituteGeneticsMutatorChameleon", map.GridCoords);
            Assert.That(em.HasComponent<InstituteTechComponent>(mutator), Is.False);
            Assert.That(blocker.CanUseHeldEntity(outsider, mutator), "an outsider can use the chameleon mutator");

            // Augments are never Institute tech.
            var eyes = em.SpawnEntity("RPAugCyberEyesAdv", map.GridCoords);
            Assert.That(em.HasComponent<InstituteTechComponent>(eyes), Is.False);
            Assert.That(Identity.Name(eyes, em, outsider), Is.Not.EqualTo("???"));
        });

        await pair.CleanReturnAsync();
    }
}
