// #Reclamation Project - the Forged's fire shells fit every shotgun in the game (user, 2026-12-27).
using System.Collections.Generic;
using System.Linq;
using Content.Shared.Tag;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Whitelist;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class ForgedFireShellTest
{
    private static readonly string[] Shells =
    {
        "ForgedFireShell",     // 12 gauge
        "ForgedFireShell20",   // 20 gauge
        "ForgedFireShell50",   // .50
    };

    /// <summary>Whatever shell a shotgun takes, there is a burning version of it.</summary>
    [Test]
    public async Task EveryShotgunTakesAFireShell()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var protos = server.ResolveDependency<IPrototypeManager>();
        var em = server.ResolveDependency<IEntityManager>();
        var tags = em.System<TagSystem>();

        // What our fire shells answer to.
        var ours = new HashSet<string>();
        await server.WaitAssertion(() =>
        {
            foreach (var id in Shells)
            {
                Assert.That(protos.TryIndex<EntityPrototype>(id, out var proto), $"{id} exists");
                Assert.That(proto!.TryGetComponent<TagComponent>(out var tag, em.ComponentFactory), $"{id} is tagged");
                foreach (var t in tag!.Tags)
                    ours.Add(t.Id);
            }

            var missing = new List<string>();
            foreach (var proto in protos.EnumeratePrototypes<EntityPrototype>())
            {
                if (proto.Abstract || !proto.TryGetComponent<BallisticAmmoProviderComponent>(out var ammo, em.ComponentFactory))
                    continue;
                var wanted = ammo.Whitelist?.Tags?.Select(t => t.Id).ToList();
                if (wanted == null || wanted.Count == 0)
                    continue;
                // Only guns and their boxes that feed on shotgun shells.
                if (!wanted.Any(t => t.Contains("ShellShotgun")))
                    continue;
                if (!wanted.Any(ours.Contains))
                    missing.Add($"{proto.ID} takes {string.Join("/", wanted)}");
            }

            Assert.That(missing, Is.Empty, "these take shotgun shells but no fire shell fits them");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>12 gauge is 12 gauge: station shells and wasteland shells fit each other's shotguns.</summary>
    [Test]
    public async Task StationAndWastelandShellsSwap()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var id in new[] { "ShellShotgun", "ShellShotgunSlug", "ShellShotgunIncendiary", "N14ShellShotgun12", "ForgedFireShell" })
            {
                Assert.That(protos.TryIndex<EntityPrototype>(id, out var proto), $"{id} exists");
                Assert.That(proto!.TryGetComponent<TagComponent>(out var tag, em.ComponentFactory), $"{id} is tagged");
                var tags = tag!.Tags.Select(t => t.Id).ToList();
                Assert.That(tags, Does.Contain("ShellShotgun"), $"{id} should fit a station shotgun");
                Assert.That(tags, Does.Contain("N14ShellShotgun12"), $"{id} should fit a 12 gauge shotgun");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The Forged are off the cryolator for now (user, 2026-12-27).</summary>
    [Test]
    public async Task ForgedHaveNoCryolator()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var gear in protos.EnumeratePrototypes<Content.Shared.Roles.StartingGearPrototype>())
            {
                if (!gear.ID.Contains("Forged"))
                    continue;
                var all = gear.Equipment.Values.Concat(gear.Inhand).Concat(gear.Storage.Values.SelectMany(x => x));
                Assert.That(all, Has.No.Member("N14Cryolator"), $"{gear.ID} still hands out a cryolator");
                Assert.That(all, Has.No.Member("N14CryoCell"), $"{gear.ID} still hands out cryo cells");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The Forge Keeper carries six tranquilizer shells (user, 2026-12-27).</summary>
    [Test]
    public async Task TheForgeKeeperCarriesTranquilizerShells()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var gear = proto.Index<Content.Shared.Roles.StartingGearPrototype>("ForgemasterGear");
            var back = gear.Storage.TryGetValue("back", out var items) ? items : new List<EntProtoId>();
            Assert.That(back.Count(id => id.Id == "ShellTranquilizer"), Is.EqualTo(6),
                "six tranquilizer shells in the Forge Keeper's pack");
        });
        await pair.CleanReturnAsync();
    }
}
