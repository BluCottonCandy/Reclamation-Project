using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - parts must sit on the gun, not float next to it. This goes through the real drawing code and
/// compares pixels, for the gun as an item and in somebody's hands, facing every way.
/// </summary>
[TestFixture]
public sealed class GunAttachmentsTouchTest
{
    private static readonly (string Part, string Slot)[] Parts =
    {
        ("ReclamationGunSuppressor", GunAttachmentsSystem.MuzzleSlotId),
        ("ReclamationGunSealedSuppressor", GunAttachmentsSystem.MuzzleSlotId),
        ("ReclamationGunMuzzleBrake", GunAttachmentsSystem.MuzzleSlotId),
        ("ReclamationGunBayonet", GunAttachmentsSystem.MuzzleSlotId),
        ("N14CombatKnife", GunAttachmentsSystem.MuzzleSlotId),
        ("ReclamationGunGrip", GunAttachmentsSystem.GripSlotId),
        ("ReclamationGunBipod", GunAttachmentsSystem.GripSlotId),
        ("ReclamationGunLight", GunAttachmentsSystem.LightSlotId),
        ("ReclamationGunLaserSight", GunAttachmentsSystem.LaserSlotId),
        ("ReclamationGunHoloSight", GunAttachmentsSystem.HoloSlotId),
        ("ReclamationGunRedDot", GunAttachmentsSystem.HoloSlotId),
        ("ReclamationGunSniperScope", GunAttachmentsSystem.HoloSlotId),
        ("ReclamationGunUnderLauncher", GunAttachmentsSystem.UnderSlotId),
        ("ReclamationGunMasterkey", GunAttachmentsSystem.UnderSlotId),
    };

    [TestCase("RPWeaponRifleAK", null)]
    [TestCase("RPWeaponRifleAK", "AKHeavyBarrel")]
    [TestCase("RPWeaponRifleAK", "AKLongBarrel")]
    [TestCase("RPWeaponRifleAK", "AKShortBarrel")]
    [TestCase("RPWeaponRifleAK", "AKVityazBarrel")]
    [TestCase("RPWeaponRifleAK", "AKSaigaBarrel")]
    [TestCase("RPWeaponRifleAK", "AKMarksmanBarrel")]
    [TestCase("RPWeaponRifleAK", "AKFiftyBarrel")]
    [TestCase("RPWeaponRifleSVD", null)]
    public async Task PartsTouchTheGun(string prototype, string barrel)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.ResolveDependency<IEntityManager>();
        var client = pair.Client.ResolveDependency<IEntityManager>();
        var slots = server.System<ItemSlotsSystem>();
        EntityUid user = default, gun = default, part = default;
        NetEntity netUser = default, netGun = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = server.SpawnEntity("MobHuman", map.GridCoords);
            gun = server.SpawnEntity(prototype, map.GridCoords);
            if (barrel != null)
            {
                server.System<Content.Server._ReclamationProject.GunPlatforms.GunPlatformSystem>()
                    .FitAt((gun, server.GetComponent<GunPlatformComponent>(gun)),
                        pair.Server.ResolveDependency<IPrototypeManager>().Index<BallisticPartPrototype>(barrel), false, FitGrade.Fitted);
            }

