#nullable enable

using System.Collections.Generic;
using System.Linq;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.PDA;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using static Content.Shared.Access.Components.IdCardConsoleComponent;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BrotherhoodBrigAccessTest
{
    [Test]
    public async Task IssuedHolotagsOpenBrigDoors()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var access = em.System<AccessReaderSystem>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var doors = new[] { Spawn("ReclamationDoorBunkerBrotherhoodBrig"), Spawn("MisfitsDoorCellBoSMidwestKnight"),
                Spawn("MisfitsDoorCellRustBoSMidwestKnight") };
            var armory = Spawn("N14DoorBunkerLockedBoSMidwestKnight");
            foreach (var rank in new[] { "Knight", "SeniorKnight", "HeadKnight", "Paladin", "SeniorPaladin", "HeadPaladin",
                         "HonorGuard", "Elder", "Initiate", "Scribe" })
            {
                var tag = Spawn("N14IDBrotherhoodOfSteelHolotag" + rank);
                foreach (var door in doors)
                    Assert.That(access.IsAllowed(tag, door), Is.EqualTo(rank is not ("Initiate" or "Scribe")), rank);
                if (rank == "Paladin")
                    Assert.That(access.IsAllowed(tag, armory), Is.False);
            }
            foreach (var id in new[] { "N14HeadKnight_PipBoy", "N14LancerKnight_PipBoy" })
            {
                var pipBoy = Spawn(id);
                foreach (var door in doors)
                    Assert.That(access.IsAllowed(pipBoy, door), Is.True, id);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EditingHolotagChangesOnlyRequestedAccess()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var slots = em.System<ItemSlotsSystem>();
            var reader = em.System<AccessReaderSystem>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var user = Spawn("MobHuman");
            var console = Spawn("N14ComputerIDAccess");
            var authority = Spawn("N14IDBrotherhoodOfSteelHolotagHeadKnight");
            var pipBoy = Spawn("N14LancerKnight_PipBoy");
            Assert.That(slots.TryEject(pipBoy, PdaComponent.PdaIdSlotId, null, out var card), Is.True);
            var tag = card!.Value;
            var original = reader.FindAccessTags(tag).ToHashSet();
            Assert.That(original.Select(id => id.Id), Does.Contain("BOSKnight"));
            Assert.That(slots.TryInsert(console, PrivilegedIdCardSlotId, authority, null), Is.True);
            Assert.That(slots.TryInsert(console, TargetIdCardSlotId, tag, null), Is.True);

            void Edit(EntityUid target, List<ProtoId<AccessLevelPrototype>> grant, List<ProtoId<AccessLevelPrototype>> revoke,
                string? name = null)
            {
                var msg = new WriteToTargetIdMessage(em.GetNetEntity(target), grant, revoke, fullName: name) { Actor = user };
                em.EventBus.RaiseLocalEvent(console, msg);
            }

            Edit(tag, ["BOSPaladin"], []);
            Edit(tag, ["BOSScribe"], []);
            Edit(tag, [], ["BOSScribe"]);
            Edit(tag, [], [], name: "Knight Tester");
            Assert.That(em.GetComponent<IdCardComponent>(tag).FullName, Is.EqualTo("Knight Tester"));
            Edit(tag, ["VaultOverseer"], ["BOSKnight"]);
            Assert.That(reader.FindAccessTags(tag), Is.EquivalentTo(original.Append(new ProtoId<AccessLevelPrototype>("BOSPaladin"))));

            Assert.That(slots.TryEject(console, TargetIdCardSlotId, null, out _), Is.True);
            var replacement = Spawn("N14IDBrotherhoodOfSteelHolotagSquire");
            Assert.That(slots.TryInsert(console, TargetIdCardSlotId, replacement, null), Is.True);
            var previous = reader.FindAccessTags(replacement).ToArray();
            Edit(tag, ["BOSPaladin"], []);
            Assert.That(reader.FindAccessTags(replacement), Is.EquivalentTo(previous));
            Assert.That(slots.TryInsert(pipBoy, PdaComponent.PdaIdSlotId, tag, null), Is.True);
            foreach (var door in new[] { "N14DoorBunkerLockedBoSMidwest", "ReclamationDoorBunkerBrotherhoodBrig",
                         "MisfitsDoorCellBoSMidwestKnight", "N14DoorBunkerLockedBoSMidwestKnight" })
                Assert.That(reader.IsAllowed(pipBoy, Spawn(door)), Is.True, door);
        });
        await pair.CleanReturnAsync();
    }
}
