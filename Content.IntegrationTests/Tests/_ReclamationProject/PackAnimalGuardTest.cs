#nullable enable
using System.Linq;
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
    [TestCase("PackHound")]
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
            factions.ClearFactions(bystander);
            factions.AddFaction(bystander, "Wastelander");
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
            var originalOrder = follower.Order;
            Assert.That(Order(bystander, "pack-animal-order-guard"), Is.Null);
            Assert.That(factions.IsEntityHostile(animal, bystander), Is.True);
            var htn = em.GetComponent<HTNComponent>(animal);
            htn.Blackboard.SetValue(NPCBlackboard.CurrentOrderedTarget, bystander);
            factions.AggroEntity(animal, bystander);
            var guard = Order(handler, "pack-animal-order-guard");
            Assert.That(guard, Is.Not.Null);
            guard!.Act!();

            Assert.That(follower.Commander, Is.EqualTo(handler));
            Assert.That(follower.Order, Is.EqualTo(originalOrder));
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
            if (em.TryGetComponent<NPCRetaliationComponent>(animal, out var retaliation))
            {
                retaliation.RetaliateFriendlies = true;
                Assert.That(em.System<NPCRetaliationSystem>().TryRetaliate((animal, retaliation), controlledFeral), Is.False);
            }

            var hunt = Order(handler, "pack-animal-order-hunt");
            Assert.That(hunt, Is.Not.Null);
            hunt!.Act!();
            Assert.That(factions.IsEntityHostile(animal, bystander), Is.True);
            Assert.That(factions.IsEntityHostile(animal, controlledFeral), Is.True);
            Assert.That(factions.IsEntityFriendly(animal, pet), Is.True);
            Order(handler, "npc-order-stop-following-neutral")!.Act!();
            guard.Act!();
            Assert.That(factions.IsPackGuard(animal), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
