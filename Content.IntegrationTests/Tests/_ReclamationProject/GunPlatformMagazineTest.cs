#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>The AK's magazines and barrels: they fit, they hold what they say, and the gun looks like what is on it.</summary>
[TestFixture]
public sealed class GunPlatformMagazineTest
{
    private const string Ak = "RPWeaponRifleAK";
    private const string Slot = "gun_magazine";

    private static readonly (string Proto, string Kind, int Rounds)[] Magazines =
    {
        ("Magazine762Rifle", "762-30", 30), ("RPMagazineAKShort", "762-20", 20), ("RPMagazineAKLong", "762-40", 40),
        ("RPMagazineAKTaped", "762-60", 30), ("RPMagazineAKDrum", "762-75", 75),
        ("RPMagazine762RifleAP", "762-30", 30), ("RPMagazine762RifleHP", "762-30", 30), ("RPMagazine762RifleFire", "762-30", 30),
    };

    private static readonly (string Proto, string Kind, int Rounds)[] Magazines308 =
    {
        ("Magazine308RifleSniper", "308-10", 10), ("Magazine308Rifle", "308-21", 21), ("Magazine308RifleLong", "308-40", 40),
        ("RPMagazine308RifleAP", "308-21", 21), ("RPMagazine308RifleHP", "308-21", 21), ("RPMagazine308RifleFire", "308-21", 21),
    };

    private static readonly (string Proto, string Kind, int Rounds)[] Magazines9 =
    {
        ("N14MagazineSMG9mm", "9-30", 31), ("RPMagazineVityazShort", "9-20", 20), ("RPMagazineVityazTaped", "9-60", 30),
        ("N14MagazineSMG9mmDrum", "9-71", 71),
        ("RPN14MagazineSMG9mmAP", "9-30", 31), ("RPN14MagazineSMG9mmHP", "9-30", 31), ("RPN14MagazineSMG9mmFire", "9-30", 31),
    };

    private static readonly (string Proto, string Kind, int Rounds)[] Magazines12 =
    {
        ("RPMagazineSaigaShort", "12-5", 5), ("RPMagazineSaiga", "12-8", 8), ("RPMagazineSaigaDrum", "12-20", 20),
        ("N14MagazineShotgun12", "12-20", 8), ("RPMagazineSaigaSlug", "12-8", 8), ("RPMagazineSaigaFire", "12-8", 8),
        ("RPMagazineSaigaFlechette", "12-8", 8), ("RPMagazineSaigaBeanbag", "12-8", 8),
    };

    private static readonly (string Proto, string Kind, int Rounds)[] Magazines50 =
    {
        ("RPMagazineFiftyShort", "50-5", 5), ("RPMagazineFifty", "50-10", 10), ("RPMagazineFiftyLong", "50-20", 20),
        ("RPMagazineFiftyAP", "50-10", 10), ("RPMagazineFiftyFire", "50-10", 10), ("RPMagazineFiftyOP", "50-10", 10),
    };

    private static readonly (string Proto, string Kind, int Rounds)[] Magazines939 =
    {
        ("RPMagazine939", "939-10", 10), ("RPMagazine939Long", "939-20", 20), ("RPMagazine939Extended", "939-30", 30), ("RPMagazine939AP", "939-10", 10),
    };

    /// <summary>Every AK stock that is not the folding one.</summary>
    private static readonly string[] Stocks =
    {
        "RPBallisticPartAKWoodStock", "RPBallisticPartAKMarksmanStock", "RPBallisticPartAKPaddedStock",
        "RPGunStockAKSkeleton", "RPGunStockAKTactical", "RPGunStockAKHeavy", "RPGunStockAKVal", "RPGunStockAKVssm",
    };

