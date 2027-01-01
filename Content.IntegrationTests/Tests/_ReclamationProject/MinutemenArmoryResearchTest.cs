using System.Linq;
using Content.Server.Lathe;
using Content.Server.Research.Systems;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.Minutemen;
using Content.Shared._ReclamationProject.Weapons.Ranged;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Content.Shared.Movement.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class MinutemenArmoryResearchTest
{
    [Test]
    public async Task SettlementCanUnlockArmoryAndPrintJuggernautAtQuotedCost()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid archive = default, desk = default, press = default;
        EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
        await pair.Server.WaitAssertion(() =>
        {
            archive = Spawn("MilitiaArchive");
            desk = Spawn("MilitiaDesk");
            press = Spawn("MilitiaPress");
        });
        await pair.Server.WaitRunTicks(10);
        await pair.Server.WaitAssertion(() =>
        {
            var user = Spawn("MobHuman");
            var research = em.System<ResearchSystem>();
            var lathe = em.System<LatheSystem>();
            var storage = em.System<SharedMaterialStorageSystem>();
            var machine = em.GetComponent<LatheComponent>(press);
            var suitRecipe = pair.Server.ProtoMan.Index<LatheRecipePrototype>("MilitiaPrintMilitiaJuggernautSuitMk1");
            var chargerRecipe = pair.Server.ProtoMan.Index<LatheRecipePrototype>("MilitiaPrintMilitiaFieldChargerKit");
            foreach (var material in new[] { "SheetSteel10", "SheetSteel10", "MaterialCloth10",
                         "N14IngotIron1", "N14IngotIron1", "N14IngotIron1", "N14IngotIron1" })
                Assert.That(storage.TryInsertMaterialEntity(user, Spawn(material), press), Is.True, material);

            Assert.That(lathe.TryAddToQueue(press, suitRecipe), Is.False);
            Assert.That(lathe.TryAddToQueue(press, chargerRecipe), Is.False);
            research.ModifyServerPoints(archive, 1000);
            bool Buy(string id) => research.UnlockTechnology(desk, "MilitiaTech" + id, user);
            Assert.That(Buy("Juggernaut"), Is.False);
            Assert.That(Buy("Precision"), Is.False);
            foreach (var id in new[] { "Signals", "Patrol", "Attachments", "Rifles", "Precision",
                         "FieldGear", "Inserts", "Marine", "Juggernaut", "Arms", "Muskets", "EnergyWorkbench", "Command" })
            {
                Assert.That(Buy(id), Is.True, id);
                var node = pair.Server.ProtoMan.Index<TechnologyPrototype>("MilitiaTech" + id);
                var printable = lathe.GetAvailableRecipes(press, machine);
                foreach (var recipe in node.RecipeUnlocks)
                    Assert.That(printable.Contains(recipe), Is.True, recipe.Id);
            }

            Assert.That(suitRecipe.Materials["Steel"], Is.EqualTo(2000));
            Assert.That(suitRecipe.Materials["Cloth"], Is.EqualTo(1000));
            Assert.That(suitRecipe.Materials["N14Iron"], Is.EqualTo(400));
            Assert.That(lathe.TryAddToQueue(press, suitRecipe));
            Assert.That(lathe.TryStartProducing(press));
            lathe.FinishProducing(press);
            var suit = em.EntityQuery<StrengthRequiredClothingComponent>().Single().Owner;
            var inventory = em.System<InventorySystem>();
            em.EnsureComponent<SpecialComponent>(user);
            var special = em.System<SharedSpecialSystem>();
            Assert.That(special.TrySetBase(user, SpecialStat.Strength, 7));
            Assert.That(inventory.CanEquip(user, suit, "outerClothing", out var reason), Is.False);
            Assert.That(reason, Is.EqualTo("mm-armor-strength-required"));
            Assert.That(special.TrySetBase(user, SpecialStat.Strength, 8));
            var movement = em.GetComponent<MovementSpeedModifierComponent>(user);
            var walk = movement.CurrentWalkSpeed;
            var sprint = movement.CurrentSprintSpeed;
            Assert.That(inventory.TryEquip(user, suit, "outerClothing"));
            Assert.That(movement.CurrentWalkSpeed, Is.EqualTo(walk * 0.8f).Within(0.001));
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(sprint * 0.8f).Within(0.001));
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(suit, MilitiaArmorInsertSystem.SlotId,
                Spawn("MilitiaArmorInsertBallistic"), null));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BothMk2MusketsKeepChargeUntilFired()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid[] guns = new EntityUid[3];
        await pair.Server.WaitAssertion(() =>
        {
            var ids = new[] { "MinutemenWeaponLaserMusket", "MinutemenWeaponLaserMusketMk2", "MinutemenWeaponHeavyLaserMusketMk2" };
            for (var i = 0; i < ids.Length; i++)
            {
                guns[i] = em.SpawnEntity(ids[i], map.GridCoords);
                var crank = em.GetComponent<CrankChargeComponent>(guns[i]);
                crank.Charges = crank.MaxCharges;
            }
        });
        await pair.RunSeconds(16);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<CrankChargeComponent>(guns[0]).Charges, Is.Zero);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            foreach (var gun in guns.Skip(1))
            {
                var crank = em.GetComponent<CrankChargeComponent>(gun);
                Assert.That(crank.Charges, Is.EqualTo(crank.MaxCharges));
                var shot = new GunShotEvent(user, new());
                em.EventBus.RaiseLocalEvent(gun, ref shot);
                Assert.That(crank.Charges, Is.Zero);
            }
        });
        await pair.CleanReturnAsync();
    }
}
