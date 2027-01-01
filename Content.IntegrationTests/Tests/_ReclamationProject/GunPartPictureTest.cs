// #Reclamation Project - every part somebody can see on a rebuilt gun changes how the gun looks.
using System.Collections.Generic;
using System.Linq;
using Content.Client._ReclamationProject.GunAttachments;
using Content.Client._ReclamationProject.GunPlatforms;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Client.GameObjects;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class GunPartPictureTest
{
    /// <summary>These sit inside the gun. A chamber goes with its barrel and a feed with its magazine, and those show.</summary>
    private static readonly BallisticPartSlot[] Inside = { BallisticPartSlot.Chamber, BallisticPartSlot.Feed };

    private static readonly string[] Poses = { "-inhand-left", "-inhand-right", "-wielded-inhand-left", "-wielded-inhand-right", "-equipped-BACKPACK", "-equipped-SUITSTORAGE" };

    [TestCase("RPWeaponRifleAK", "ak")]
    [TestCase("RPWeaponRifleSVD", "svd")]
    public async Task EveryPartOnTheOutsideHasAPicture(string gun, string folder)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var protos = client.ResolveDependency<IPrototypeManager>();
            var cache = client.ResolveDependency<IResourceCache>();
            var system = client.EntMan.System<ClientGunPlatformSystem>();
            Robust.Client.Graphics.RSI Rsi(string pack, string kind) => cache.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot /
                $"_ReclamationProject/Objects/Weapons/Guns/Platforms/{pack}{kind}.rsi").RSI;
            Assert.That(protos.Index<EntityPrototype>(gun).TryGetComponent<GunPlatformComponent>(out var platform, client.EntMan.ComponentFactory), Is.True);

            Assert.Multiple(() =>
            {
                foreach (var part in protos.EnumeratePrototypes<BallisticPartPrototype>())
                {
                    if (!part.Platforms.Contains(folder) || Inside.Contains(part.Slot))
                        continue;
                    foreach (var barrel in platform!.Looks.Append(platform.Bare))
                    {
                        // This part on top of everything the look asks for.
                        var fitted = barrel.Needs.Select(need => protos.Index(need)).ToDictionary(need => need.Slot, need => new FittedBallisticPart { Part = need.ID });
                        if (fitted.ContainsKey(part.Slot))
                            continue;
                        var before = GunPlatformMath.Resolve(new GunPlatformComponent { Looks = platform.Looks, Bare = platform.Bare, Fitted = new(fitted) }).State;
                        fitted[part.Slot] = new FittedBallisticPart { Part = part.ID };
                        var after = new GunPlatformComponent { Looks = platform.Looks, Bare = platform.Bare, Fitted = fitted };
                        var look = GunPlatformMath.Resolve(after).State;
                        // A build can have a set of pictures of its own.
                        var pack = GunPlatformMath.Resolve(after).Folder ?? folder;
                        var (item, held, worn) = (Rsi(pack, ""), Rsi(pack, "_held"), Rsi(pack, "_equipped"));
                        if (look != before && part.Picture == null)
                            continue;
                        foreach (var stocked in new[] { false, true })
                        {
                            var where = $"{part.ID} on {look}";
                            if (GunPlatformMath.Resolve(after).Needs.Contains(part.ID))
                                continue;
                            Assert.That(system.Covers(after, item, stocked).Any(c => c.Slot == part.Slot), Is.True, $"{where} looks the same as without it");
                            foreach (var pose in Poses)
                                Assert.That(system.Covers(after, pose.Contains("equipped") ? worn : held, stocked, pose).Any(c => c.Slot == part.Slot), Is.True, $"{where} has no {pose} picture");
                        }
                    }
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The rail handguard shows on the gun on the floor, in one hand, in two, and on the back, and goes when it is taken off.</summary>
    [TestCase("RPWeaponRifleAK", "AKRailHandguard", "cover-rail")]
    [TestCase("RPWeaponRifleAK", "SVDScopeNight", "cover-night")]
    [TestCase("RPWeaponRifleSVD", "SVDHeavyBarrel", "cover-heavy")]
    public async Task ThePartShowsEverywhere(string proto, string partId, string picture)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        var part = pair.Server.ResolveDependency<IPrototypeManager>().Index<BallisticPartPrototype>(partId);
        EntityUid user = default, gun = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = server.SpawnEntity("MobHuman", map.GridCoords);
            gun = server.SpawnEntity(proto, map.GridCoords);
            // The VSS comes with its scope on.
            var comp = server.GetComponent<GunPlatformComponent>(gun);
            comp.Fitted.Clear();
            server.System<GunPlatformSystem>().Refresh((gun, comp));
        });
        await Shows(gun, null, "with nothing fitted");

        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<GunPlatformSystem>().FitAt((gun, server.GetComponent<GunPlatformComponent>(gun)), part, false, FitGrade.Fitted), Is.True));
        await Shows(gun, picture, "on the floor");

        await pair.Server.WaitAssertion(() => Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, gun), Is.True));
        await Shows(user, picture + "-inhand-", "in one hand");
        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<WieldableSystem>().TryWield(gun, server.GetComponent<WieldableComponent>(gun), user), Is.True));
        await Shows(user, picture + "-wielded-inhand-", "in two hands");

        // Off and on again while it is held: the look of the gun has the same name both times.
        await pair.Server.WaitPost(() => { var comp = server.GetComponent<GunPlatformComponent>(gun); comp.Fitted.Clear(); server.System<GunPlatformSystem>().Refresh((gun, comp)); });
        await Shows(user, null, "after it was taken off");
        await pair.Server.WaitAssertion(() =>
            Assert.That(server.System<GunPlatformSystem>().FitAt((gun, server.GetComponent<GunPlatformComponent>(gun)), part, false, FitGrade.Fitted), Is.True));
        await Shows(user, picture + "-wielded-inhand-", "put back on");

        await pair.Server.WaitAssertion(() => Assert.That(server.System<InventorySystem>().TryEquip(user, gun, "back", force: true), Is.True));
        await Shows(user, picture + "-equipped-", "on the back");

        await pair.Server.WaitPost(() => { server.DeleteEntity(user); server.DeleteEntity(gun); });
        await pair.CleanReturnAsync();

        async Task Shows(EntityUid who, string expected, string when)
        {
            await pair.RunTicksSync(20);
            await pair.Client.WaitAssertion(() =>
            {
                var client = pair.Client.EntMan;
                client.System<GunAttachmentVisualSystem>().FrameUpdate(.2f);
                var shown = client.GetComponent<SpriteComponent>(client.GetEntity(server.GetNetEntity(who))).AllLayers.OfType<SpriteComponent.Layer>()
                    .Where(layer => layer.Visible).Select(layer => layer.State.ToString() ?? "").Where(state => state.StartsWith("cover-")).ToList();
                Assert.That(shown, Has.Count.EqualTo(expected == null ? 0 : 1), $"{when}: {string.Join(", ", shown)}");
                if (expected != null)
                    Assert.That(shown[0], Does.StartWith(expected), when);
            });
        }
    }
}
