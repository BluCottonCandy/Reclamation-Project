using System.Linq;
using Content.Server.Language;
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
            foreach (var vendor in vendors.Select(f => $"ReclamationSupply{f}Vendor").Append("TrademachineLegionCity"))
            {
                var store = em.GetComponent<NcStoreComponent>(em.SpawnEntity(vendor, map.GridCoords));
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
