using System.Collections.Generic;
using System.Linq;
using Content.Server.Store.Systems;
using Content.Shared.Store;
using Content.Shared._ReclamationProject.Operators;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class OperatorJobsTest
{
    [Test]
    public async Task ExchangeStockMatchesRankAndStartingGear()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var ranks = new[] { "Ghost", "Phantom", "Revenant", "Shade", "Spectre", "Spirit", "Wraith" };
            var medical = new[] { "N14Stimpak", "N14CleanGauze10", "N14RadAwayBloodbag", "ReclamationDoctorsBag" };
            var expected = new HashSet<string>(medical)
            {
                "OperatorsAssaultCarrier", "OperatorsRadioJammer", "OperatorsBreachArmor", "OperatorsBreachHelmet",
                "PowerDrill", "OperatorsJawsOfLife", "N14Welder", "Handcuffs"
            };
            var listings = prototypes.EnumeratePrototypes<ListingPrototype>()
                .Where(l => l.Cost.ContainsKey("OperatorCaps")).ToArray();

            foreach (var rank in ranks)
            {
                var job = prototypes.Index<JobPrototype>("Operators" + rank);
                var gear = prototypes.Index<StartingGearPrototype>("Operators" + rank + "Gear");
                var exchange = job.Special.OfType<AddOperatorExchangeSpecial>().Single();
                Assert.That(gear.Equipment["mask"].Id, Is.EqualTo("ClothingMaskGasSyndicate"), rank);
                Assert.That(gear.Equipment["id"].Id, Is.EqualTo("Operators" + rank + "PipBoy"), rank);
                var armor = rank switch
                {
                    "Wraith" or "Spirit" => "OperatorsCommandStealthSuit",
                    "Ghost" => "OperatorsLightArmor",
                    _ => "OperatorsChineseStealthSuit"
                };
                Assert.That(gear.Equipment["outerClothing"].Id, Is.EqualTo(armor), rank);
                // The former starting coats remain optional purchases.
                if (rank == "Phantom")
                    expected.Add("OperatorsShadeArmor");
                if (rank == "Revenant")
                    expected.Add("OperatorsInfiltratorCoat");
                if (rank == "Shade")
                {
                    var rig = gear.Storage["belt"].Select(item => item.Id).ToArray();
                    Assert.That(rig.Count(id => id == "N14HandheldHealthAnalyzer"), Is.EqualTo(1));
                    Assert.That(rig.Count(id => id == "SurgicalSterileWipe"), Is.EqualTo(1));
                    expected.UnionWith(new[] { "OperatorsSurgicalBelt", "N14Pipboy" });
                }
                if (rank == "Spectre")
                    expected.Add("ClothingOuterVestWeb");
                if (rank == "Spirit")
                    expected.UnionWith(new[] { "N14WeaponSMG12mmAdvanced", "N14TopMagazineSMG12mm", "MagazineBox12" });

                // Identification is issued once. All other kit items accumulate up the ranks.
                expected.UnionWith(gear.Equipment.Where(e => e.Key != "id").Select(e => e.Value.Id));
                expected.UnionWith(gear.Storage.Values.SelectMany(items => items).Select(item => item.Id));
                var stock = listings.Where(l => l.Categories.Contains("OperatorStockMedical") ||
                    l.Categories.Overlaps(exchange.Stock)).ToArray();
                Assert.That(stock.Select(l => l.ProductEntity?.Id), Is.EquivalentTo(expected), rank);
                foreach (var listing in stock)
                {
                    var product = listing.ProductEntity!.Value.Id;
                    var price = product switch
                    {
                        "OperatorsBreachArmor" => 250,
                        "ClothingOuterVestWeb" => 200,
                        "OperatorsBreachHelmet" => 20,
                        "PowerDrill" or "OperatorsJawsOfLife" or "N14Welder" or "Handcuffs" or "SurgicalSterileWipe" => 25,
                        _ when medical.Contains(product) => 25,
                        _ when product.Contains("Magazine") && !product.StartsWith("MagazineBox") => 20,
                        _ => 40
                    };
                    Assert.That(listing.Cost.Count == 1 && listing.Cost["OperatorCaps"] == price, Is.True, listing.ID);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OperatorRosterMatchesWhitelistAndSpawnRouting()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var department = prototypes.Index<DepartmentPrototype>("Operators");
            Assert.That(department.UICategory, Is.EqualTo(DepartmentUICategory.Whitelist));
            Assert.That(OperatorJobs.Ids.Distinct().Count(), Is.EqualTo(7));
            Assert.That(department.Roles.Select(role => role.Id), Is.EquivalentTo(OperatorJobs.Ids));
            Assert.That(OperatorJobs.Contains("Wastelander"), Is.False);
            foreach (var id in OperatorJobs.Ids)
            {
                var job = prototypes.Index<JobPrototype>(id);
                Assert.That(job.Whitelisted && job.HideWithoutJobWhitelist && job.AlwaysUseSpawner, Is.True, id);
                Assert.That(job.StartingGear?.Id, Is.EqualTo(id + "Gear"));
            }
        });
        await pair.CleanReturnAsync();
    }
}
