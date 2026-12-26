using System.Linq;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.ActionBlocker;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;
using Content.Shared.PDA;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Institute tech (user, 2026-12-21): anyone who isn't an Institute race or in the Institute
/// faction sees "???", is told they have no idea what it is, and can't use or wear it. Disguised chameleon gear shows
/// its disguise but still can't be used ("beyond your comprehension"). Advanced augments are too, normal ones never are.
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

            // Advanced augments are Institute tech, loose or in an implanter (user, 2026-12-25). Normal ones aren't.
            foreach (var id in new[] { "RPAugCyberEyesAdv", "RPAugCyberEyesAdvImplanter", "RPAugTargetingHudAdv", "RPAugReflexBoosterAdv", "RPAugRetractableBladesAdv" })
            {
                var advanced = em.SpawnEntity(id, map.GridCoords);
                Assert.That(Identity.Name(advanced, em, outsider), Is.EqualTo("???"), id);
                Assert.That(examine.GetExamineText(advanced, outsider).ToString(), Does.Contain(unknown), id);
                Assert.That(blocker.CanUseHeldEntity(outsider, advanced), Is.False, id);
                Assert.That(Identity.Name(advanced, em, staffer), Is.Not.EqualTo("???"), id);
                Assert.That(blocker.CanUseHeldEntity(staffer, advanced), id);
            }

            foreach (var id in new[] { "RPAugCyberEyes", "RPAugCyberEyesImplanter" })
            {
                var normal = em.SpawnEntity(id, map.GridCoords);
                Assert.That(Identity.Name(normal, em, outsider), Is.Not.EqualTo("???"), id);
                Assert.That(blocker.CanUseHeldEntity(outsider, normal), id);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Outsiders can't take the ID or anything else out of an Institute tablet, disguised or not, locked or not (user, 2026-12-24).</summary>
    [Test]
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task OutsidersCantEmptyATablet(bool disguised, bool locked)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var hands = em.System<SharedHandsSystem>();
            var verbs = em.System<SharedVerbSystem>();
            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            var staffer = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(staffer, "Institute");

            var tablet = em.SpawnEntity("InstituteDirectorTablet", map.GridCoords);
            if (disguised)
                em.System<Content.Server.Clothing.Systems.ChameleonClothingSystem>().SetSelectedPrototype(tablet, "N14Pipboy");
            Assert.That(InstituteTechSystem.IsDisguised(tablet, em), Is.EqualTo(disguised));
            Assert.That(Identity.Name(tablet, em, outsider), disguised ? Is.Not.EqualTo("???") : Is.EqualTo("???"));
            em.GetComponent<InstituteTabletLockComponent>(tablet).Owned = locked;

            var filled = em.GetComponent<ItemSlotsComponent>(tablet).Slots.Where(s => s.Value.HasItem).Select(s => s.Key).ToList();
            Assert.That(filled, Does.Contain(PdaComponent.PdaIdSlotId).And.Contain(PdaComponent.PdaPenSlotId));

            bool Offers(EntityUid user) => verbs.GetLocalVerbs(tablet, user, typeof(AlternativeVerb)).Any(v => v.Category == VerbCategory.Eject)
                || verbs.GetLocalVerbs(tablet, user, typeof(InteractionVerb)).Any(v => v.Category == VerbCategory.Eject);

            Assert.That(hands.TryPickupAnyHand(outsider, tablet), "an outsider can still pick it up");
            Assert.That(Offers(outsider), Is.False, "the menu offers an outsider to take something out");
            foreach (var slot in filled)
            {
                Assert.That(slots.TryEject(tablet, slot, outsider, out _), Is.False, $"an outsider took out {slot}");
                Assert.That(slots.GetItemOrNull(tablet, slot), Is.Not.Null);
            }

            // Clicking it with their own ID doesn't swap the cards either.
            var card = em.SpawnEntity("InstituteScientistIDCard", map.GridCoords);
            Assert.That(slots.TryInsert(tablet, PdaComponent.PdaIdSlotId, card, outsider), Is.False);
            em.EventBus.RaiseLocalEvent(tablet, new InteractUsingEvent(outsider, card, tablet, map.GridCoords));
            Assert.That(slots.GetItemOrNull(tablet, PdaComponent.PdaIdSlotId), Is.Not.EqualTo(card).And.Not.Null, "the cards were swapped");

            Assert.That(hands.TryDrop(outsider, tablet));
            Assert.That(hands.TryPickupAnyHand(staffer, tablet));
            Assert.That(Offers(staffer), "Institute staff can't take things out any more");
            foreach (var slot in filled)
                Assert.That(slots.TryEject(tablet, slot, staffer, out _), $"Institute staff can't take out {slot}");
            Assert.That(slots.TryInsert(tablet, PdaComponent.PdaIdSlotId, card, staffer), "Institute staff can't put an ID in");

            // Institute tech in somebody else's slot still comes out.
            var box = em.SpawnEntity(null, map.GridCoords);
            slots.AddItemSlot(box, "test", new ItemSlot());
            Assert.That(slots.TryInsert(box, "test", em.SpawnEntity("ReclamationWeaponInstituteAER12", map.GridCoords), outsider));
            Assert.That(slots.TryEject(box, "test", outsider, out _), "Institute tech is stuck in an ordinary slot");
        });

        await pair.CleanReturnAsync();
    }
}
