#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Item;
using Content.Shared.Whitelist;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - guns ported from Monolith (user, 2026-12-28): each one has to shoot, and has to
/// take ammunition the wasteland already carries, so nobody ends up with a gun nothing feeds.</summary>
public sealed class MonolithGunTest
{
    private static readonly string[] Energy =
    {
        "RPWeaponLaserFrost",
        "RPWeaponEnergyShotgunDignity",
        "RPWeaponLaserMGAshstorm",
        "RPWeaponPulseSniperDP40",
        "RPWeaponPlasmaAutopulser",
    };

    /// <summary>gun -> the magazine it starts with, and the cartridge in its chamber.</summary>
    private static readonly Dictionary<string, (string Mag, string? Round)> Ballistic = new()
    {
        ["RPWeaponRifleAK502"] = ("Magazine762Rifle", "N14Cartridge762Rifle"),
        ["RPWeaponRiflePrometheus"] = ("N14MagazineHeavy556Rifle", "N14Cartridge556Rifle"),
        ["RPWeaponLMGHammer"] = ("Magazine762AmmoBelt", "N14Cartridge762Rifle"),
        ["RPWeaponSMGVector"] = ("N14MagazineSMG9mm", "N14CartridgePistol9"),
        ["RPWeaponSMGMasamune"] = ("N14MagazineSMG10mm", "N14CartridgePistol10"),
        ["RPWeaponPistolDamocles"] = ("N14MagazinePistol9mm", "N14CartridgePistol9"),
    };

    [Test]
    public async Task EveryPortedGunIsBuiltLikeOurOwn()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            foreach (var id in Energy.Concat(Ballistic.Keys))
            {
                Assert.That(proto.TryIndex<EntityPrototype>(id, out var gun), Is.True, id);
                Assert.That(gun!.TryGetComponent<GunComponent>(out _, factory), Is.True, $"{id} cannot shoot");
                Assert.That(gun.TryGetComponent<ItemComponent>(out _, factory), Is.True, $"{id} cannot be held");
                Assert.That(gun.Name, Is.Not.EqualTo(id), $"{id} has no name");
                Assert.That(gun.Description, Is.Not.Empty, $"{id} has no description");
                Assert.That(gun.TryGetComponent<ItemSlotsComponent>(out var slots, factory), Is.True, $"{id} has no magazine slot");
                Assert.That(slots!.Slots, Does.ContainKey("gun_magazine"), $"{id} has no magazine slot");
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The energy ones run on our own system, so the desks, the parts and the heat all reach them.</summary>
    [Test]
    public async Task TheEnergyOnesUseOurEnergyWeapons()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            foreach (var id in Energy)
            {
                var gun = proto.Index<EntityPrototype>(id);
                Assert.That(gun.TryGetComponent<EnergyWeaponComponent>(out var energy, factory), Is.True, id);
                Assert.Multiple(() =>
                {
                    Assert.That(energy!.Damage, Is.GreaterThan(0), id);
                    Assert.That(energy.ShotCost, Is.GreaterThan(0), id);
                    Assert.That(energy.CellCharge, Is.GreaterThanOrEqualTo(energy.ShotCost), id);
                    Assert.That(energy.PartsSprite.ToString(), Is.Not.Empty, $"{id} has no parts picture, so the desks cannot tune it");
                });

                gun.TryGetComponent<ItemSlotsComponent>(out var slots, factory);
                var cell = slots!.Slots["gun_magazine"].StartingItem;
                Assert.That(cell, Is.Not.Null, $"{id} starts with no cell");
                Assert.That(proto.HasIndex<EntityPrototype>(cell!.Value.Id), Is.True, $"{id} starts with a cell that does not exist: {cell}");
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Each ported ballistic takes a magazine the wasteland already has, and the tag lets it in.</summary>
    [Test]
    public async Task TheBallisticOnesTakeWastelandAmmunition()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();
        var em = server.EntMan;

        await server.WaitAssertion(() =>
        {
            foreach (var (id, (mag, round)) in Ballistic)
            {
                var gun = proto.Index<EntityPrototype>(id);
                gun.TryGetComponent<ItemSlotsComponent>(out var slots, factory);
                var slot = slots!.Slots["gun_magazine"];

                Assert.That(slot.StartingItem?.Id, Is.EqualTo(mag), id);
                Assert.That(proto.HasIndex<EntityPrototype>(mag), Is.True, $"{id} starts with a magazine that does not exist");

                // The whitelist has to let that very magazine in, or the gun is empty the moment you reload it.
                var spawned = em.SpawnEntity(mag, MapCoordinates.Nullspace);
                Assert.That(slot.Whitelist, Is.Not.Null, id);
                Assert.That(em.System<EntityWhitelistSystem>().IsValid(slot.Whitelist!, spawned), Is.True,
                    $"{id} will not take {mag}");
                em.DeleteEntity(spawned);

                if (round != null)
                {
                    Assert.That(slots.Slots["gun_chamber"].StartingItem?.Id, Is.EqualTo(round), id);
                    Assert.That(proto.HasIndex<EntityPrototype>(round), Is.True, $"{id} chambers a round that does not exist");
                }
            }
        });

        await pair.CleanReturnAsync();
    }
}
