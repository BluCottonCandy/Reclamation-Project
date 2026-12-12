using Content.Shared._Misfits.LoadoutKit;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BosFieldLoadoutTest
{
    [TestCase("BoSKnight", "BoSPaladin", false)]
    [TestCase("BoSMidKnight", "BoSMidPaladin", true)]
    public async Task PairedRanksShareAllSlotChoices(string knight, string paladin, bool senior)
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var kit = pair.Server.ResolveDependency<IPrototypeManager>().Index<LoadoutKitPrototype>("BrotherhoodOfSteel");
            Assert.That(kit.Slots, Is.Not.Empty);
            foreach (var slot in kit.Slots)
                Assert.That(kit.EntriesFor(knight, slot.Id), Is.EqualTo(kit.EntriesFor(paladin, slot.Id)), slot.Id);

            foreach (var job in new[] { knight, paladin })
            {
                Assert.That(kit.Allows(job, "Primary", "N14WeaponLaserRifleCrude"), Is.True);
                Assert.That(kit.Allows(job, "Primary", "N14WeaponLaserRifle"), Is.True);
                Assert.That(kit.Allows(job, "Misc", "Welder"), Is.EqualTo(senior));
                Assert.That(kit.Allows(job, "Armor", "ReclamationRustedT45"), Is.True);
                Assert.That(kit.Allows(job, "Armor", "MisfitsT45ClothingOuterPowerArmorBoS"), Is.False);
            }
        });
        await pair.CleanReturnAsync();
    }
}
