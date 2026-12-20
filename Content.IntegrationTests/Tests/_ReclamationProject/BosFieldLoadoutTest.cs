using Content.Shared._Misfits.LoadoutKit;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BosFieldLoadoutTest
{
    [Test]
    public async Task HeadKnightCanSelectEveryHeadPaladinOption()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var kit = pair.Server.ResolveDependency<IPrototypeManager>().Index<LoadoutKitPrototype>("BrotherhoodOfSteel");
            Assert.That(kit.Slots, Is.Not.Empty);
            foreach (var slot in kit.Slots)
            {
                foreach (var choice in kit.EntriesFor("BoSMidPaladinCommander", slot.Id))
                {
                    if (choice.Allowed)
                        Assert.That(kit.Allows("BoSHeadKnight", slot.Id, choice.Id.ToString()), Is.True, $"{slot.Id}: {choice.Id}");
                }
            }

            Assert.That(kit.Allows("BoSHeadKnight", "Armor", "MisfitsBoSHeadKnightArmor"), Is.True);
            Assert.That(kit.Allows("BoSHeadKnight", "Armor", "N14ClothingOuterPowerArmorMidwestCommander"), Is.True);
            Assert.That(kit.Allows("BoSHeadKnight", "Armor", "N14ClothingOuterPowerArmorT51BC"), Is.False);
        });
        await pair.CleanReturnAsync();
    }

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
