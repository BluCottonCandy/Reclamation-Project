#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.GunPlatforms;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - the gunsmith bench works the way the energy weapon desk does (user, 2026-12-29).</summary>
public sealed class GunsmithBenchTest
{
    private static readonly string[] Boxes = { "RPBoxGunPartsTest", "RPBoxGunMagazinesTest", "RPBoxGunAmmoTest" };

    /// <summary>Everything the boxes list has to be in them, not spilled on the floor or missing.</summary>
    [Test]
    public async Task TheTestBoxesHoldEverything()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            foreach (var id in Boxes)
            {
                var box = server.EntMan.SpawnEntity(id, map.GridCoords);
                var wanted = server.EntMan.GetComponent<Content.Shared.Storage.Components.StorageFillComponent>(box).Contents.Sum(c => c.Amount);
                Assert.That(server.EntMan.GetComponent<StorageComponent>(box).Container.Count, Is.EqualTo(wanted), $"{id} does not hold all of its things");
                server.EntMan.DeleteEntity(box);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Tips the boxes in, then fits and swaps everything there is, and nothing may go missing.</summary>
    [Test]
    public async Task PartsGoInComeOffAndSwap()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var system = em.System<GunsmithBenchSystem>();
        var (bench, gun, user) = (EntityUid.Invalid, EntityUid.Invalid, EntityUid.Invalid);
        GunsmithBenchComponent comp = default!;

        await server.WaitPost(() =>
        {
            bench = em.SpawnEntity("RPGunsmithBench", map.GridCoords);
            comp = em.GetComponent<GunsmithBenchComponent>(bench);
            comp.SmartEnough = 0;
            user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0, -1)));
            gun = em.SpawnEntity("RPWeaponRifleAK", map.GridCoords);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(bench, comp.GunSlotId, gun, null), Is.True, "the rifle does not go in the vice");
        });
        await server.WaitRunTicks(5);

        GunsmithBenchState State() => system.BuildState((bench, comp));
        void Send(BoundUserInterfaceMessage message)
        {
            message.Actor = user;
            message.UiKey = GunsmithBenchUiKey.Key;
            em.EventBus.RaiseLocalEvent(bench, (object) message);
        }

        var inBox = 0;
        await server.WaitAssertion(() =>
        {
            var box = em.SpawnEntity("RPBoxGunPartsTest", map.GridCoords);
            inBox = em.GetComponent<StorageComponent>(box).Container.Count;
            em.EventBus.RaiseLocalEvent(bench, new InteractUsingEvent(user, box, bench, map.GridCoords));
            Assert.Multiple(() =>
            {
                Assert.That(em.GetComponent<StorageComponent>(box).Container.Count, Is.Zero, "the bench left parts in the box");
                Assert.That(State().Loose.Sum(l => l.Count), Is.EqualTo(inBox), "the drawer does not hold the whole box");
                // Everything but the Dragunov's own parts goes on the AK.
                foreach (var loose in State().Loose.Where(l => l.Place == null))
                    Assert.That(loose.Item.Id, Does.StartWith("RPBallisticPartSVD"), "the bench does not know where this goes");
            });
        });

        // Every place on the gun, every loose thing that goes there, one over the other.
        List<string> places = new();
        await server.WaitPost(() => places = State().Places.Select(p => p.Id).ToList());
        Assert.That(places, Is.SupersetOf(new[] { "Barrel", "Chamber", "gun_magazine", "gun_bolt", "gun_muzzle" }));
        foreach (var id in places)
        {
            List<GunsmithLoose> loose = new();
            await server.WaitPost(() => loose = State().Loose.Where(l => l.Place == id).ToList());
            foreach (var kind in loose)
            {
                FitBoard? job = null;
                await server.WaitPost(() =>
                {
                    Send(new GunsmithFitMessage(kind.Item, kind.Match));
                    job = system.JobBoard(bench);
                });
                if (job is { } board)
                {
                    await server.WaitRunTicks(pair.SecondsToTicks(4));
                    await server.WaitPost(() => Send(new GunsmithFitFinishMessage(Enumerable.Repeat(1f, board.Bolts).ToList(), board.Headspace)));
                }

                await server.WaitRunTicks(3);
                await server.WaitAssertion(() =>
                {
                    var place = State().Places.Single(p => p.Id == id);
                    Assert.That(place.Fitted?.Id, Is.EqualTo(kind.Item.Id), $"{kind.Item} did not go in {id}");
                    Assert.That(State().Now.FireRate, Is.GreaterThan(0f));
                });
            }

            await server.WaitPost(() => Send(new GunsmithRemoveMessage(id)));
            await server.WaitRunTicks(3);
        }

        await server.WaitAssertion(() =>
        {
            // The box, and the magazine that was in the rifle.
            Assert.That(State().Loose.Sum(l => l.Count), Is.EqualTo(inBox + 1), "a part went missing or was made from nothing");
            Send(new GunsmithTakeAllMessage());
            Assert.That(State().Loose, Is.Empty);
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Three slips ruin the part and leave the gun alone, and a result sent too soon is not believed.</summary>
    [Test]
    public async Task ThreeSlipsRuinThePartAndCheatsGetNothing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var system = em.System<GunsmithBenchSystem>();

        await server.WaitAssertion(() =>
        {
            var bench = em.SpawnEntity("RPGunsmithBench", map.GridCoords);
            var comp = em.GetComponent<GunsmithBenchComponent>(bench);
            comp.SmartEnough = 0;
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<ItemSlotsSystem>().TryInsert(bench, comp.GunSlotId, em.SpawnEntity("RPWeaponRifleSVD", map.GridCoords), null);
            var drawer = em.System<SharedContainerSystem>().GetContainer(bench, comp.PartsContainerId);
            em.System<SharedContainerSystem>().Insert(em.SpawnEntity("RPBallisticPartSVDHeavyBarrel", map.GridCoords), drawer);

            void Send(BoundUserInterfaceMessage message)
            {
                message.Actor = user;
                message.UiKey = GunsmithBenchUiKey.Key;
                em.EventBus.RaiseLocalEvent(bench, (object) message);
            }

            Send(new GunsmithFitMessage("RPBallisticPartSVDHeavyBarrel", false));
            var board = system.JobBoard(bench)!;
            Send(new GunsmithFitFinishMessage(Enumerable.Repeat(1f, board.Bolts).ToList(), board.Headspace));
            Assert.That(drawer.Count, Is.EqualTo(1), "a job done in no time at all was believed");

            for (var i = 0; i < FitBoard.MaxSlips; i++)
                Send(new GunsmithFitSlipMessage());
            Assert.Multiple(() =>
            {
                Assert.That(drawer.Count, Is.Zero, "three slips and the part is still good");
                Assert.That(system.JobBoard(bench), Is.Null);
                Assert.That(system.BuildState((bench, comp)).Places.Single(p => p.Id == "Barrel").Fitted, Is.Null);
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A tighter barrel shoots tighter in two hands, never wider, and the bench shows the number the gun really has.
    /// </summary>
    [TestCase("RPWeaponRifleAK", "AKLongBarrel", "AKShortBarrel")]
    [TestCase("RPWeaponRifleSVD", "SVDHeavyBarrel", "SVDShortBarrel")]
    public async Task SpreadInTwoHandsFollowsTheParts(string rifle, string tight, string loose)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var (stock, best, worst) = (Aimed(null), Aimed(tight), Aimed(loose));
            Assert.Multiple(() =>
            {
                Assert.That(stock, Is.GreaterThan(0), "no part could make this any better");
                Assert.That(best, Is.LessThan(stock).And.GreaterThanOrEqualTo(0), "a tight barrel shoots wider");
                Assert.That(worst, Is.GreaterThan(stock), "a loose barrel shoots tighter");
            });
        });
        await pair.CleanReturnAsync();

        double Aimed(string? part)
        {
            var protos = server.ResolveDependency<IPrototypeManager>();
            var bench = em.SpawnEntity("RPGunsmithBench", map.GridCoords);
            var comp = em.GetComponent<GunsmithBenchComponent>(bench);
            var gun = em.SpawnEntity(rifle, map.GridCoords);
            if (part != null)
                em.System<GunPlatformSystem>().FitAt((gun, em.GetComponent<GunPlatformComponent>(gun)), protos.Index<BallisticPartPrototype>(part), false, FitGrade.Fitted);
            em.System<ItemSlotsSystem>().TryInsert(bench, comp.GunSlotId, gun, null);
            var shown = em.System<GunsmithBenchSystem>().BuildState((bench, comp)).Now.Aimed;
            em.System<ItemSlotsSystem>().TryEject(bench, comp.GunSlotId, null, out _);

            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().TryPickupAnyHand(user, gun), Is.True);
            Assert.That(em.System<Content.Shared.Wieldable.WieldableSystem>().TryWield(gun, em.GetComponent<Content.Shared.Wieldable.Components.WieldableComponent>(gun), user), Is.True);
            var fired = em.GetComponent<GunComponent>(gun);
            Assert.That(fired.MinAngleModified.Theta, Is.LessThanOrEqualTo(fired.MaxAngleModified.Theta + 0.0001));
            Assert.That(shown, Is.EqualTo(fired.MaxAngleModified.Degrees).Within(0.05), "the bench shows a number the gun does not have");
            return fired.MaxAngleModified.Degrees;
        }
    }

    /// <summary>The window has wording for everything it can show: no missing names, no part without a word about what it does.</summary>
    [Test]
    public async Task TheWindowHasWordsForEverything()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var (server, client) = (pair.Server, pair.Client);
        var map = await pair.CreateTestMap();
        GunsmithBenchState state = default!;

        foreach (var rifle in new[] { "RPWeaponRifleAK", "RPWeaponRifleSVD", "RPWeaponRifleAKVSS" })
        {
            await server.WaitPost(() =>
            {
                var em = server.EntMan;
                var bench = em.SpawnEntity("RPGunsmithBench", map.GridCoords);
                var comp = em.GetComponent<GunsmithBenchComponent>(bench);
                em.System<ItemSlotsSystem>().TryInsert(bench, comp.GunSlotId, em.SpawnEntity(rifle, map.GridCoords), null);
                state = em.System<GunsmithBenchSystem>().BuildState((bench, comp));
            });
            await client.WaitAssertion(() =>
            {
                var window = new GunsmithBenchWindow();
                var protos = client.ResolveDependency<IPrototypeManager>();
                var factory = client.ResolveDependency<IComponentFactory>();
                Assert.Multiple(() =>
                {
                    foreach (var place in state.Places)
                    {
                        Assert.That(place.Options, Is.Not.Empty, $"nothing goes in {place.Id} on {rifle}");
                        foreach (var item in place.Options)
                        {
                            var (good, bad) = GunPartText.Describe(protos.Index(item), factory, protos, false, FitGrade.Fitted);
                            Assert.That(good.Count + bad.Count, Is.GreaterThan(0), $"no word on what {item} does");
                            foreach (var line in good.Concat(bad))
                                Assert.That(line, Does.Not.StartWith("gun-part-").And.Not.Contain("ballistic-part-"), $"{item} has missing wording");
                        }
                    }

                    window.UpdateState(state);
                    foreach (var label in Labels(window))
                        Assert.That(label, Does.Not.StartWith("gunsmith-"), "missing wording in the window");
                });
                window.Dispose();
            });
        }

        await pair.CleanReturnAsync();
    }

    private static IEnumerable<string> Labels(Control control) =>
        (control is Label { Text: { } text } ? new[] { text } : Array.Empty<string>()).Concat(control.Children.SelectMany(Labels));
}
