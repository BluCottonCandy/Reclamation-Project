using System.Numerics;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._ReclamationProject.Minutemen;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class MinutemenFieldEquipmentTest
{
    [Test]
    public async Task InsertsFitFactionArmorAndApplyOnceWhileWorn()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var slots = em.System<ItemSlotsSystem>();
            const string slot = MilitiaArmorInsertSystem.SlotId;
            foreach (var model in new[] { "MinutemenClothingOuterVestEnlisted", "MinutemenClothingOuterVestNCO",
                         "MinutemenClothingOuterVestOfficer", "MinutemenLightTrooperArmor", "MinutemenMediumTrooperArmor",
                         "MinutemenHeavyTrooperArmor", "ReclamationMinutemenGeneralPowerArmor" })
            {
                var armor = Spawn(model);
                var plate = Spawn("MilitiaArmorInsertTrauma");
                Assert.That(slots.TryInsert(armor, slot, plate, null), Is.True, model);
                Assert.That(slots.TryEject(armor, slot, null, out var removed), Is.True);
                Assert.That(removed, Is.EqualTo(plate));
            }

            var source = Spawn("Crowbar");
            var damage = em.System<DamageableSystem>();
            foreach (var (id, type, fraction, speedRatio) in new[] {
                         ("Trauma", "Blunt", 1f, 0.9f), ("Ballistic", "Piercing", 1f, 0.9f),
                         ("Diffusion", "Heat", 1f, 0.9f), ("Speed", "Piercing", -0.1f, 1.1f) })
            {
                var user = Spawn("MobHuman");
                var vest = Spawn("MinutemenClothingOuterVestEnlisted");
                Assert.That(em.System<InventorySystem>().TryEquip(user, vest, "outerClothing", force: true));
                var speed = em.GetComponent<MovementSpeedModifierComponent>(user);
                var baseSpeed = speed.CurrentWalkSpeed;
                var wearer = em.GetComponent<DamageableComponent>(user);
                var plate = Spawn("MilitiaArmorInsert" + id);
                Assert.That(slots.TryInsert(vest, slot, plate, null));
                Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(baseSpeed * speedRatio).Within(0.001));
                Assert.That(slots.TryEject(vest, slot, null, out _));
                Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(baseSpeed).Within(0.001));
                Assert.That(slots.TryInsert(vest, slot, plate, null));
                var before = wearer.TotalDamage;
                var hit = new DamageSpecifier();
                hit.DamageDict[type] = 10;
                damage.TryChangeDamage(user, hit, origin: source);
                if (fraction == 1f)
                    Assert.That(wearer.TotalDamage, Is.EqualTo(before), id);
                else
                    Assert.That(wearer.TotalDamage.Float(), Is.GreaterThan(before.Float()), id);
                var integrity = em.GetComponent<DamageableComponent>(plate);
                Assert.That(integrity.TotalDamage.Float(), Is.EqualTo(10f), id);
                damage.TryChangeDamage(user, hit, ignoreResistances: true, origin: source, doPartDamage: false);
                Assert.That(integrity.TotalDamage.Float(), Is.EqualTo(10f), "armor bypass");
                damage.TryChangeDamage(user, hit, doPartDamage: false);
                Assert.That(integrity.TotalDamage.Float(), Is.EqualTo(10f), "internal damage");
                var blast = new Content.Shared.Explosion.BeforeExplodeEvent(hit, "Default", new());
                em.EventBus.RaiseLocalEvent(user, ref blast);
                Assert.That(integrity.TotalDamage.Float(), Is.EqualTo(20f), "explosion");
                Assert.That(slots.TryEject(vest, slot, null, out _));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WindmillRechargesADepletedGatlingCore()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid core = default, charger = default;
        await pair.Server.WaitAssertion(() =>
        {
            var tile = map.GridCoords.Offset(new Vector2(30, 0));
            var grids = em.System<SharedMapSystem>();
            for (var x = 0; x <= 30; x++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, 0)), map.Tile.Tile);
            em.SpawnEntity("MilitiaWind", map.GridCoords);
            charger = em.SpawnEntity("MilitiaFieldCharger", tile);
            core = em.SpawnEntity("N14FusionCore", tile);
            em.System<BatterySystem>().SetCharge(core, 0);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(charger, "charger_slot", core, null));
        });
        await pair.RunSeconds(12);
        await pair.Server.WaitAssertion(() =>
        {
            var receiver = em.GetComponent<ApcPowerReceiverComponent>(charger);
            Assert.That(em.GetComponent<TransformComponent>(charger).Anchored, Is.True, "deployed charger");
            Assert.That(em.GetComponent<ExtensionCableReceiverComponent>(charger).Provider, Is.Not.Null, "windmill connection");
            Assert.That(receiver.Load, Is.Positive, "charger must request power");
            Assert.That(receiver.PowerReceived, Is.Positive, "windmill output");
            Assert.That(em.GetComponent<BatteryComponent>(core).CurrentCharge, Is.Positive);
            var slots = em.System<ItemSlotsSystem>();
            Assert.That(slots.TryEject(charger, "charger_slot", null, out var removed));
            Assert.That(removed, Is.EqualTo(core));
            var gun = em.SpawnEntity("N14WeaponLaserGatling", map.GridCoords);
            slots.TryEject(gun, "gun_magazine", null, out _);
            Assert.That(slots.TryInsert(gun, "gun_magazine", core, null));
        });
        await pair.CleanReturnAsync();
    }
}