            var hands = server.GetComponent<HandsComponent>(user);
            var system = server.System<SharedHandsSystem>();
            system.TrySetActiveHand(user, hands.Hands.Values.First(h => h.Location == HandLocation.Right).Name, hands);
            Assert.That(system.TryPickup(user, gun), Is.True);
            netUser = server.GetNetEntity(user);
            netGun = server.GetNetEntity(gun);
        });

        var floating = new List<string>();
        var seen = 0;
        var fits = false;
        var fitted = new HashSet<string>();
        foreach (var wield in new[] { false, true })
        {
            if (wield)
            {
                await pair.Server.WaitAssertion(() =>
                    Assert.That(server.System<WieldableSystem>().TryWield(gun, server.GetComponent<WieldableComponent>(gun), user), Is.True));
            }

            foreach (var (id, slot) in Parts)
            {
                await pair.Server.WaitAssertion(() =>
                {
                    part = server.SpawnEntity(id, map.GridCoords);
                    // Some parts are only made for some guns.
                    fits = slots.TryInsert(gun, slot, part, null);
                    if (!fits)
                        server.DeleteEntity(part);
                });
                if (!fits)
                    continue;
                fitted.Add(id);
                await pair.RunTicksSync(8);
                await pair.Client.WaitAssertion(() =>
                {
                    var resources = pair.Client.ResolveDependency<IResourceManager>();
                    var system = client.System<GunAttachmentVisualSystem>();
                    var actor = client.GetEntity(netUser);
                    var held = client.GetComponent<SpriteComponent>(actor);
                    system.FrameUpdate(.2f);
                    if (!wield)
                        Check(client.GetComponent<SpriteComponent>(client.GetEntity(netGun)), Angle.Zero, "item");

                    foreach (var degrees in new[] { 0, 90, 180, 270 })
                    {
                        var angle = Angle.FromDegrees(degrees);
                        client.System<SharedTransformSystem>().SetLocalRotation(actor, angle);
                        system.FrameUpdate(.016f);
                        Check(held, angle, $"{(wield ? "two hands" : "one hand")} {degrees}");
                    }

                    void Check(SpriteComponent sprite, Angle angle, string pose)
                    {
                        var layers = sprite.AllLayers.OfType<SpriteComponent.Layer>().Where(l => l.Visible && l.ActualRsi != null).ToList();
                        var body = layers.FirstOrDefault(l => l.ActualRsi!.Path.ToString().Contains("/Platforms/") && system.TryGetMount(l, angle, out _));
                        if (body == null)
                            return; // Behind the person, where no parts are drawn either.

                        var direction = SpriteComponent.Layer.GetDirection(body.ActualState!.RsiDirections, angle.Reduced().FlipPositive());
                        body.GetLayerDrawMatrix(direction, out var matrix);
                        var metal = Pixels(resources, body, (int) direction)
                            .Select(p => Vector2.Transform(p, matrix) * 32f).ToList();
                        foreach (var layer in layers.Where(l => l.ActualRsi!.Path.ToString() is var path &&
                                     (path.Contains("/GunAttachments/") && !path.Contains("folding.rsi") && !path.Contains("stocks.rsi") || path.Contains("combat_knife"))))
                        {
                            seen++;
                            var half = MathF.Abs(layer.Scale.X) / 2f;
                            var gap = Pixels(resources, layer, 0)
                                .Select(p => (layer.Offset + layer.Rotation.RotateVec(p * layer.Scale)) * 32f)
                                .Min(p => metal.Min(m => MathF.Max(MathF.Abs(p.X - m.X), MathF.Abs(p.Y - m.Y)))) - .5f - half;
                            // The hand can be drawn over the exact spot, so in the hands a part may only be as far off as a finger is wide.
                            if (gap > (pose == "item" ? 0f : HiddenByHand(id) ? 2f : 0f))
                                floating.Add($"{id}, {pose}: {gap:0.00} pixels off");
                        }
                    }
                });
                await pair.Server.WaitAssertion(() =>
                {
                    Assert.That(slots.TryEject(gun, slot, null, out _), Is.True);
                    server.DeleteEntity(part);
                });
            }
        }

        TestContext.Out.WriteLine($"{prototype} {barrel}: {fitted.Count} parts, {seen} pictures, not fitting: {string.Join(", ", Parts.Select(p => p.Part).Except(fitted))}");
        Assert.That(fitted, Has.Count.GreaterThanOrEqualTo(8), "hardly any parts go on this gun");
        Assert.That(seen, Is.GreaterThan(fitted.Count * 4), "hardly any parts were drawn, so this checked nothing");
        Assert.That(floating, Is.Empty);
        await pair.Server.WaitPost(() => { server.DeleteEntity(user); server.DeleteEntity(gun); });
        await pair.CleanReturnAsync();
    }

    /// <summary>These sit under the barrel, right where the front hand is.</summary>
    private static bool HiddenByHand(string part)
        => part is "ReclamationGunGrip" or "ReclamationGunUnderLauncher" or "ReclamationGunMasterkey";

    /// <summary>The middle of every solid pixel in the layer's picture, in tiles from the picture's middle.</summary>
    private static List<Vector2> Pixels(IResourceManager resources, SpriteComponent.Layer layer, int direction)
    {
        var rsi = layer.ActualRsi!;
        using var stream = resources.ContentFileRead(new ResPath("/" + rsi.Path.ToString().TrimStart('/')) / $"{layer.State}.png");
        using var image = Image.Load<Rgba32>(stream);
        var size = rsi.Size;
        var columns = image.Width / size.X;
        var left = direction % columns * size.X;
        var top = direction / columns * size.Y;
        var found = new List<Vector2>();
        for (var y = 0; y < size.Y; y++)
        for (var x = 0; x < size.X; x++)
        {
            if (image[left + x, top + y].A > 60)
                found.Add(new Vector2(x + .5f - size.X / 2f, size.Y / 2f - y - .5f) / 32f);
        }

        return found;
    }
}
