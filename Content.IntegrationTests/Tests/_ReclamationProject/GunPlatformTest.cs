#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - one AK receiver that the other AKs are built from (user, 2026-12-28).
/// Every part has to fit, every build has to have a picture, and the numbers have to actually move.</summary>
public sealed class GunPlatformTest
{
    private const string Receiver = "RPWeaponRifleAK";

    /// <summary>The build -> the parts that have to be fitted for it.</summary>
    private static readonly Dictionary<string, string[]> Builds = new()
    {
        ["akm"] = new[] { "AKWoodFurniture" },
        ["aksu"] = new[] { "AKShortBarrel" },
        ["rpd"] = new[] { "AKHeavyBarrel", "AKBeltFeed" },
        ["aklong"] = new[] { "AKLongBarrel" },
        ["svd"] = new[] { "AKDragunovBarrel", "AKDragunovChamber" },
        ["dmr"] = new[] { "AKMarksmanBarrel", "AKDragunovChamber" },
        ["ak50"] = new[] { "AKFiftyBarrel", "AKFiftyChamber" },
        ["vityaz"] = new[] { "AKVityazBarrel", "AKVityazChamber" },
        ["saiga"] = new[] { "AKSaigaBarrel", "AKSaigaChamber" },
        ["vss"] = new[] { "AKVSSBarrel", "AKVSSChamber" },
        ["vsslong"] = new[] { "AKVSSLongBarrel", "AKVSSChamber" },
    };

    /// <summary>The receiver is a working gun before a single part goes on it.</summary>
    [Test]
    public async Task TheBareReceiverIsAWorkingGun()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            Assert.That(proto.TryIndex<EntityPrototype>(Receiver, out var gun), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(gun!.TryGetComponent<GunComponent>(out _, factory), Is.True, "it cannot shoot");
                Assert.That(gun.TryGetComponent<ItemComponent>(out _, factory), Is.True, "it cannot be held");
                Assert.That(gun.TryGetComponent<GunPlatformComponent>(out var platform, factory), Is.True, "it is not a platform");
                Assert.That(platform!.Platform, Is.EqualTo("ak"));
                Assert.That(platform.Bare.State, Is.Not.Empty, "it has no bare look");
                Assert.That(gun.TryGetComponent<ItemSlotsComponent>(out var slots, factory), Is.True);
                Assert.That(slots!.Slots, Does.ContainKey("gun_magazine"));
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Every part names a slot, a real item, and numbers that do something.</summary>
    [Test]
    public async Task EveryPartIsRealAndChangesSomething()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();
        var loc = server.ResolveDependency<ILocalizationManager>();

        await server.WaitAssertion(() =>
        {
            var parts = proto.EnumeratePrototypes<BallisticPartPrototype>().ToList();
            Assert.That(parts, Is.Not.Empty, "no parts at all");

            foreach (var part in parts)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(part.Platforms, Is.Not.Empty, $"{part.ID} fits nothing");
                    Assert.That(part.Stats, Is.Not.Empty, $"{part.ID} changes nothing");
                    Assert.That(loc.GetString(part.Name), Is.Not.EqualTo(part.Name.ToString()), $"{part.ID} has no name");
                    Assert.That(proto.TryIndex<EntityPrototype>(part.Item, out var item), Is.True,
                        $"{part.ID} points at an item that does not exist: {part.Item}");
                    Assert.That(item!.TryGetComponent<BallisticPartComponent>(out var comp, factory), Is.True,
                        $"{part.Item} is not a part you can pick up");
                    Assert.That(comp!.Part.Id, Is.EqualTo(part.ID), $"{part.Item} points back at the wrong part");
                    Assert.That(part.FitTime, Is.GreaterThan(0), $"{part.ID} fits instantly");
                });

                foreach (var (_, value) in part.Stats)
                    Assert.That(value, Is.GreaterThan(0), $"{part.ID} has a stat at or below zero");
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Each build the receiver can wear has a picture, a name, and parts that exist.</summary>
    [Test]
    public async Task EveryBuildHasAPictureAndParts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();
        var loc = server.ResolveDependency<ILocalizationManager>();

        await server.WaitAssertion(() =>
        {
            var gun = proto.Index<EntityPrototype>(Receiver);
            Assert.That(gun.TryGetComponent<GunPlatformComponent>(out var platform, factory), Is.True);

            var looks = platform!.Looks.Append(platform.Bare).ToList();
            foreach (var look in looks)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(look.State, Is.Not.Empty);
                    Assert.That(loc.GetString(look.Name), Is.Not.EqualTo(look.Name.ToString()), $"{look.State} has no name");
                    foreach (var need in look.Needs)
                        Assert.That(proto.HasIndex<BallisticPartPrototype>(need), Is.True,
                            $"{look.State} needs a part that does not exist: {need}");
                });
            }