    /// <summary>Every magazine on every barrel: right rounds, and a picture that exists on the client.</summary>
    [Test]
    public async Task TheGunShowsWhatIsOnIt()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var protos = server.ResolveDependency<IPrototypeManager>();
        var builds = new (string State, string Name, string[] Parts)[]
        {
            ("akms", "AKMS", System.Array.Empty<string>()), ("aksu", "AK-74U", new[] { "AKShortBarrel" }),
            ("aklong", "long-barrelled AKMS", new[] { "AKLongBarrel" }),
            ("svd", "SVD", new[] { "AKDragunovBarrel", "AKDragunovChamber" }),
            ("dmr", "AK-308 DMR", new[] { "AKMarksmanBarrel", "AKDragunovChamber" }),
            ("ak50", "AK-50", new[] { "AKFiftyBarrel", "AKFiftyChamber" }),
            ("vityaz", "Vityaz", new[] { "AKVityazBarrel", "AKVityazChamber" }),
            ("saiga", "Saiga-12", new[] { "AKSaigaBarrel", "AKSaigaChamber" }),
            ("vss", "VSS", new[] { "AKVSSBarrel", "AKVSSChamber" }), ("vsslong", "long-barrelled VSS", new[] { "AKVSSLongBarrel", "AKVSSChamber" }),
            ("rpd", "RPK", new[] { "AKHeavyBarrel" }), ("akm", "AKM", new[] { "AKWoodFurniture" }),
        };
        EntityUid gun = default;
        NetEntity net = default;

        foreach (var (state, name, parts) in builds)
        {
            await server.WaitAssertion(() =>
            {
                gun = em.SpawnEntity(Ak, map.GridCoords);
                net = em.GetNetEntity(gun);
                foreach (var part in parts)
                    Assert.That(em.System<GunPlatformSystem>().FitAt((gun, em.GetComponent<GunPlatformComponent>(gun)),
                        protos.Index<BallisticPartPrototype>(part), false, FitGrade.Fitted), Is.True);
                Assert.That(em.GetComponent<MetaDataComponent>(gun).EntityName, Is.EqualTo(name));
            });

            var fits = state switch { "svd" or "dmr" => Magazines308, "ak50" => Magazines50, "vityaz" => Magazines9, "saiga" => Magazines12, "vss" or "vsslong" => Magazines939, _ => Magazines };
            // The two short builds come with a folding stock, so they never show a butt of their own.
            var worn = state is "aksu" or "vityaz" ? $"{state}-cut" : state;
            foreach (var (proto, kind, rounds) in fits)
            {
                await server.WaitAssertion(() =>
                {
                    var slots = em.System<ItemSlotsSystem>();
                    if (slots.TryEject(gun, Slot, null, out var old))
                        em.DeleteEntity(old);
                    var magazine = em.SpawnEntity(proto, map.GridCoords);
                    Assert.That(em.System<TapedMagazineSystem>().Rounds(magazine), Is.EqualTo(rounds), proto);
                    Assert.That(slots.TryInsert(gun, Slot, magazine, null), Is.True, $"{proto} will not go in");
                });
                await pair.RunTicksSync(5);
                await pair.Client.WaitAssertion(() => CheckLayers(pair.Client.EntMan, net, worn, $"mag-{kind}{(state == "svd" ? "-svd" : "")}"));
            }

            await server.WaitAssertion(() =>
            {
                var slots = em.System<ItemSlotsSystem>();
                Assert.That(slots.TryEject(gun, Slot, null, out var old), Is.True);
                em.DeleteEntity(old);
                Swap(em, gun, "ReclamationGunFoldingStock", map.GridCoords);
                foreach (var stock in Stocks)
                    Swap(em, gun, stock, map.GridCoords);
            });
            await pair.RunTicksSync(5);
            // No magazine drawn, and no solid butt left behind the folding one.
            await pair.Client.WaitAssertion(() => CheckLayers(pair.Client.EntMan, net, $"{state}-cut", null));
            await server.WaitPost(() => em.DeleteEntity(gun));
        }

