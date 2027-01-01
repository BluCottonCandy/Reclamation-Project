using System.Linq;
using System.Numerics;
using Content.Server._Misfits.Overwatch;
using Content.Server._Misfits.WastelandMap;
using Content.Server._ReclamationProject.Institute.Jammer;
using Content.Server.Emp;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.PowerCell;
using Content.Server.Radio;
using Content.Shared._Misfits.WastelandMap;
using Content.Shared._ReclamationProject.Institute.Jammer;
using Content.Shared.Access.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeltaV.NanoChat;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.NPC.Systems;
using Content.Shared.Radio;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project (user, 2026-12-25): the signal jammer in Institute tablets.</summary>
[TestFixture]
public sealed class InstituteJammerTest
{
    private const string Console = "MisfitsNCRTacticalMap";
    private const string Card = "N14IDNCRDogtag";

    [Test]
    public async Task EveryTabletHasOneThatRunsOnACell()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var jammers = em.System<InstituteJammerSystem>();
        var cells = em.System<PowerCellSystem>();
        var slots = em.System<ItemSlotsSystem>();
        EntityUid tablet = default;
        InstituteJammerComponent comp = null;

        await pair.Server.WaitAssertion(() =>
        {
            var tablets = pair.Server.ProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.ID.StartsWith("Institute") && p.ID.EndsWith("Tablet")).ToList();
            Assert.That(tablets, Has.Count.GreaterThan(4));
            foreach (var proto in tablets)
            {
                var uid = em.SpawnEntity(proto.ID, map.GridCoords);
                Assert.That(em.HasComponent<InstituteJammerComponent>(uid), proto.ID);
                Assert.That(cells.TryGetBatteryFromSlot(uid, out var battery) && battery.CurrentCharge > 0, $"{proto.ID} has no cell");
                em.DeleteEntity(uid);
            }

            tablet = em.SpawnEntity("InstituteDirectorTablet", map.GridCoords);
            comp = em.GetComponent<InstituteJammerComponent>(tablet);
            Assert.That(comp.On, Is.False, "it starts switched on");
            Assert.That(jammers.SetOn((tablet, comp), true));

            // No cell, no jamming.
            Assert.That(slots.TryGetSlot(tablet, "cell_slot", out var slot));
            Assert.That(slots.TryEject(tablet, slot, null, out var cell));
            Assert.That(comp.On, Is.False, "it runs without a cell");
            Assert.That(jammers.SetOn((tablet, comp), true), Is.False);
            Assert.That(slots.TryInsert(tablet, slot, cell!.Value, null));

            // An EMP stops it.
            Assert.That(jammers.SetOn((tablet, comp), true));
            var pulse = new EmpPulseEvent(0f, false, false, TimeSpan.FromSeconds(1));
            em.EventBus.RaiseLocalEvent(tablet, ref pulse);
            Assert.That(comp.On, Is.False, "an EMP doesn't stop it");

            // Only a few seconds of power left.
            em.System<BatterySystem>().SetCharge(cell.Value, 2.5f);
            Assert.That(jammers.SetOn((tablet, comp), true));
        });
        await pair.RunSeconds(1.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(comp.On, "ran dry too early");
            Assert.That(cells.TryGetBatteryFromSlot(tablet, out var battery) && battery.CurrentCharge < 2.4f, "it doesn't use the cell");
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() => Assert.That(comp.On, Is.False, "it runs on an empty cell"));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BlocksEveryoneButTheInstitute()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var jammers = em.System<InstituteJammerSystem>();

        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Person(float x, bool institute)
            {
                var uid = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(x, 0)));
                if (institute)
                    em.System<NpcFactionSystem>().AddFaction(uid, "Institute");
                return uid;
            }

            // A radio in somebody's hand.
            EntityUid Radio(EntityUid owner)
            {
                var radio = em.SpawnEntity("RadioHandheld", em.GetComponent<TransformComponent>(owner).Coordinates);
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(owner, radio, checkActionBlocker: false));
                return radio;
            }

            bool Sends(EntityUid radio, string channel)
            {
                var ev = new RadioSendAttemptEvent(pair.Server.ProtoMan.Index<RadioChannelPrototype>(channel), radio);
                em.EventBus.RaiseEvent(EventSource.Local, ref ev);
                return !ev.Cancelled;
            }

            bool Hears(EntityUid radio, string channel)
            {
                var ev = new RadioReceiveAttemptEvent(pair.Server.ProtoMan.Index<RadioChannelPrototype>(channel), EntityUid.Invalid, radio);
                em.EventBus.RaiseEvent(EventSource.Local, ref ev);
                return !ev.Cancelled;
            }

            var agent = Person(0, true);
            var tablet = em.SpawnEntity("InstituteDirectorTablet", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(agent, tablet, checkActionBlocker: false));
            var comp = em.GetComponent<InstituteJammerComponent>(tablet);
            var ours = Radio(agent);
            var near = Radio(Person(3, false));
            var far = Radio(Person(12, false));
            const string Public = "WastelandGlobal";

            Assert.That(Sends(near, Public) && Hears(near, Public), "blocked with the jammer off");
            Assert.That(jammers.SetOn((tablet, comp), true));

            Assert.That(Sends(near, Public), Is.False);
            Assert.That(Hears(near, Public), Is.False);
            Assert.That(Sends(far, Public) && Hears(far, Public), "reaches further than it says");
            Assert.That(Sends(ours, Public) && Hears(ours, Public), "the Institute jams itself");
            Assert.That(Sends(near, "InstituteRadio") && Hears(near, "InstituteRadio"), "the Institute's channel is jammed");

            // Ghosts hear everything.
            var ghost = em.SpawnEntity("MobObserver", map.GridCoords);
            Assert.That(Hears(ghost, Public));

            // Further, and off again.
            comp.Setting = 1;
            Assert.That(jammers.SetOn((tablet, comp), false));
            Assert.That(Sends(near, Public) && Hears(near, Public), "still jammed after switching it off");
            Assert.That(jammers.SetOn((tablet, comp), true));
            Assert.That(Sends(far, Public), Is.False, "the medium range is no bigger");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HidesPeopleFromOverwatchAndMaps()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var jammers = em.System<InstituteJammerSystem>();

        await pair.Server.WaitAssertion(() =>
        {
            var overwatch = em.System<OverwatchConsoleSystem>();
            var maps = em.System<WastelandMapSystem>();

            // A soldier with a holotag their faction's Overwatch can see.
            var soldier = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(3, 0)));
            var card = em.SpawnEntity(Card, map.GridCoords);
            em.GetComponent<IdCardComponent>(card).FullName = "Trooper Test";
            em.System<SharedNanoChatSystem>().SetNumber((card, em.EnsureComponent<NanoChatCardComponent>(card)), 4242);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(soldier, card, checkActionBlocker: false));
            Assert.That(em.System<TagSystem>().HasTag(card, "IdCardNCR"));

            // Out of the jammer's reach.
            var console = em.SpawnEntity(Console, map.GridCoords.Offset(new Vector2(30, 0)));
            var screen = em.GetComponent<OverwatchConsoleComponent>(console);

            int Seen() => overwatch.BuildUiState(console, screen)!.Personnel.Count;
            int Blips() => maps.BuildState(new WastelandMapComponent(), map.MapId, WastelandMapTacticalFeedKind.NCR)
                .TrackedBlips.Count(b => b.Label.Contains("Trooper Test"));

            Assert.That(Seen(), Is.EqualTo(1), "the test soldier isn't tracked at all");
            var blips = Blips();

            var tablet = em.SpawnEntity("InstituteDirectorTablet", map.GridCoords);
            var comp = em.GetComponent<InstituteJammerComponent>(tablet);
            Assert.That(jammers.SetOn((tablet, comp), true));
            Assert.That(Seen(), Is.Zero, "Overwatch still finds them");
            Assert.That(Blips(), Is.Zero, "the map still shows them");
            Assert.That(maps.HasOverwatchTracker(em.SpawnEntity("MobGen3Synth", map.GridCoords)), "the Institute lost its own people");

            // Jamming the console itself blinds it.
            em.System<SharedTransformSystem>().SetCoordinates(tablet, map.GridCoords.Offset(new Vector2(30, 0)));
            Assert.That(jammers.SetOn((tablet, comp), false));
            Assert.That(Seen(), Is.EqualTo(1), "they don't come back");
            Assert.That(Blips(), Is.EqualTo(blips));
            Assert.That(jammers.SetOn((tablet, comp), true));
            Assert.That(Seen(), Is.Zero, "a jammed console still works");
        });
        await pair.CleanReturnAsync();
    }
}