            foreach (var (state, _) in Builds)
                Assert.That(platform.Looks.Any(l => l.State == state), Is.True, $"the {state} build is missing");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Fit the parts for a build and the receiver becomes that gun: new look, new name.</summary>
    [Test]
    public async Task FittingThePartsBuildsTheOtherAks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var em = server.EntMan;
        var platforms = em.System<GunPlatformSystem>();
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            foreach (var (state, needed) in Builds)
            {
                var uid = em.SpawnEntity(Receiver, testMap.GridCoords);
                var comp = em.GetComponent<GunPlatformComponent>(uid);
                var bare = em.GetComponent<MetaDataComponent>(uid).EntityName;

                foreach (var id in needed)
                    Assert.That(platforms.FitAt((uid, comp), proto.Index<BallisticPartPrototype>(id), false, FitGrade.Fitted),
                        Is.True, $"{id} would not fit the receiver");

                Assert.Multiple(() =>
                {
                    Assert.That(comp.Look, Is.EqualTo(state), $"fitting {string.Join(", ", needed)} did not build the {state}");
                    Assert.That(em.GetComponent<MetaDataComponent>(uid).EntityName, Is.Not.EqualTo(bare),
                        $"the {state} build is still called {bare}");
                    Assert.That(comp.Fitted, Has.Count.EqualTo(needed.Length));
                });

                em.DeleteEntity(uid);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>A fitted part moves the gun's numbers, and taking it off puts them back.</summary>
    [Test]
    public async Task PartsMoveTheNumbersAndComeBackOff()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var em = server.EntMan;
        var platforms = em.System<GunPlatformSystem>();
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity(Receiver, testMap.GridCoords);
            var comp = em.GetComponent<GunPlatformComponent>(uid);
            var gun = em.GetComponent<GunComponent>(uid);

            // The event-driven numbers live in the Modified fields, which is what the gun actually shoots with.
            var stockRate = gun.FireRateModified;
            var stockSpread = gun.MaxAngleModified.Theta;

            // The long barrel trades rate of fire for a much tighter group.
            platforms.FitAt((uid, comp), proto.Index<BallisticPartPrototype>("AKLongBarrel"), false, FitGrade.Fitted);
            Assert.Multiple(() =>
            {
                Assert.That(gun.FireRateModified, Is.LessThan(stockRate), "the long barrel did not slow it down");
                Assert.That(gun.MaxAngleModified.Theta, Is.LessThan(stockSpread), "the long barrel did not tighten it up");
            });

            platforms.TakeOff((uid, comp), BallisticPartSlot.Barrel, uid);
            Assert.Multiple(() =>
            {
                Assert.That(comp.Fitted, Is.Empty, "the barrel would not come off");
                Assert.That(gun.FireRateModified, Is.EqualTo(stockRate).Within(0.001f), "the rate of fire did not go back");
                Assert.That(gun.MaxAngleModified.Theta, Is.EqualTo(stockSpread).Within(0.001), "the spread did not go back");
            });

            em.DeleteEntity(uid);
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>A rough field fit makes the part's bad side worse; a tuned one softens it. The good side never moves.</summary>
    [Test]
    public async Task FitQualityOnlyTouchesTheBadSide()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var part = proto.Index<BallisticPartPrototype>("AKShortBarrel");

            // Short barrel: faster to shoot (good), weaker and wilder (bad).
            var roughBad = GunPlatformMath.Value(part, BallisticStat.Spread, false, FitGrade.Rough);
            var fittedBad = GunPlatformMath.Value(part, BallisticStat.Spread, false, FitGrade.Fitted);
            var tunedBad = GunPlatformMath.Value(part, BallisticStat.Spread, false, FitGrade.Tuned);

            Assert.Multiple(() =>
            {
                Assert.That(roughBad, Is.GreaterThan(fittedBad), "a rough fit should scatter more");
                Assert.That(tunedBad, Is.LessThan(fittedBad), "a tuned fit should scatter less");

                foreach (var grade in new[] { FitGrade.Rough, FitGrade.Fitted, FitGrade.Tuned })
                    Assert.That(GunPlatformMath.Value(part, BallisticStat.FireRate, false, grade),
                        Is.EqualTo(1.1f).Within(0.0001f), "fit quality must never touch the good side");

                // A match part has almost no bad side left.
                Assert.That(GunPlatformMath.Value(part, BallisticStat.Spread, true, FitGrade.Fitted),
                    Is.LessThan(tunedBad), "a match part should be better than a tuned ordinary one");
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>A part only goes on the receiver it was made for, and only one part per slot.</summary>
    [Test]
    public async Task OnePartPerSlotAndOnlyOnItsOwnReceiver()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var em = server.EntMan;
        var platforms = em.System<GunPlatformSystem>();
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity(Receiver, testMap.GridCoords);
            var comp = em.GetComponent<GunPlatformComponent>(uid);

            var first = proto.Index<BallisticPartPrototype>("AKShortBarrel");
            var second = proto.Index<BallisticPartPrototype>("AKHeavyBarrel");

            Assert.That(platforms.FitAt((uid, comp), first, false, FitGrade.Fitted), Is.True);
            Assert.That(platforms.FitAt((uid, comp), second, false, FitGrade.Fitted), Is.False,
                "two barrels went on the same receiver");

            em.DeleteEntity(uid);
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The bench exists, takes a receiver and nothing else, and opens its own window.</summary>
    [Test]
    public async Task TheGunsmithBenchTakesAReceiver()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            Assert.That(proto.TryIndex<EntityPrototype>("RPGunsmithBench", out var bench), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(bench!.TryGetComponent<GunsmithBenchComponent>(out var comp, factory), Is.True);
                Assert.That(bench.TryGetComponent<ItemSlotsComponent>(out var slots, factory), Is.True);
                Assert.That(slots!.Slots, Does.ContainKey(comp!.GunSlotId), "the clamp is missing");
                Assert.That(slots.Slots[comp.GunSlotId].Whitelist, Is.Not.Null, "anything at all can go in the clamp");
                Assert.That(comp.TunedAt, Is.GreaterThan(comp.SmartEnough),
                    "fitting one properly should be harder than working the bench at all");
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The receiver and its parts can be bought somewhere, or nobody will ever hold one.</summary>
    [Test]
    public async Task TheReceiverAndItsPartsAreSoldSomewhere()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var sold = new HashSet<string>();
            foreach (var category in proto.EnumeratePrototypes<Content.Shared._NC.Trade.StoreCategoryStructuredPrototype>())
            {
                foreach (var entry in category.Entries)
                    sold.Add(entry.Proto);
            }

            Assert.That(sold, Does.Contain(Receiver), "nowhere sells the receiver");
            Assert.That(sold, Does.Contain("RPGunsmithBench"), "nowhere sells the bench");

            // Players build theirs from the AK. The ready-made guns are for spawning only, never a loadout (user, 2026-12-30).
            var given = new HashSet<string>();
            foreach (var loadout in proto.EnumeratePrototypes<Content.Shared.Clothing.Loadouts.Prototypes.LoadoutPrototype>())
                given.UnionWith(loadout.Items.Select(item => item.Id));
            foreach (var gear in proto.EnumeratePrototypes<Content.Shared.Roles.StartingGearPrototype>())
                given.UnionWith(gear.Equipment.Values.Concat(gear.Inhand).Concat(gear.Storage.Values.SelectMany(items => items)).Select(item => item.Id));
            foreach (var gun in proto.EnumeratePrototypes<EntityPrototype>().Where(p => p.ID == "RPWeaponRifleSVD" || p.Parents?.Contains(Receiver) == true))
            {
                Assert.That(sold, Does.Not.Contain(gun.ID), $"{gun.ID} is for sale");
                Assert.That(given, Does.Not.Contain(gun.ID), $"{gun.ID} is in a loadout");
            }

            // The .50 barrel and chamber are for finding, not for sale (user, 2026-12-30). Nor are parts that only fit the old
            // Dragunov, which nobody can get without it being spawned.
            var found = new[] { "AKFiftyBarrel", "AKFiftyChamber" };
            foreach (var part in proto.EnumeratePrototypes<BallisticPartPrototype>())
                Assert.That(sold.Contains(part.Item.Id), Is.EqualTo(!found.Contains(part.ID) && part.Platforms.Contains("ak")), $"{part.ID} is sold when it should not be, or the other way round");
        });

        await pair.CleanReturnAsync();
    }
}
