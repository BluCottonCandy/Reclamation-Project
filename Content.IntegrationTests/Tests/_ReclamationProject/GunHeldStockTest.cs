using System.Collections.Generic;
using System.Linq;
using Content.Client._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - the gun in your hands and on your back shows the stock that is really on it, folded or not.</summary>
[TestFixture]
public sealed class GunHeldStockTest
{
    [TestCase("ReclamationGunFoldingStock", "wire-out_a", "m54-folding_a", HandLocation.Right)]
    [TestCase("ReclamationGunFoldingStock", "wire-out_a", "m54-folding_a", HandLocation.Left)]
    [TestCase("RPBallisticPartAKWoodStock", "wood_a", null, HandLocation.Right)]
    [TestCase("RPBallisticPartAKMarksmanStock", "marksman_a", null, HandLocation.Right)]
    [TestCase("RPBallisticPartAKPaddedStock", "padded_a", null, HandLocation.Right)]
    [TestCase("RPGunStockAKSkeleton", "skeleton_a", null, HandLocation.Right)]
    [TestCase("RPGunStockAKTactical", "tactical_a", null, HandLocation.Right)]
    [TestCase("RPGunStockAKHeavy", "heavy_a", null, HandLocation.Right)]
    [TestCase("RPGunStockAKVal", "val_a", "val-folded_a", HandLocation.Right)]
    [TestCase("RPGunStockAKVssm", "vssm_a", null, HandLocation.Left)]
    [TestCase("RPGunStockAKVal", "val_a", "val-folded_a", HandLocation.Right, "RPWeaponRifleAKVSS", "vss")]
    [TestCase("RPGunStockAKVssm", "vssm_a", null, HandLocation.Left, "RPWeaponRifleAKVSS", "vss")]
    [TestCase("RPBallisticPartAKWoodStock", "wood_a", null, HandLocation.Right, "RPWeaponRifleAKVSS", "vss")]
    public async Task FittedStockShows(string stock, string open, string folded, HandLocation side, string build = "RPWeaponRifleAK", string look = "akms")
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.ResolveDependency<IEntityManager>();
        var hand = side.ToString().ToLowerInvariant();
        EntityUid user = default, gun = default, item = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = server.SpawnEntity("MobHuman", map.GridCoords);
            gun = server.SpawnEntity(build, map.GridCoords);
            item = server.SpawnEntity(stock, map.GridCoords);
            PickUp(server, user, gun, side);
        });

        await Shows(pair, user, "own stock", $"{look}-inhand-{hand}");
        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<ItemSlotsSystem>().TryInsert(gun, GunAttachmentsSystem.StockSlotId, item, null), Is.True));
        await Shows(pair, user, "one hand", $"{look}-cut-inhand-{hand}", $"stock-{open}-inhand-{hand}");

        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<WieldableSystem>().TryWield(gun, server.GetComponent<WieldableComponent>(gun), user), Is.True));
        await Shows(pair, user, "two hands", $"{look}-cut-wielded-inhand-{hand}", $"stock-{open}-wielded-inhand-{hand}");

        if (folded != null)
        {
            await Fold(pair, gun, user);
            await Shows(pair, user, "folded", $"{look}-cut-wielded-inhand-{hand}", $"stock-{folded}-wielded-inhand-{hand}");
        }

        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<InventorySystem>().TryEquip(user, gun, "back", force: true), Is.True));
        await Shows(pair, user, "on the back", $"{look}-cut-equipped-BACKPACK", $"stock-{folded ?? open}-equipped-BACKPACK");

        // Taking the stock off gives the gun its own one back.
        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<ItemSlotsSystem>().TryEject(gun, GunAttachmentsSystem.StockSlotId, null, out _), Is.True));
        await Shows(pair, user, "stock taken off", $"{look}-equipped-BACKPACK");

        await pair.Server.WaitPost(() => { server.DeleteEntity(user); server.DeleteEntity(gun); server.DeleteEntity(item); });
        await pair.CleanReturnAsync();
    }

    /// <summary>The two short builds come with a folding stock of their own.</summary>
    [TestCase("AKShortBarrel", "aksu", "wire-out_a", "m54-folding_a")]
    [TestCase("AKVityazBarrel", "vityaz", "skeleton_a", "folded_a")]
    public async Task BuiltInStockFolds(string barrel, string look, string open, string folded)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default, gun = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = server.SpawnEntity("MobHuman", map.GridCoords);
            gun = server.SpawnEntity("RPWeaponRifleAK", map.GridCoords);
            var part = pair.Server.ResolveDependency<IPrototypeManager>().Index<BallisticPartPrototype>(barrel);
            server.System<Content.Server._ReclamationProject.GunPlatforms.GunPlatformSystem>()
                .FitAt((gun, server.GetComponent<GunPlatformComponent>(gun)), part, false, FitGrade.Fitted);
            PickUp(server, user, gun, HandLocation.Right);
        });

        await Shows(pair, user, "open", $"{look}-cut-inhand-right", $"stock-{open}-inhand-right");
        await Fold(pair, gun, user);
        await Shows(pair, user, "folded", $"{look}-cut-inhand-right", $"stock-{folded}-inhand-right");
        await Fold(pair, gun, user);
        await Shows(pair, user, "open again", $"{look}-cut-inhand-right", $"stock-{open}-inhand-right");

        await pair.Server.WaitPost(() => { server.DeleteEntity(user); server.DeleteEntity(gun); });
        await pair.CleanReturnAsync();
    }

    private static void PickUp(IEntityManager server, EntityUid user, EntityUid gun, HandLocation side)
    {
        var hands = server.GetComponent<HandsComponent>(user);
        var system = server.System<SharedHandsSystem>();
        system.TrySetActiveHand(user, hands.Hands.Values.First(h => h.Location == side).Name, hands);
        Assert.That(system.TryPickup(user, gun), Is.True);
    }

    private static async Task Fold(Pair.TestPair pair, EntityUid gun, EntityUid user)
    {
        await pair.Server.WaitAssertion(() =>
        {
            var server = pair.Server.ResolveDependency<IEntityManager>();
            var before = server.GetComponent<GunAttachmentsComponent>(gun).StockFolded;
            // The way a player does it: the gun's right-click menu, and never a button on the action bar.
            var verb = server.System<SharedVerbSystem>().GetLocalVerbs(gun, user, typeof(Verb), true)
                .Single(x => x.Text == Robust.Shared.Localization.Loc.GetString(before ? "gun-attachment-stock-unfold-verb" : "gun-attachment-stock-fold-verb"));
            verb.Act!();
            Assert.That(server.System<SharedActionsSystem>().GetActions(user)
                .Select(x => server.GetComponent<MetaDataComponent>(x.Id).EntityName), Has.None.Contains("stock"), "the old button is back");
            Assert.That(server.GetComponent<GunAttachmentsComponent>(gun).StockFolded, Is.Not.EqualTo(before), "the hinge did not move");
        });
    }

    /// <summary>Exactly these pictures of the gun are on the person, and nothing draws the stock a second time.</summary>
    private static async Task Shows(Pair.TestPair pair, EntityUid user, string when, params string[] expected)
    {
        await pair.RunTicksSync(20);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.ResolveDependency<IEntityManager>();
            var server = pair.Server.ResolveDependency<IEntityManager>();
            client.System<GunAttachmentVisualSystem>().FrameUpdate(.2f);
            var shown = new List<string>();
            foreach (var layer in client.GetComponent<SpriteComponent>(client.GetEntity(server.GetNetEntity(user))).AllLayers.OfType<SpriteComponent.Layer>())
            {
                var path = layer.ActualRsi?.Path.ToString() ?? "";
                if (layer.Visible && (path.Contains("/Platforms/") || path.Contains("/GunAttachments/")))
                    shown.Add(layer.State.ToString());
            }

            Assert.That(shown, Is.EqualTo(expected), when);
        });
    }
}
