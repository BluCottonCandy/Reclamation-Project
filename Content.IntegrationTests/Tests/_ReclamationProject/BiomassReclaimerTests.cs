using Content.Server.Medical.BiomassReclaimer;
using Content.Server.Power.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - the biomass reclaimer eats any item and any NPC, and player bodies only
/// when their examine text is purple (no player attached). Living, SSD (yellow) and red bodies are refused.</summary>
[TestFixture]
public sealed class BiomassReclaimerTests
{
    [Test]
    public async Task EatsAnythingButPlayers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();
        var sys = em.System<BiomassReclaimerSystem>();
        var minds = em.System<SharedMindSystem>();
        var xforms = em.System<SharedTransformSystem>();
        var mobState = em.System<MobStateSystem>();
        var damage = em.System<DamageableSystem>();
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var r = em.SpawnEntity("BiomassReclaimer", map.GridCoords);
            xforms.AnchorEntity(r);
            em.RemoveComponent<ApcPowerReceiverComponent>(r);
            var reclaimer = new Entity<BiomassReclaimerComponent>(r, em.GetComponent<BiomassReclaimerComponent>(r));
            Assert.That(em.GetComponent<TransformComponent>(r).Anchored, "reclaimer anchored");

            // any item
            Assert.That(sys.CanReclaim(reclaimer, em.SpawnEntity("Crowbar", map.GridCoords)), "item");
            // NPCs, alive: cow, radroach
            Assert.That(sys.CanReclaim(reclaimer, em.SpawnEntity("MobCow", map.GridCoords)), "living cow");
            Assert.That(sys.CanReclaim(reclaimer, em.SpawnEntity("N14MobRadroach", map.GridCoords)), "living radroach");
            // NPC humanoid with no player (raider-like)
            var npc = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(sys.CanReclaim(reclaimer, npc), "humanoid NPC with no player");

            // living player -> refused
            var ssd = em.SpawnEntity("MobHuman", map.GridCoords);
            var ssdMind = minds.CreateMind(pair.Player!.UserId);
            minds.TransferTo(ssdMind.Owner, ssd);
            Assert.That(sys.CanReclaim(reclaimer, ssd), Is.False, "living player");

            // dead player whose player can still come back (red/yellow) -> refused
            damage.TryChangeDamage(ssd, new DamageSpecifier(protos.Index<DamageTypePrototype>("Blunt"), 1000), true);
            Assert.That(mobState.IsDead(ssd), "dead");
            Assert.That(sys.CanReclaim(reclaimer, ssd), Is.False, "dead player body that can come back");

            // body whose player is gone (purple: no user id) -> allowed
            var gone = em.SpawnEntity("MobHuman", map.GridCoords);
            var goneMind = minds.CreateMind(null);
            minds.TransferTo(goneMind.Owner, gone);
            Assert.That(sys.CanReclaim(reclaimer, gone), "purple body");

            // an item with a player hidden inside -> refused
            var bag = em.SpawnEntity("ClothingBackpack", map.GridCoords);
            var mouse = em.SpawnEntity("MobMouse", map.GridCoords);
            minds.TransferTo(ssdMind.Owner, mouse);
            var containers = em.System<Robust.Shared.Containers.SharedContainerSystem>();
            var box = containers.EnsureContainer<Robust.Shared.Containers.Container>(bag, "storagebase");
            Assert.That(containers.Insert(mouse, box, force: true), "mouse in bag");
            Assert.That(sys.CanReclaim(reclaimer, bag), Is.False, "bag with a player inside");
        });

        await pair.CleanReturnAsync();
    }
}
