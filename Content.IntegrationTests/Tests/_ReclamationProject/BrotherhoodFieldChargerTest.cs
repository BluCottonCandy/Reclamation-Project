using System.Linq;
using Content.Shared.Inventory;
using Content.Shared.Examine;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._ReclamationProject.PowerArmor;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BrotherhoodFieldChargerTest
{
    [Test]
    public async Task ExtendedCoreFitsArmorButNotGatlingAndGaugeFollowsTheWearer()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var armor = em.SpawnEntity("N14ClothingOuterPowerArmorT51", map.GridCoords);
            var gatling = em.SpawnEntity("N14WeaponLaserGatling", map.GridCoords);
            var extended = em.SpawnEntity("BoSExtendedFusionCore", map.GridCoords);
            var power = em.System<Content.Server._ReclamationProject.PowerArmor.FusionCorePoweredSystem>();
            var slots = em.System<ItemSlotsSystem>();
            Assert.That(slots.TryEject(gatling, "gun_magazine", null, out var stockCore));
            Assert.That(slots.TryInsert(gatling, "gun_magazine", extended, null), Is.False);
            Assert.That(slots.TryInsert(gatling, "gun_magazine", stockCore!.Value, null));
            Assert.That(power.TryInsertCoreIntoSuit(armor, extended, user));
            var rig = power.GetSuitPowerSystems(armor)!.Value;
            var inventory = em.System<InventorySystem>();
            Assert.That(inventory.TryEquip(user, armor, "outerClothing", silent: true, force: true));
            power.UpdatePowered(rig);
            Assert.That(em.GetComponent<FusionCoreChargeDisplayComponent>(user).Percent, Is.EqualTo(100));
            var batteries = em.System<BatterySystem>();
            batteries.SetCharge(extended, 7500);
            power.UpdatePowered(rig);
            Assert.That(em.GetComponent<FusionCoreChargeDisplayComponent>(user).Percent, Is.EqualTo(50));
            batteries.SetCharge(extended, 0);
            power.UpdatePowered(rig);
            Assert.That(em.GetComponent<FusionCoreChargeDisplayComponent>(user).Percent, Is.Zero);
            Assert.That(power.YankCoreFromWearer(user, user), Is.EqualTo(extended));
            Assert.That(em.GetComponent<FusionCoreChargeDisplayComponent>(user).Percent, Is.EqualTo(-1));
            Assert.That(inventory.TryUnequip(user, "outerClothing", true, true));
            power.UpdatePowered(rig);
            Assert.That(em.HasComponent<FusionCoreChargeDisplayComponent>(user), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("PowerCellRecharger", 1200)]
    [TestCase("WeaponCapacitorRecharger", 1200)]
    [TestCase("TurboItemRecharger", 240)]
    [TestCase("BoSExpeditionCharger", 1200)]
    public async Task ExtendedCoreFitsAndChargesAtTheRatedSpeed(string chargerPrototype, int secondsToRecharge)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid charger = default, core = default, user = default;
        float chargeBefore = 0;
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            charger = em.SpawnEntity(chargerPrototype, map.GridCoords);
            core = em.SpawnEntity("BoSExtendedFusionCore", map.GridCoords);
            var suit = em.SpawnEntity("N14ClothingPowerSystemsBack", map.GridCoords);
            var armor = em.GetComponent<FusionCorePoweredComponent>(suit);
            var battery = em.GetComponent<BatteryComponent>(core);
            Assert.That(battery.CurrentCharge / armor.DrainPerSecond, Is.EqualTo(3600f).Within(1f));
            em.System<BatterySystem>().SetCharge(core, 0);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(charger, "charger_slot", core, null), Is.True);
            var reading = em.System<ExamineSystemShared>().GetExamineText(charger, user).ToString();
            Assert.That(reading, Does.Contain("extended-life fusion core").IgnoreCase);
            Assert.That(reading, Does.Contain("0% charge"));
        });

        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<BatteryComponent>(core).CurrentCharge, Is.Zero);
            em.GetComponent<ApcPowerReceiverComponent>(charger).NeedsPower = false;
            if (chargerPrototype == "BoSExpeditionCharger")
            {
                var fold = em.System<SharedVerbSystem>().GetLocalVerbs(charger, user, typeof(AlternativeVerb))
                    .Single(v => v.Text == "Fold up");
                fold.Act!();
            }
        });

        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(charger), Is.True);
            Assert.That(em.System<ItemSlotsSystem>().GetItemOrNull(charger, "charger_slot"), Is.EqualTo(core));
            chargeBefore = em.GetComponent<BatteryComponent>(core).CurrentCharge;
            Assert.That(chargeBefore, Is.Positive);
        });

        var ticks = pair.SecondsToTicks(2);
        await pair.RunTicksSync(ticks);
        await pair.Server.WaitAssertion(() =>
        {
            var battery = em.GetComponent<BatteryComponent>(core);
            var elapsed = ticks * pair.Server.Timing.TickPeriod.TotalSeconds;
            var rate = (battery.CurrentCharge - chargeBefore) / elapsed;
            Assert.That(battery.MaxCharge / rate, Is.EqualTo(secondsToRecharge).Within(1));
        });
        if (chargerPrototype == "BoSExpeditionCharger")
        {
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.System<ItemSlotsSystem>().TryEject(charger, "charger_slot", null, out var ejected), Is.True);
                Assert.That(ejected, Is.EqualTo(core));
                var fold = em.System<SharedVerbSystem>().GetLocalVerbs(charger, user, typeof(AlternativeVerb))
                    .Single(v => v.Text == "Fold up");
                fold.Act!();
            });
            await pair.RunSeconds(4);
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.EntityExists(core));
                Assert.That(em.EntityExists(charger), Is.False);
                Assert.That(em.System<EntityLookupSystem>().GetEntitiesInRange(map.GridCoords, 2)
                    .Any(e => em.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID == "BoSExpeditionChargerKit"));
            });
        }
        await pair.CleanReturnAsync();
    }
}
