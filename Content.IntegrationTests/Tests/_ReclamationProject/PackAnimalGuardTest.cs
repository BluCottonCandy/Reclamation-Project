#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client.Chat.UI;
using Content.IntegrationTests.Pair;
using Content.Server.Gravity;
using Content.Shared.Damage;
using Content.Client.UserInterface.Controls;

using Robust.Shared.Map;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._Misfits.NPC.Components;
using Content.Shared._ReclamationProject.Pack;
using Content.Shared.Mind;
using Content.Shared._Misfits.NPC;
using Content.Shared.Pointing;
using Content.Shared.NPC.Systems;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class PackAnimalGuardTest
{
    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: PackGuardTestRetaliatingHound
          parent: PackHound
          components:
          - type: NPCRetaliation
            retaliateFriendlies: true
        """;

    [TestCase("PackHound")]
    [TestCase("PackGuardTestRetaliatingHound")]
    [TestCase("PackBrahdo")]
    [TestCase("PackYaoGuai")]
    [TestCase("PackGhoulrilla")]
    [TestCase("PackGhoulrillaKing")]
    [TestCase("PackTamedDeathclaw")]
    [TestCase("PackTamedMolerat")]
    [TestCase("PackTamedMirelurk")]
    [TestCase("PackTamedRadMirelurk")]
    [TestCase("PackTamedNightstalker")]
    [TestCase("PackTamedNightstalkerCub")]
    [TestCase("PackMenagerieDeathclaw")]
    [TestCase("PackMenagerieMolerat")]
    [TestCase("PackMenagerieNightstalker")]
    public async Task HandlerCanSwitchStance(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var handler = Spawn("MobHuman");
            var member = em.EnsureComponent<PackMemberComponent>(handler);
            member.CanCommandKing = member.CanCommandDeathclaw = true;
            em.EnsureComponent<FollowerCommanderComponent>(handler).InnateFollowerCapacity = 1;
            var factions = em.System<NpcFactionSystem>();
            factions.AddFaction(handler, "Pack");
            var animal = Spawn(prototype);
            var bystander = Spawn("MobHuman");
            var feral = Spawn("MobHuman");
            factions.ClearFactions(feral);
            factions.AddFaction(feral, "Feral");
            var controlledFeral = Spawn("MobHuman");
            factions.ClearFactions(controlledFeral);
            factions.AddFaction(controlledFeral, "Feral");
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind, controlledFeral, mind: mind.Comp);
            var pet = Spawn("PackBrahdo");
            var verbs = em.System<SharedVerbSystem>();
            Verb? Order(EntityUid who, string key) => verbs.GetLocalVerbs(animal, who, typeof(Verb))
                .SingleOrDefault(v => v.Text == Loc.GetString(key));

            Assert.That(Order(handler, "pack-animal-order-guard"), Is.Null);
            em.AddComponent(animal, new FollowerAutoRecruitComponent { Commander = handler });
            var follower = em.GetComponent<RecruitedFollowerComponent>(animal);
            var npc = em.System<NPCSystem>();
            Assert.That(Order(bystander, "pack-animal-order-guard"), Is.Null);
            Assert.That(factions.IsEntityHostile(animal, bystander), Is.True);
            var htn = em.GetComponent<HTNComponent>(animal);
            htn.Blackboard.SetValue(NPCBlackboard.CurrentOrderedTarget, bystander);
            factions.AggroEntity(animal, bystander);
            npc.IssueFollowerOrder(bystander, FollowerOrderType.PackGuard);
            Assert.That(factions.IsPackGuard(animal), Is.False);
            npc.IssueFollowerOrder(handler, FollowerOrderType.PackGuard);

            Assert.That(follower.Commander, Is.EqualTo(handler));
            Assert.That(follower.Order, Is.EqualTo(FollowerOrderType.Follow));
            Assert.That(htn.Blackboard.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out _, em), Is.False);
            Assert.That(factions.IsAggroed(animal, bystander), Is.False);
            // Previously recorded or explicitly ordered aggression cannot override Guard.
            factions.AggroEntity(animal, bystander);
            Assert.That(factions.IsEntityHostile(animal, bystander), Is.False);
            Assert.That(factions.IsEntityFriendly(animal, controlledFeral), Is.True);
            Assert.That(factions.IsEntityHostile(animal, pet), Is.False);
            Assert.That(factions.IsEntityHostile(animal, Spawn("PackMenagerieMolerat")), Is.False);
            Assert.That(factions.IsEntityHostile(animal, feral), Is.True);
            var nearby = factions.GetNearbyHostiles(animal, 6f).ToHashSet();
            Assert.That(nearby, Does.Contain(feral));
            Assert.That(nearby, Does.Not.Contain(controlledFeral));
            Assert.That(nearby, Does.Not.Contain(bystander));
            factions.IgnoreEntity(animal, feral);
            Assert.That(factions.IsEntityFriendly(animal, feral), Is.True);
            factions.UnignoreEntity(animal, feral);
            follower.Order = FollowerOrderType.Neutral;
            var point = new AfterPointedAtEvent(controlledFeral);
            em.EventBus.RaiseLocalEvent(handler, ref point);
            Assert.That(htn.Blackboard.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out _, em), Is.False);
            point = new AfterPointedAtEvent(feral);
            em.EventBus.RaiseLocalEvent(handler, ref point);
            Assert.That(htn.Blackboard.GetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget), Is.EqualTo(feral));
            if (prototype == "PackGuardTestRetaliatingHound")
                Assert.That(em.GetComponent<NPCRetaliationComponent>(animal).RetaliateFriendlies, Is.True);
            if (em.TryGetComponent<NPCRetaliationComponent>(animal, out var retaliation))
            {
                Assert.That(em.System<NPCRetaliationSystem>().TryRetaliate((animal, retaliation), controlledFeral), Is.False);
            }

            npc.IssueFollowerOrder(handler, FollowerOrderType.Passive);
            npc.IssueFollowerOrder(handler, FollowerOrderType.PackHunt);
            Assert.That(follower.Order, Is.EqualTo(FollowerOrderType.Follow));
            Assert.That(factions.IsEntityHostile(animal, bystander), Is.True);
            Assert.That(factions.IsEntityHostile(animal, controlledFeral), Is.True);
            Assert.That(factions.IsEntityFriendly(animal, pet), Is.True);
            Order(handler, "npc-order-stop-following-neutral")!.Act!();
            npc.IssueFollowerOrder(handler, FollowerOrderType.PackGuard);
            Assert.That(factions.IsPackGuard(animal), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WheelOrderSwitchesHoundsFromGuardToHuntingAnOrdinaryUrist()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var client = pair.Client.ResolveDependency<IEntityManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid handler = default, hound = default, urist = default;
        var hounds = new EntityUid[2];

        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = -3; x <= 8; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            em.System<GravitySystem>().EnableGravity(map.Grid.Owner);
            handler = em.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(session, handler);
            em.System<NpcFactionSystem>().AddFaction(handler, "Pack");
            em.EnsureComponent<FollowerCommanderComponent>(handler).InnateFollowerCapacity = 2;
            for (var i = 0; i < hounds.Length; i++)
            {
                hound = em.SpawnEntity("PackHound", map.GridCoords.Offset(new Vector2(1, i)));
                hounds[i] = hound;
                em.AddComponent(hound, new FollowerAutoRecruitComponent { Commander = handler });
            }
            em.System<NPCSystem>().IssueFollowerOrder(handler, FollowerOrderType.PackGuard);
            Assert.That(hounds.All(uid => !em.HasComponent<PackAnimalGuardComponent>(uid)), Is.True);
        });
        await pair.RunTicksSync(10);
        async Task CheckWheel(bool available)
        {
            await pair.Client.WaitAssertion(() =>
            {
                using var menu = new EmotesMenu();
                var orders = menu.FindControl<RadialContainer>("Followers").Children
                    .OfType<FollowerOrderMenuButton>().Select(button => button.Order).ToArray();
                Assert.That(orders.Contains(FollowerOrderType.PackHunt), Is.EqualTo(available));
                Assert.That(orders.Contains(FollowerOrderType.PackGuard), Is.EqualTo(available));
            });
        }
        await CheckWheel(false);
        await pair.Server.WaitAssertion(() => em.EnsureComponent<PackMemberComponent>(handler));
        await pair.RunTicksSync(10);
        await CheckWheel(true);
        async Task Order(FollowerOrderType order)
        {
            await pair.Client.WaitPost(() => client.RaisePredictiveEvent(new IssueFollowerOrderMessage(order)));
            await pair.RunTicksSync(10);
        }
        float BiteDamage() => em.GetComponent<DamageableComponent>(urist).Damage.DamageDict
            .Where(kv => kv.Key is "Blunt" or "Slash" or "Piercing").Sum(kv => kv.Value.Float());
        await Order(FollowerOrderType.PackGuard);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(hounds.All(uid => em.HasComponent<PackAnimalGuardComponent>(uid)), Is.True);
            urist = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(4, 0)));
        });
        await pair.RunTicksSync(120);
        await pair.Server.WaitAssertion(() => Assert.That(BiteDamage(), Is.Zero));
        await Order(FollowerOrderType.HoldPosition);
        await Order(FollowerOrderType.PackHunt);
        var damage = 0f;
        for (var attempt = 0; attempt < 16 && damage == 0; attempt++)
        {
            await pair.RunTicksSync(30);
            await pair.Server.WaitPost(() => damage = BiteDamage());
        }
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(hounds.All(uid => !em.HasComponent<PackAnimalGuardComponent>(uid)), Is.True);
            var ai = em.GetComponent<HTNComponent>(hound);
            var pos = em.System<SharedTransformSystem>();
            Assert.That(damage, Is.GreaterThan(0), $"Hound at {pos.GetWorldPosition(hound)}, Urist at {pos.GetWorldPosition(urist)}, plan {ai.RootTask.Task} / {ai.Plan?.CurrentOperator}, nearby targets {string.Join(", ", em.System<NpcFactionSystem>().GetNearbyHostiles(hound, 10))}.");
            em.DeleteEntity(urist);
        });
        await Order(FollowerOrderType.PackGuard);
        await pair.Server.WaitAssertion(() =>
            urist = em.SpawnEntity("MobHuman", em.GetComponent<TransformComponent>(hound).Coordinates));
        await pair.RunTicksSync(120);
        await pair.Server.WaitAssertion(() => Assert.That(BiteDamage(), Is.Zero));
        await pair.Server.WaitPost(() => pair.Server.PlayerMan.SetAttachedEntity(session, null));
        await pair.CleanReturnAsync();
    }
}