        await pair.CleanReturnAsync();
    }

    private static void Swap(IEntityManager em, EntityUid gun, string stock, EntityCoordinates where)
    {
        var slots = em.System<ItemSlotsSystem>();
        if (slots.GetItemOrNull(gun, GunAttachmentsSystem.StockSlotId) != null)
        {
            Assert.That(slots.TryEject(gun, GunAttachmentsSystem.StockSlotId, null, out var old), Is.True);
            em.DeleteEntity(old);
        }
        Assert.That(slots.TryInsert(gun, GunAttachmentsSystem.StockSlotId, em.SpawnEntity(stock, where), null), Is.True, $"{stock} will not go on");
    }

    /// <summary>The AK-74U's own stock: there when it is built, foldable, and never left over.</summary>
    [Test]
    public async Task TheShortBuildsComeWithAStockThatFolds()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var protos = server.ResolveDependency<IPrototypeManager>();
        EntityUid gun = default;
        int BuiltIn() => em.EntityQuery<GunBuiltInStockComponent>(true).Count();
        EntityUid? Stock() => em.System<ItemSlotsSystem>().GetItemOrNull(gun, GunAttachmentsSystem.StockSlotId);

        foreach (var (barrel, chamber) in new (string, string?)[] { ("AKShortBarrel", null), ("AKVityazBarrel", "AKVityazChamber") })
        {
            await server.WaitAssertion(() =>
            {
                gun = em.SpawnEntity(Ak, map.GridCoords);
                var comp = em.GetComponent<GunPlatformComponent>(gun);
                foreach (var part in new[] { barrel, chamber })
                    if (part != null)
                        Assert.That(em.System<GunPlatformSystem>().FitAt((gun, comp), protos.Index<BallisticPartPrototype>(part), false, FitGrade.Fitted), Is.True);
            });
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(Stock(), Is.Not.Null, $"{barrel} came with no stock");
                Assert.That(em.HasComponent<GunFoldingStockComponent>(Stock()), Is.True);
                var spread = em.GetComponent<GunComponent>(gun).MaxAngleModified;
                em.System<Content.Server._ReclamationProject.GunAttachments.GunAttachmentPartsSystem>().ToggleStock((gun, em.GetComponent<GunAttachmentsComponent>(gun)), gun);
                Assert.That(em.GetComponent<GunAttachmentsComponent>(gun).StockFolded, Is.True);
                Assert.That(em.GetComponent<GunComponent>(gun).MaxAngleModified.Theta, Is.GreaterThan(spread.Theta), "folding it cost nothing");
            });
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.GetComponent<ItemComponent>(gun).Size.Id, Is.EqualTo("Normal"), "folded, it is no smaller");
                // Pull it off by hand: it must not turn into a spare stock.
                Assert.That(em.System<ItemSlotsSystem>().TryEject(gun, GunAttachmentsSystem.StockSlotId, null, out _), Is.True);
            });
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(Stock(), Is.Not.Null, "its own stock did not come back");
                Assert.That(BuiltIn(), Is.EqualTo(1), "pulling it off made a spare one");
                Assert.That(em.GetComponent<ItemComponent>(gun).Size.Id, Is.EqualTo("Large"));
                Swap(em, gun, "RPGunStockAKTactical", map.GridCoords);
            });
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(BuiltIn(), Is.Zero, "it is still about after another stock went on");
                Assert.That(em.System<ItemSlotsSystem>().TryEject(gun, GunAttachmentsSystem.StockSlotId, null, out var tactical), Is.True);
                em.DeleteEntity(tactical);
            });
            await pair.RunTicksSync(5);
            await server.WaitPost(() => em.System<GunPlatformSystem>().TakeOff((gun, em.GetComponent<GunPlatformComponent>(gun)), BallisticPartSlot.Barrel, gun));
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(Stock(), Is.Null, "the stock stayed after the barrel came off");
                Assert.That(BuiltIn(), Is.Zero);
                em.DeleteEntity(gun);
            });
        }
        await pair.CleanReturnAsync();
    }

    private static void CheckLayers(IEntityManager client, NetEntity net, string body, string? magazine)
    {
        var sprite = client.GetComponent<SpriteComponent>(client.GetEntity(net));
        Assert.That(sprite.LayerMapTryGet("base", out var bodyIndex), Is.True);
        Assert.That(sprite[bodyIndex].RsiState.Name, Is.EqualTo(body));
        Assert.That(sprite[bodyIndex].ActualRsi!.TryGetState(body, out _), Is.True, $"no picture called {body}");
        Assert.That(sprite.LayerMapTryGet("platformMagazine", out var index), Is.True);
        Assert.That(sprite[index].Visible, Is.EqualTo(magazine != null));
        if (magazine == null)
            return;
        Assert.That(sprite[index].RsiState.Name, Is.EqualTo(magazine));
        Assert.That(sprite[index].ActualRsi!.TryGetState(magazine, out _), Is.True, $"no picture called {magazine}");
    }

    /// <summary>Every magazine of a calibre comes with every round and empty, all of it fits the box, and all of it goes in the gun.</summary>
    [TestCase("762", "RPWeaponRifleAK", 42)]
    [TestCase("9mm", "RPWeaponRifleAKVityaz", 24)]
    [TestCase("12", "RPWeaponRifleAKSaiga", 28)]
    [TestCase("308", "RPWeaponRifleAKDragunov", 18)]
    [TestCase("50", "RPWeaponRifleAKFifty", 15)]
    [TestCase("939", "RPWeaponRifleAKVSS", 9)]
    public async Task EveryVersionOfEveryMagazine(string calibre, string build, int count)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.EntMan;
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var taped = em.System<TapedMagazineSystem>();
            var guns = new List<EntityUid> { em.SpawnEntity(build, map.GridCoords) };
            // The short and belt magazines go in with their own feeds.
            foreach (var feed in calibre == "762" ? new[] { "AKShortFeed", "AKBeltFeed" } : System.Array.Empty<string>())
            {
                var gun = em.SpawnEntity(build, map.GridCoords);
                Assert.That(em.System<GunPlatformSystem>().FitAt((gun, em.GetComponent<GunPlatformComponent>(gun)), protos.Index<BallisticPartPrototype>(feed), false, FitGrade.Fitted), Is.True);
                guns.Add(gun);
            }
            foreach (var gun in guns)
            {
                if (slots.TryEject(gun, Slot, null, out var old))
                    em.DeleteEntity(old);
            }

            var box = em.SpawnEntity($"RPBoxAllMagazines{calibre}", map.GridCoords);
            var inside = em.GetComponent<Content.Shared.Storage.StorageComponent>(box).Container.ContainedEntities.ToArray();
            Assert.That(inside, Has.Length.EqualTo(count), "they do not all fit in the box");
            Assert.Multiple(() =>
            {
                foreach (var magazine in inside)
                {
                    var id = em.GetComponent<MetaDataComponent>(magazine).EntityPrototype!.ID;
                    var room = em.GetComponent<Content.Shared.Weapons.Ranged.Components.BallisticAmmoProviderComponent>(magazine).Capacity;
                    Assert.That(taped.Rounds(magazine), Is.EqualTo(id.EndsWith("Empty") ? 0 : room), id);
                    var fits = guns.FirstOrDefault(gun => slots.TryInsert(gun, Slot, magazine, null));
                    Assert.That(fits.IsValid(), Is.True, $"{id} goes in no gun");
                    if (fits.IsValid())
                        slots.TryEject(fits, Slot, null, out _);
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryMagazineGoesStraightInAndTheTapedPairTurnsOver()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid user = default, gun = default;

        await server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            gun = em.SpawnEntity(Ak, map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            foreach (var (proto, _, _) in Magazines)
            {
                var magazine = em.SpawnEntity(proto, map.GridCoords);
                Assert.That(hands.TryPickupAnyHand(user, magazine), Is.True);
                em.EventBus.RaiseLocalEvent(gun, new InteractUsingEvent(user, magazine, gun, map.GridCoords));
                Assert.That(em.System<ItemSlotsSystem>().GetItemOrNull(gun, Slot), Is.EqualTo(magazine), $"{proto} did not go straight in");
                foreach (var held in hands.EnumerateHeld(user).ToList())
                    em.DeleteEntity(held);
            }

            var taped = em.System<TapedMagazineSystem>();
            var pack = em.SpawnEntity("RPMagazineAKTaped", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(user, pack), Is.True);
            em.GetComponent<BallisticAmmoProviderComponent>(pack).UnspawnedCount = 0;
            Assert.That(taped.Rounds(pack), Is.Zero);

            var other = taped.Flip(pack, user);
            Assert.That(other, Is.Not.Null.And.Not.EqualTo(pack));
            Assert.That(hands.IsHolding(user, other, out _), Is.True, "the full side is not in the hand");
            Assert.That(taped.Rounds(other!.Value), Is.EqualTo(30));
            Assert.That(taped.Flip(other.Value, user), Is.EqualTo(pack), "it will not turn back");
        });
        await pair.CleanReturnAsync();
    }
}
