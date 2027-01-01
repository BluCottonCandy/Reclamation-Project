using System.Linq;
using Content.Server.Language;
using Content.Server._ReclamationProject.Supplies;
using Content.Shared.Interaction.Components;
using Content.Shared.Radio.Components;
using Content.Server.Station.Systems;
using Content.Shared._NC.Trade;
using Content.Shared.Inventory;
using Content.Shared.Language.Components;
using Content.Shared.Roles;
using Content.Shared.Traits;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class FactionSupplyChangesTest
{
    [Test]
    public async Task PurchasedKeysAreRemovableEvenInsideHeadsets()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var supplies = em.System<FactionSupplySystem>();
            var issued = em.SpawnEntity("EncryptionKeyMinutemenUR", map.GridCoords);
            var sold = em.SpawnEntity("EncryptionKeyMinutemenUR", map.GridCoords);
            supplies.PreparePurchase(sold, "Caps");
            Assert.That(em.HasComponent<UnremoveableComponent>(issued), Is.True);
            Assert.That(em.HasComponent<UnremoveableComponent>(sold), Is.False);
            Assert.That(em.GetComponent<EncryptionKeyComponent>(sold).Channels, Does.Contain("Minutemen"));

            var headset = em.SpawnEntity("MinutemenClothingHeadset", map.GridCoords);
            supplies.PreparePurchase(headset, "Supply points: Minutemen");
            var children = em.GetComponent<TransformComponent>(headset).ChildEnumerator;
            var found = false;
            while (children.MoveNext(out var child))
            {
                if (!em.HasComponent<EncryptionKeyComponent>(child))
                    continue;
                found = true;
                Assert.That(em.HasComponent<UnremoveableComponent>(child), Is.False);
            }
            Assert.That(found, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PackLanguagesAndOffDutyKitSurviveJobEquip()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var role in proto.Index<DepartmentPrototype>("Pack").Roles)
            {
                var member = em.SpawnEntity("MobHuman", map.GridCoords);
                em.System<LanguageSystem>().AddLanguage(member, "Spanish");
                foreach (var special in proto.Index(role).Special)
                    special.AfterEquip(member);
                var speaker = em.GetComponent<LanguageSpeakerComponent>(member);
                foreach (var id in new[] { "Canilunzt", "Spanish" })
                {
                    Assert.That(speaker.SpokenLanguages.Any(lang => lang.Id == id), Is.True, role.Id);
                    Assert.That(speaker.UnderstoodLanguages.Any(lang => lang.Id == id), Is.True, role.Id);
                }
            }
            foreach (var id in new[] { "LanguageTribalGeneral", "LanguageTribal" })
                Assert.That(proto.Index<TraitPrototype>(id).Points, Is.EqualTo(-1));

            var offDuty = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<StationSpawningSystem>().EquipStartingGear(offDuty, proto.Index<JobPrototype>("BoSOffDuty").StartingGear);
            var inv = em.System<InventorySystem>();
            Assert.That(inv.TryGetSlotEntity(offDuty, "pocket2", out var kit));
            Assert.That(em.GetComponent<MetaDataComponent>(kit!.Value).EntityPrototype!.ID, Is.EqualTo("ReclamationWastelanderKitSelector"));
            Assert.That(inv.TryGetSlotEntity(offDuty, "id", out var tag));
            Assert.That(em.GetComponent<MetaDataComponent>(tag!.Value).EntityPrototype!.ID, Is.EqualTo("MisfitsIDBOSOffDuty"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FactionVendorsLoadTenBloodBagsAndGarageCoreCostsThirty()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var vendors = new[] { "Brotherhood", "Town", "Minutemen", "Forged", "Railroad", "Institute", "Triggermen", "Pack", "AtomCats" };
            var railroad = em.GetComponent<NcStoreComponent>(em.SpawnEntity("ReclamationSupplyRailroadVendor", map.GridCoords));
            Assert.That(railroad.CurrencyWhitelist, Is.EqualTo(new[] { "Caps" }));
            var stock = railroad.Listings.Where(l => l.Mode == StoreMode.Buy).ToDictionary(l => l.ProductEntity);
            foreach (var listing in railroad.Listings)
                Assert.That(listing.Cost.Keys, Is.EquivalentTo(new[] { "Caps" }), listing.ProductEntity);
            Assert.That(stock["PackCarrierKing"].Cost["Caps"], Is.EqualTo(200));
            Assert.That(stock["PackCarrierNightstalker"].Cost["Caps"], Is.EqualTo(75));

            Assert.That(stock["MisfitsBoSKnightArmor"].Categories.Single(), Is.EqualTo("BOS › Armor & Clothing"));
            Assert.That(stock["N14WeaponLaserPistol"].Categories.Single(), Is.EqualTo("BOS › Weapons"));
            Assert.That(stock["PackCarrierKing"].Categories.Single(), Is.EqualTo("Pack › Animal Carriers"));
            Assert.That(stock["Bloodpack"].Categories.Single(), Is.EqualTo("Aid"));
            Assert.That(stock["GrenadeShrapnel"].Categories.Single(), Is.EqualTo("Explosives"));

            Assert.That(stock["N14SuperStimpak"].Categories.Single(), Is.EqualTo("Aid"));
            Assert.That(stock["PackShamanMedicalBeltFilled"].Categories.Single(), Is.EqualTo("Aid"));
            Assert.That(stock["N14FoodTinC1"].Categories.Single(), Is.EqualTo("Food"));
            Assert.That(stock["N14BoxCardboardMREBoxKFilled"].Categories.Single(), Is.EqualTo("Food"));
            Assert.That(stock["BoSScribeAnalyzer"].Categories.Single(), Is.EqualTo("Tools"));
            Assert.That(stock["TriggermenFourGaugeSlugBox"].Categories.Single(), Is.EqualTo("Ammunition"));
            Assert.That(stock["PackBoltMagazine"].Categories.Single(), Is.EqualTo("Ammunition"));
            Assert.That(stock["AtomCatsPlateChest"].Categories.Single(), Is.EqualTo("Atom Cats › Power Armor"));
            Assert.That(stock["RailroadScrapHeadset"].Categories.Single(), Is.EqualTo("Railroad › Communications"));
            foreach (var product in stock.Values)
            {
                var category = product.Categories.Single();
                if (category.Contains(" › "))
                    Assert.That(category.Split(" › ").Last(), Is.AnyOf("Weapons", "Armor & Clothing",
                        "Communications", "Power Armor", "Animal Carriers"), product.ProductEntity);
            }

            var instituteOnly = new[]
            {
                "InstituteWeaponLaserPistol",
                "ReclamationWeaponInstituteAER12",
                "ReclamationWeaponInstituteAER9",
                "RPWeaponEnergyShotgunDignity",
                "RPWeaponLaserFrost",
                "RPWeaponLaserMGAshstorm",
                "RPWeaponPlasmaAutopulser",
                "RPWeaponPulseSniperDP40",
                "InstituteChameleonScrapHeadset",
                "InstituteCommandMODSuit",
                "InstituteCommandUniform",
                "InstituteCourserArmor",
                "InstituteCourserBoots",
                "InstituteCourserGloves",
                "InstituteCourserHelmet",
                "InstituteCourserLeatherUniform",
                "InstituteCourserMask",
                "InstituteDirectorCoat",
                "InstituteResearchMODSuit",
                "InstituteScientistBeret",
                "InstituteScientistLabcoat",
                "InstituteScientistShoes",
                "InstituteScientistUniform",
                "InstituteSecurityArmorVest",
                "InstituteSecurityBoots",
                "InstituteSecurityGloves",
                "InstituteSecurityHelmet",
                "InstituteSecurityMODSuit",
                "InstituteSecurityMask",
                "InstituteSecurityUniform",
                "N14ClothingBootsCombatMK2Filled",
                "ReclamationClothingModsuitInstitute",
                "EncryptionKeyInstitute",
                "InstituteAcidifierImplanter",
            };

            foreach (var vendor in vendors.Select(f => $"ReclamationSupply{f}Vendor").Append("TrademachineLegionCity"))
            {
                var store = em.GetComponent<NcStoreComponent>(em.SpawnEntity(vendor, map.GridCoords));
                var products = store.Listings.Where(l => l.Mode == StoreMode.Buy).Select(l => l.ProductEntity.ToString()).ToArray();
                foreach (var key in products.Where(id => id.StartsWith("EncryptionKey")))
                {
                    Assert.That(key.EndsWith("UR"), Is.False, vendor);
                    var purchased = em.SpawnEntity(key, map.GridCoords);
                    em.System<FactionSupplySystem>().MarkPurchase(purchased);
                    Assert.That(em.HasComponent<UnremoveableComponent>(purchased), Is.False, key);
                }

                if (vendor == "ReclamationSupplyInstituteVendor")
                {
                    Assert.That(products, Is.SupersetOf(instituteOnly));
                }
                else
                {
                    Assert.That(products.Intersect(instituteOnly), Is.Empty, vendor);
                    Assert.That(products.Any(id => id.Contains("Institute")), Is.False, vendor);
                }

                if (vendor.StartsWith("ReclamationSupply") && vendor != "ReclamationSupplyRailroadVendor" &&
                    vendor != "ReclamationSupplyInstituteVendor")
                {
                    foreach (var listing in store.Listings.Where(l => l.Mode == StoreMode.Buy))
                    {
                        Assert.That(stock.ContainsKey(listing.ProductEntity), Is.True, listing.ProductEntity);
                        Assert.That(stock[listing.ProductEntity].UnitsPerPurchase,
                            Is.EqualTo(listing.UnitsPerPurchase), listing.ProductEntity);
                    }
                }
                var blood = store.Listings.Single(l => l.Mode == StoreMode.Buy && l.ProductEntity == "Bloodpack");
                Assert.That(blood.UnitsPerPurchase, Is.EqualTo(10), vendor);
                if (vendor == "ReclamationSupplyAtomCatsVendor")
                {
                    var core = store.Listings.Single(l => l.Mode == StoreMode.Buy && l.ProductEntity == "N14FusionCore");
                    Assert.That(core.Cost["Supply points: Atom Cats"], Is.EqualTo(30));
                }
            }
        });
        await pair.CleanReturnAsync();
    }
}
