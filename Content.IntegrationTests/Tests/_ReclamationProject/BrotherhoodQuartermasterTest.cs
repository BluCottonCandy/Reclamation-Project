using System;
using System.Collections.Generic;
using System.Linq;
using Content.Server._Misfits.LoadoutKit;
using Content.Server._NC.Trade;
using Content.Server._ReclamationProject.Supplies;
using Content.Server.Clothing.Systems;
using Content.Server.Lathe;
using Content.Server.Power.Components;
using Content.Server.Research.Systems;
using Content.Server.Station.Systems;
using Content.Shared._NC.Trade;
using Content.Shared.Clothing.Loadouts.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Content.Shared.Mind;
using Content.Shared.Preferences;
using Content.Shared.Research.Prototypes;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BrotherhoodQuartermasterTest
{
    private static List<EntityUid> Find(IEntityManager em, string id)
    {
        var result = new List<EntityUid>();
        var query = em.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out var uid, out var meta))
        {
            if (meta.EntityPrototype?.ID == id)
                result.Add(uid);
        }
        return result;
    }

    private static void AssignJob(IEntityManager em, EntityUid wearer, string job)
    {
        var minds = em.System<SharedMindSystem>();
        var mind = minds.CreateMind(null).Owner;
        minds.TransferTo(mind, wearer);
        em.System<SharedRoleSystem>().MindAddRole(mind, new JobComponent { Prototype = job });
    }

    [Test]
    public async Task ScribesKeepTheirOriginalKitWhenChangingBackpacks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var kit = new[] { "BoSScribeFieldScanner", "BoSScribeAnalyzer", "BoSScribeRelicCase", "BoSScribeArtifactDetector", "Multitool" };
            foreach (var job in new[] { "BoSScribe", "BoSMidScribe", "BoSWestScribe" })
            {
                var prior = kit.ToDictionary(id => id, id => Find(em, id));
                var alternateBags = Find(em, "N14ClothingBackpackTrekker");
                var profile = HumanoidCharacterProfile.DefaultWithSpecies().WithRoleLoadout(job,
                    new[] { new LoadoutPreference("N14ClothingBackpackTrekker") { Selected = true } }, prototypes)
                    .WithRoleGear(job, new() { new("Backpack", "N14ClothingBackpackSatchelMilitary") });
                var wearer = em.System<StationSpawningSystem>().SpawnPlayerMob(map.GridCoords, new JobComponent { Prototype = job }, profile, null);
                AssignJob(em, wearer, job);
                var issued = kit.ToDictionary(id => id, id => Find(em, id).Except(prior[id]).Single());
                var inventory = em.System<InventorySystem>();
                Assert.That(inventory.TryGetSlotEntity(wearer, "back", out var originalBag));
                em.System<LoadoutKitSystem>().ApplyKit(wearer, job, profile, new Dictionary<string, TimeSpan>());
                Assert.That(inventory.TryGetSlotEntity(wearer, "back", out var roleBag));
                Assert.That(roleBag, Is.Not.EqualTo(originalBag));
                em.System<LoadoutSystem>().ApplyCharacterLoadout(wearer, job, profile, new(), true);
                Assert.That(Find(em, "N14ClothingBackpackTrekker").Except(alternateBags).Count(), Is.EqualTo(1));
                foreach (var id in kit)
                    Assert.That(Find(em, id).Except(prior[id]), Is.EquivalentTo(new[] { issued[id] }), job + " " + id);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChapterArmoryPrintsHeavyEnergyWeaponsOnlyAfterBothBranches()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        EntityUid server = default, terminal = default, printer = default;
        await pair.Server.WaitPost(() =>
        {
            server = em.SpawnEntity("BoSScribeResearchServer", map.GridCoords);
            terminal = em.SpawnEntity("BoSScribeResearchTerminal", map.GridCoords);
            printer = em.SpawnEntity("BoSScribeProtolathe", map.GridCoords);
        });
        await pair.Server.WaitRunTicks(10);
        await pair.Server.WaitAssertion(() =>
        {
            var scribe = em.SpawnEntity("MobHuman", map.GridCoords);
            var archive = em.System<ResearchSystem>();
            archive.ModifyServerPoints(server, 120000);
            bool Unlock(string id) => archive.UnlockTechnology(terminal, id, scribe);
            Assert.That(Unlock("BoSArmoryHeavyEnergy"), Is.False);
            foreach (var id in new[] { "BoSSalvageFieldIssue", "BoSArmoryLaser", "BoSArmoryOptics",
                         "BoSArmoryPlasma", "BoSArmoryAdvancedPlasma" })
                Assert.That(Unlock(id), Is.True, id);
            Assert.That(Unlock("BoSArmoryHeavyEnergy"), Is.False);
            foreach (var id in new[] { "BoSArmoryField", "BoSArmoryService", "BoSArmoryHeavy", "BoSArmoryHeavyEnergy" })
                Assert.That(Unlock(id), Is.True, id);
            var lathe = em.System<LatheSystem>();
            var storage = em.System<SharedMaterialStorageSystem>();
            foreach (var id in new[] { "N14WeaponLaserGatling", "N14WeaponPlasmaCaster" })
            {
                var recipe = prototypes.Index<LatheRecipePrototype>("BoSDesign" + id);
                Assert.That(lathe.GetAvailableRecipes(printer, em.GetComponent<LatheComponent>(printer)),
                    Does.Contain((ProtoId<LatheRecipePrototype>)recipe.ID));
                foreach (var (material, amount) in recipe.Materials)
                {
                    var unit = prototypes.Index(material).StackEntity!.Value;
                    while (storage.GetAvailableMaterialAmount(printer, material) < amount)
                        Assert.That(storage.TryInsertMaterialEntity(scribe, em.SpawnEntity(unit, map.GridCoords), printer), Is.True);
                }
                var prior = Find(em, id);
                Assert.That(lathe.TryAddToQueue(printer, recipe));
                Assert.That(lathe.TryStartProducing(printer));
                lathe.FinishProducing(printer);
                var output = Find(em, id).Except(prior).Single();
                Assert.That(em.System<ItemSlotsSystem>().GetItemOrNull(output, "gun_magazine"), Is.Null);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ElderBuysFieldGearAndUnloadedWeapons()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var vendor = em.SpawnEntity("ReclamationSupplyBrotherhoodVendor", map.GridCoords);
            var store = em.GetComponent<NcStoreComponent>(vendor);
            var buyer = em.SpawnEntity("MobHuman", map.GridCoords);
            AssignJob(em, buyer, "BoSWestElderCommander");
            var slots = em.System<ItemSlotsSystem>();
            EntityUid Buy(string id, int price)
            {
                const string currency = "Supply points: Brotherhood";
                var row = store.Listings.Single(x => x.ProductEntity == id && x.Mode == StoreMode.Buy);
                Assert.That(row.Cost[currency], Is.EqualTo(price), id);
                var before = Find(em, id);
                em.System<FactionSupplySystem>().Credit(currency, 200);
                Assert.That(em.System<NcStoreLogicSystem>().TryBuy(row.Id, vendor, store, buyer), Is.True, id);
                return Find(em, id).Except(before).Single();
            }

            Buy("BoSScribeFieldScanner", 100);
            Buy("BoSScribeAnalyzer", 100);
            Buy("BoSScribeArtifactDetector", 50);
            Buy("BoSScribeRelicCase", 25);
            Buy("Multitool", 10);
            foreach (var (id, cost) in new[] { ("N14WeaponLaserRifle", 50), ("N14WeaponPlasmaCaster", 75),
                         ("N14WeaponPlasmaMultiplas", 75), ("N14WeaponLaserGatling", 200) })
                Assert.That(slots.GetItemOrNull(Buy(id, cost), "gun_magazine"), Is.Null, id);

            var recharger = Buy("N14WeaponLaserPistolRecharger", 25);
            Assert.That(em.GetComponent<BatteryComponent>(recharger).CurrentCharge, Is.Zero);
            Assert.That(em.GetComponent<BatterySelfRechargerComponent>(recharger).AutoRecharge, Is.True);
            var looseCell = Buy("N14PowerCellSmall", 25);
            Assert.That(em.GetComponent<BatteryComponent>(looseCell).CurrentCharge, Is.Positive);
            Assert.That(slots.GetItemOrNull(Buy("N14WeaponPistol10mm", 10), "gun_magazine"), Is.Not.Null);
            var otherGun = em.SpawnEntity("N14WeaponLaserRifle", map.GridCoords);
            em.System<FactionSupplySystem>().PreparePurchase(otherGun, "Supply points: Railroad");
            Assert.That(slots.GetItemOrNull(otherGun, "gun_magazine"), Is.Not.Null);
        });
        await pair.CleanReturnAsync();
    }
}
