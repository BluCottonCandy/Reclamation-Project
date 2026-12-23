using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.FEV;
using Content.Server._ReclamationProject.Institute.Changeling;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Body.Systems;
using Content.Shared._ReclamationProject.Hallucinations;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
using Content.Shared.Implants;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - the Institute changeling injector and the FEV strain that kills Shapeshifters (user, 2026-12-22).</summary>
[TestFixture]
public sealed class ChangelingInjectorTest
{
    private static DamageSpecifier Hurt(string type, float amount) => new() { DamageDict = { [type] = amount } };

    private static Entity<ChangelingCellsComponent> Inject(IEntityManager em, EntityUid body)
    {
        em.System<SharedSubdermalImplantSystem>().AddImplant(body, ChangelingCellsSystem.Implant);
        return (body, em.GetComponent<ChangelingCellsComponent>(body));
    }

    private static EntityUid Mind(IEntityManager em, EntityUid body)
    {
        var minds = em.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind, body);
        return mind;
    }

    [Test]
    public async Task HealsAndStoresPoison()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid body = default;

        await server.WaitAssertion(() =>
        {
            body = em.SpawnEntity("MobHuman", map.GridCoords);
            var cells = Inject(em, body);
            var damage = em.System<DamageableSystem>();
            damage.TryChangeDamage(body, Hurt("Poison", 30), true);
            var dict = em.GetComponent<DamageableComponent>(body).Damage.DamageDict;
            Assert.That(dict.GetValueOrDefault("Poison").Float(), Is.EqualTo(0f), "poison still hurts");
            Assert.That(cells.Comp.State.Gland.Poison, Is.EqualTo(30f).Within(0.01f), "the gland didn't store the poison");
            damage.TryChangeDamage(body, Hurt("Poison", 500), true);
            Assert.That(cells.Comp.State.Gland.Poison, Is.EqualTo(PoisonGlandSystem.Size), "the gland has no limit");

            var system = em.System<ChangelingCellsSystem>();
            Assert.That(system.CanTakeCells(body), Is.False, "the injector works twice");
            var shifter = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<SkinWalkerPredatorComponent>(shifter);
            Assert.That(system.CanTakeCells(shifter), Is.False, "the injector works on a normal Shapeshifter");

            foreach (var key in new[] { "Feed", "Shape", "LastResort" })
                Assert.That(cells.Comp.Actions, Does.ContainKey(key));
            Assert.That(em.GetComponent<PoisonGlandComponent>(body).Actions, Has.Count.EqualTo(3), "the gland buttons are missing");
            Assert.That(em.GetComponent<ChangelingAdaptationsComponent>(body).Actions, Is.Empty, "the shop abilities are free");

            var shot = new ChangelingNeedleEvent { Performer = body, Target = new EntityCoordinates(map.Grid, new System.Numerics.Vector2(4.5f, 0.5f)) };
            em.EventBus.RaiseLocalEvent(body, shot);
            Assert.That(shot.Handled, "the bone needle didn't fire");
            Assert.That(cells.Comp.State.Gland.Poison, Is.EqualTo(80f).Within(0.01f), "the needle didn't use 20 poison");
            var needles = em.EntityQueryEnumerator<Content.Shared.Projectiles.ProjectileComponent, MetaDataComponent>();
            var found = false;
            while (needles.MoveNext(out _, out var projectile, out var meta))
            {
                if (meta.EntityPrototype?.ID != "ChangelingBoneNeedle")
                    continue;
                found = true;
                Assert.That(projectile.Damage.DamageDict["Poison"].Float(), Is.EqualTo(20f));
                Assert.That(projectile.Damage.DamageDict["Piercing"].Float(), Is.EqualTo(15f));
            }
            Assert.That(found, "no needle");
        });

        // Healing itself: 2 a second. Measured in the damage system so nothing else can heal at the same time.
        await server.WaitAssertion(() =>
        {
            Assert.That(ChangelingCellsSystem.Healing.DamageDict["Slash"].Float(), Is.EqualTo(-2f));
            Assert.That(ChangelingCellsSystem.Healing.DamageDict["Poison"].Float(), Is.EqualTo(-1f));
            em.System<DamageableSystem>().TryChangeDamage(body, Hurt("Slash", 60), true, doPartDamage: false);
        });
        var start = 0f;
        await server.WaitPost(() => start = em.GetComponent<DamageableComponent>(body).Damage.DamageDict["Slash"].Float());
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            var healed = start - em.GetComponent<DamageableComponent>(body).Damage.DamageDict["Slash"].Float();
            Assert.That(healed, Is.InRange(8f, 13f), $"healed {healed} slash damage in 5 seconds");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The gland takes in anything they drank, for injector users and the normal Shapeshifter (user, 2026-12-23).</summary>
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task GlandTakesDrinksAndShootsThem(bool shapeshifter)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid victim = default;
        await server.WaitAssertion(() =>
        {
            var solutions = em.System<Content.Server.Chemistry.Containers.EntitySystems.SolutionContainerSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            if (shapeshifter)
                em.System<SkinWalkerSystem>().Issue(body, em.EnsureComponent<SkinWalkerPredatorComponent>(body));
            else
                Inject(em, body);
            var gland = em.GetComponent<PoisonGlandComponent>(body);
            Assert.That(gland.Actions, Has.Count.EqualTo(3), "the gland buttons are missing");

            var stomach = em.System<BodySystem>().GetBodyOrgans(body).First(o => em.HasComponent<Content.Server.Body.Components.StomachComponent>(o.Id)).Id;
            Assert.That(solutions.TryGetSolution(stomach, StomachSystem.DefaultSolutionName, out var inside));
            Assert.That(solutions.TryAddSolution(inside!.Value, new Content.Shared.Chemistry.Components.Solution("Water", 20)), "couldn't drink");
            em.EventBus.RaiseLocalEvent(body, new ChangelingFillGlandEvent { Performer = body });
            Assert.That(inside.Value.Comp.Solution.Volume.Float(), Is.EqualTo(0f), "the drink is still in the stomach");
            Assert.That(gland.Store.Liquid.Volume.Float(), Is.EqualTo(20f), "the drink isn't in the gland");

            // Poison shares the room: 80 fits. After that only the Shapeshifter gets hurt.
            em.System<DamageableSystem>().TryChangeDamage(body, Hurt("Poison", 90), true, doPartDamage: false);
            Assert.That(gland.Store.Poison, Is.EqualTo(80f).Within(0.01f), "the gland holds more than 100");
            var hurt = em.GetComponent<DamageableComponent>(body).Damage.DamageDict.GetValueOrDefault("Poison").Float();
            Assert.That(hurt, shapeshifter ? Is.GreaterThan(0f) : Is.EqualTo(0f), "wrong damage from a full gland");

            victim = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new System.Numerics.Vector2(2.5f, 0.5f)));
            var spit = new ChangelingSpitEvent { Performer = body, Target = em.GetComponent<TransformComponent>(victim).Coordinates };
            em.EventBus.RaiseLocalEvent(body, spit);
            Assert.That(spit.Handled, "the spit didn't fire");
            Assert.That(gland.Store.Liquid.Volume.Float(), Is.EqualTo(12f).Within(0.05f), "the spit didn't take its share of the drink");
            Assert.That(gland.Store.Poison, Is.EqualTo(48f).Within(0.05f), "the spit didn't take its share of the poison");

            var shots = em.EntityQueryEnumerator<Content.Shared.Projectiles.ProjectileComponent, MetaDataComponent>();
            EntityUid? shot = null;
            while (shots.MoveNext(out var uid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == "ChangelingPoisonSpit")
                    shot = uid;
            }
            Assert.That(shot, Is.Not.Null, "no spit");
            var hit = new Content.Shared.Projectiles.ProjectileHitEvent(Hurt("Poison", 1), victim, body);
            em.EventBus.RaiseLocalEvent(shot!.Value, ref hit);
            Assert.That(solutions.TryGetSolution(victim, Content.Server.Body.Components.BloodstreamComponent.DefaultChemicalsSolutionName, out _, out var blood));
            Assert.That(blood!.GetTotalPrototypeQuantity("Water").Float(), Is.EqualTo(8f).Within(0.05f), "the drink didn't get into the victim");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EatingGivesDnaFacesAndCreatures()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var mobs = em.System<MobStateSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(body, "Own Name");
            var cells = Inject(em, body);
            var mind = Mind(em, body);

            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(human, "Eaten Person");
            Assert.That(system.Eat(cells, human), Is.False, "ate somebody alive");
            Mind(em, human);
            mobs.ChangeMobState(human, MobState.Dead);
            Assert.That(system.Eat(cells, human), "couldn't eat a dead human");
            var store = em.GetComponent<StoreComponent>(cells.Comp.Implant!.Value);
            Assert.That(store.Balance[ChangelingCellsSystem.Dna].Int(), Is.EqualTo(50), "a player corpse isn't worth 50 DNA");
            Assert.That(system.Eat(cells, human), Is.False, "ate the same corpse twice");

            var mouse = em.SpawnEntity("MobMouse", map.GridCoords);
            mobs.ChangeMobState(mouse, MobState.Dead);
            Assert.That(system.Eat(cells, mouse), "couldn't eat a dead mouse");
            Assert.That(cells.Comp.State.Forms, Does.Contain("MobMouse"), "the mouse shape wasn't learned");

            Assert.That(system.ChooseShape(cells, 1, "Eaten Person", false), "couldn't take the face");
            Assert.That(em.GetComponent<MetaDataComponent>(body).EntityName, Is.EqualTo("Eaten Person"));
            Assert.That(system.ChooseShape(cells, 0, "Own Name", false), "couldn't go back to their own face");
            Assert.That(em.GetComponent<MetaDataComponent>(body).EntityName, Is.EqualTo("Own Name"));

            // Turn into the mouse, and back.
            var form = system.BecomeCreature(cells, "MobMouse");
            Assert.That(form, Is.Not.Null, "couldn't become a mouse");
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(form), "the player isn't in the mouse");
            Assert.That(em.HasComponent<Content.Server.Ghost.Roles.Components.GhostRoleComponent>(form!.Value), Is.False, "the mouse is offered to ghosts");
            em.System<Content.Server.Polymorph.Systems.PolymorphSystem>().Revert((form.Value, null));
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(body), "the player didn't come back");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LastResortAndBackWithEveryAugment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid body = default, mind = default, corpse = default, slug = default, implant = default, host = default;
        var organs = 0;

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            body = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(body, "Joshua Whitman");
            implant = em.System<InstituteUplinkSystem>().GiveUplink(body, 77)!.Value;
            em.System<Content.Server._ReclamationProject.Institute.Relay.InstituteRelaySystem>().TryAddRelayOrgan(body, "InstituteRelayImplantCommand");
            organs = em.System<BodySystem>().GetBodyOrgans(body).Count();
            var cells = Inject(em, body);
            mind = Mind(em, body);
            em.EventBus.RaiseLocalEvent(body, new ChangelingBuyAbilityEvent { Ability = "Mute" });
            em.System<DamageableSystem>().TryChangeDamage(body, Hurt("Slash", 100), true);

            slug = system.Burst(cells);
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(slug), "the player isn't in the slug");
            Assert.That(em.GetComponent<TransformComponent>(body).MapID, Is.Not.EqualTo(map.MapId), "the real body is still lying around");
            corpse = em.SpawnEntity("MobHuman", map.GridCoords);
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            Assert.That(em.EntityExists(body), "the real body was destroyed");
            Assert.That(system.CanTakeOver(slug, corpse), Is.False, "took over somebody alive");
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            Assert.That(system.CanTakeOver(slug, corpse), "can't take a corpse");
            system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(corpse), "the player isn't in the corpse");
            Assert.That(em.System<MobStateSystem>().IsAlive(corpse), "the corpse didn't get up");
            var cells = em.GetComponent<ChangelingCellsComponent>(corpse);
            Assert.That(cells.Actions, Does.ContainKey("Restore"), "abilities got lost");
            Assert.That(em.GetComponent<ChangelingAdaptationsComponent>(corpse).Actions, Does.ContainKey("Mute"), "bought abilities got lost");
        });
        await pair.RunTicksSync(10);

        // Out again, this time a surgeon puts the slug in a second body.
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var bodies = em.System<BodySystem>();
            Assert.That(em.EntityExists(slug), Is.False, "the old slug stayed behind");
            slug = system.Burst((corpse, em.GetComponent<ChangelingCellsComponent>(corpse)));
            host = em.SpawnEntity("MobHuman", map.GridCoords);
            var brain = bodies.GetBodyOrgans(host).First(o => em.HasComponent<Content.Server.Body.Components.BrainComponent>(o.Id)).Id;
            Assert.That(bodies.RemoveOrgan(brain));
            var head = bodies.GetBodyChildrenOfType(host, BodyPartType.Head).First().Id;
            Assert.That(bodies.InsertOrgan(head, slug, "brain"), "the slug doesn't fit in a head");
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(corpse), Is.False, "the borrowed body didn't burst");
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(host), "surgery didn't give the player a body");
            Assert.That(em.System<MobStateSystem>().IsAlive(host), "the new body isn't alive");
            Assert.That(em.TryGetComponent<ChangelingCellsComponent>(host, out var cells), "the new body has no cells");

            // And back to the real one, whole.
            Assert.That(em.System<ChangelingCellsSystem>().Restore((host, cells!)), "couldn't restore the real body");
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(body), "the player isn't in their own body");
            Assert.That(em.GetComponent<TransformComponent>(body).MapID, Is.EqualTo(map.MapId), "the real body isn't here");
            Assert.That(em.GetComponent<MetaDataComponent>(body).EntityPaused, Is.False, "the real body is still paused");
            Assert.That(em.System<MobStateSystem>().IsAlive(body));
            Assert.That(em.GetComponent<DamageableComponent>(body).TotalDamage.Float(), Is.EqualTo(0f), "the real body isn't healed");
            Assert.That(em.System<BodySystem>().GetBodyOrgans(body).Count(), Is.EqualTo(organs), "augments got lost");
            Assert.That(em.System<InstituteUplinkSystem>().FindImplant(body), Is.EqualTo(implant), "the uplink got lost");
            Assert.That(em.System<InstituteOverwatchSystem>().IsDirector(body), "the Director lost their powers");
            var own = em.GetComponent<ChangelingCellsComponent>(body);
            Assert.That(own.Actions.ContainsKey("Restore"), Is.False, "Restore is still there in their own body");
            Assert.That(em.EntityExists(host), Is.False, "the borrowed body stayed behind");
        });
        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>Stabbing the living gives a little DNA, once per victim for a while (user, 2026-12-23).</summary>
    [Test]
    public async Task DrawingDnaFromTheLiving()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var injected = em.SpawnEntity("MobHuman", map.GridCoords);
            var cells = Inject(em, injected);
            Assert.That(cells.Comp.Actions, Does.ContainKey("Draw"), "no Draw DNA button on the injector user");
            var shifter = em.SpawnEntity("MobHuman", map.GridCoords);
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(shifter);
            em.System<SkinWalkerSystem>().Issue(shifter, predator);
            Assert.That(predator.DrawAction, Is.Not.Null, "no Draw DNA button on the Shapeshifter");

            foreach (var (user, wallet) in new[] { (injected, cells.Comp.Implant!.Value), (shifter, predator.Organ!.Value) })
            {
                var victim = em.SpawnEntity("MobHuman", map.GridCoords);
                Mind(em, victim);
                var stab = new ChangelingDrawDnaEvent { Performer = user, Target = victim };
                em.EventBus.RaiseLocalEvent(user, stab);
                Assert.That(stab.Handled, "the stab did nothing");
                Assert.That(em.GetComponent<StoreComponent>(wallet).Balance["SkinWalkerDNA"].Int(), Is.EqualTo(10), "wrong amount of DNA");
                Assert.That(em.System<MobStateSystem>().IsAlive(victim), "the stab killed them");
                Assert.That(em.GetComponent<DamageableComponent>(victim).TotalDamage.Float(), Is.GreaterThan(0f), "the stab doesn't hurt");
                Assert.That(system.Draw(user, victim), Is.EqualTo(0), "the same victim gives DNA over and over");

                var raider = em.SpawnEntity("N14MobRaiderPsycho", map.GridCoords);
                Assert.That(system.Draw(user, raider), Is.EqualTo(10), "wrong amount from a Raider");
                em.System<MobStateSystem>().ChangeMobState(raider, MobState.Dead);
                var corpse = em.SpawnEntity("MobHuman", map.GridCoords);
                Mind(em, corpse);
                em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
                Assert.That(system.Draw(user, corpse), Is.EqualTo(0), "it works on corpses");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A slug can go invisible, and takes a dead body with its button, for both versions (user, 2026-12-23).</summary>
    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public async Task InvisibleSlugTakesABody(bool shapeshifter)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid mind = default, slug = default, corpse = default;
        void Cloak(EntityUid user, EntityUid action)
        {
            em.EventBus.RaiseLocalEvent(action, new Content.Shared._Misfits.Genetics.Abilities.ChameleonInvisibilityActionEvent { Performer = user });
            Assert.That(em.HasComponent<Content.Shared.Stealth.Components.StealthComponent>(user), "didn't go invisible");
        }

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            mind = Mind(em, body);
            if (shapeshifter)
            {
                var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(body);
                em.System<SkinWalkerSystem>().Issue(body, predator);
                em.EventBus.RaiseLocalEvent(body, new SkinWalkerBuyChameleonEvent());
                slug = system.BurstShapeshifter((body, predator))!.Value;
            }
            else
                slug = system.Burst(Inject(em, body));
            Cloak(slug, em.GetComponent<ChangelingSlugComponent>(slug).ChameleonAction!.Value);
            corpse = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(slug).TotalDamage.Float(), Is.EqualTo(0f), "being invisible hurts the slug");
            em.EventBus.RaiseLocalEvent(slug, new ChangelingTakeOverEvent { Performer = slug, Target = corpse });
        });
        await pair.RunSeconds(6);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(corpse), "the slug didn't take the body");
            Assert.That(em.System<MobStateSystem>().IsAlive(corpse), "the body didn't get up");
            var actions = em.GetComponent<ChangelingCellsComponent>(corpse).Actions;
            Assert.That(actions.ContainsKey("Chameleon"), Is.EqualTo(shapeshifter));
            if (shapeshifter)
                Cloak(corpse, actions["Chameleon"]);
        });
        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>The slug fits under every closed door a mouse fits under (user, 2026-12-23).</summary>
    [Test]
    public async Task SlugFitsUnderDoorsLikeAMouse()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var protos = server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();
        await server.WaitAssertion(() =>
        {
            Robust.Shared.Physics.FixturesComponent Fixtures(string id)
            {
                Assert.That(protos.Index<Robust.Shared.Prototypes.EntityPrototype>(id).TryGetComponent(out Robust.Shared.Physics.FixturesComponent? comp, factory), id);
                return comp!;
            }
            static bool Blocks(Robust.Shared.Physics.FixturesComponent a, Robust.Shared.Physics.FixturesComponent b) =>
                a.Fixtures.Values.Any(x => b.Fixtures.Values.Any(y => x.Hard && y.Hard &&
                    ((x.CollisionMask & y.CollisionLayer) != 0 || (y.CollisionMask & x.CollisionLayer) != 0)));

            var slug = Fixtures(ChangelingCellsSystem.Slug);
            var mouse = Fixtures("MobMouse");
            int open = 0, shut = 0;
            var blocked = new List<string>();
            foreach (var proto in protos.EnumeratePrototypes<Robust.Shared.Prototypes.EntityPrototype>())
            {
                if (proto.Abstract || !proto.TryGetComponent<Content.Shared.Doors.Components.DoorComponent>(out _, factory) ||
                    !proto.TryGetComponent<Robust.Shared.Physics.FixturesComponent>(out var door, factory))
                    continue;
                Assert.That(Blocks(slug, door), Is.EqualTo(Blocks(mouse, door)), $"{proto.ID} treats the slug differently from a mouse");
                if (Blocks(slug, door)) { shut++; blocked.Add(proto.ID); } else open++;
            }
            TestContext.Out.WriteLine($"DOORS passable {open}, blocked {shut}: {string.Join(", ", blocked)}");
            Assert.That(open, Is.GreaterThan(shut), "most doors stop the slug");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A slug grows a matching head on a headless body, even if the old head is gone, and the invisibility mutation comes along (user, 2026-12-23).</summary>
    [Test]
    public async Task HeadlessBodyGrowsAMatchingHead()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid mind = default, corpse = default;
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var bodies = em.System<Content.Server.Body.Systems.BodySystem>();
            var looks = em.System<Content.Server.Humanoid.HumanoidAppearanceSystem>();
            var mutations = em.System<Content.Shared._Misfits.Genetics.Mutations.MutationSystem>();

            corpse = em.SpawnEntity("MobHuman", map.GridCoords);
            looks.AddMarking(corpse, "HumanHairAfro", Robust.Shared.Maths.Color.Red);
            looks.SetSkinColor(corpse, Robust.Shared.Maths.Color.FromHex("#8d5524"));
            var skin = em.GetComponent<Content.Shared.Humanoid.HumanoidAppearanceComponent>(corpse).SkinColor;
            var head = bodies.GetBodyChildrenOfType(corpse, Content.Shared.Body.Part.BodyPartType.Head).Single();
            Assert.That(em.System<Robust.Shared.Containers.SharedContainerSystem>().TryRemoveFromContainer(head.Id, true), "couldn't cut the head off");
            em.DeleteEntity(head.Id);
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            Assert.That(bodies.GetBodyChildrenOfType(corpse, Content.Shared.Body.Part.BodyPartType.Head).Any(), Is.False);

            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            mind = Mind(em, user);
            var cells = Inject(em, user);
            Assert.That(mutations.AddMutation(user, ChangelingCellsSystem.Invisibility, automatic: true), "the chameleon mutation doesn't work on an injector user");
            var slug = system.Burst(cells);
            Assert.That(system.CanTakeOver(slug, corpse), "a headless body is refused");
            system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);

            var grown = bodies.GetBodyChildrenOfType(corpse, Content.Shared.Body.Part.BodyPartType.Head).ToArray();
            Assert.That(grown, Has.Length.EqualTo(1), "no new head");
            var look = em.GetComponent<Content.Shared.Humanoid.HumanoidAppearanceComponent>(corpse);
            var hair = look.MarkingSet.Markings[Content.Shared.Humanoid.Markings.MarkingCategories.Hair];
            Assert.That(hair.Count(x => x.MarkingId == "HumanHairAfro"), Is.EqualTo(1), "the hair doesn't match");
            Assert.That(look.PermanentlyHidden, Does.Not.Contain(Content.Shared.Humanoid.HumanoidVisualLayers.Hair));
            Assert.That(look.PermanentlyHidden, Does.Not.Contain(Content.Shared.Humanoid.HumanoidVisualLayers.Head));
            Assert.That(em.GetComponent<Content.Shared._Shitmed.Body.Part.BodyPartAppearanceComponent>(grown[0].Id).Color, Is.EqualTo(skin), "the skin doesn't match");
            Assert.That(mutations.HasMutation(corpse, ChangelingCellsSystem.Invisibility), "the invisibility mutation didn't come along");
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(corpse));
            Assert.That(em.System<MobStateSystem>().IsAlive(corpse), "the body didn't stay alive");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>An injector user heals and shrugs off poison as a slug and as a creature, and pain doesn't stop them (user, 2026-12-23).</summary>
    [Test]
    public async Task InjectorKeepsHealingInEveryShape()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid slug = default, creature = default, host = default, mind = default, real = default;
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var damage = em.System<DamageableSystem>();
            Entity<ChangelingCellsComponent> Injected(out EntityUid itsMind)
            {
                var uid = em.SpawnEntity("MobHuman", map.GridCoords);
                itsMind = Mind(em, uid);
                return Inject(em, uid);
            }

            slug = system.Burst(Injected(out _));
            creature = system.BecomeCreature(Injected(out _), "MobMouse")!.Value;
            foreach (var uid in new[] { slug, creature })
            {
                damage.TryChangeDamage(uid, Hurt("Poison", 30), true);
                Assert.That(em.GetComponent<DamageableComponent>(uid).TotalDamage.Float(), Is.EqualTo(0f), $"poison hurts {em.ToPrettyString(uid)}");
                damage.TryChangeDamage(uid, Hurt("Slash", 6), true);
            }

            var user = Injected(out mind);
            real = user;
            var second = system.Burst(user);
            host = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MobStateSystem>().ChangeMobState(host, MobState.Dead);
            system.TakeOver((second, em.GetComponent<ChangelingSlugComponent>(second)), host);
            em.EventBus.RaiseLocalEvent(host, new ChangelingRestoreEvent { Performer = host });
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            foreach (var uid in new[] { slug, creature })
                Assert.That(em.GetComponent<DamageableComponent>(uid).TotalDamage.Float(), Is.EqualTo(0f), $"{em.ToPrettyString(uid)} doesn't heal");
            em.System<DamageableSystem>().TryChangeDamage(host, Hurt("Slash", 20), true);
        });
        await pair.RunSeconds(6);
        await server.WaitAssertion(() => Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(real), "being hurt stopped Restore your body"));
        await pair.CleanReturnAsync();
    }

    /// <summary>The strain never touches an injector user, whatever body or shape they are in (user, 2026-12-23).</summary>
    [Test]
    public async Task StrainIgnoresInjectorUsersInEveryBody()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var safe = new List<EntityUid>();
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            EntityUid Injected()
            {
                var uid = em.SpawnEntity("MobHuman", map.GridCoords);
                Inject(em, uid);
                Mind(em, uid);
                return uid;
            }

            safe.Add(Injected());
            safe.Add(system.BecomeCreature(Injected(), "MobMouse")!.Value);
            var first = Injected();
            safe.Add(system.Burst((first, em.GetComponent<ChangelingCellsComponent>(first))));
            var second = Injected();
            var slug = system.Burst((second, em.GetComponent<ChangelingCellsComponent>(second)));
            var corpse = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
            safe.Add(corpse);

            foreach (var uid in safe)
            {
                em.System<FEVStrainSystem>().Exposure(uid, FEVStrain.Shapeshifter, 40);
                Assert.That(em.HasComponent<DrugHighComponent>(uid), Is.False, $"{em.ToPrettyString(uid)} is tripping");
            }
        });
        await pair.RunSeconds(33);
        await server.WaitAssertion(() =>
        {
            foreach (var uid in safe)
                Assert.That(em.System<MobStateSystem>().IsAlive(uid), $"the strain hurt {em.ToPrettyString(uid)}");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The normal Shapeshifter's Last Resort, DNA in a borrowed body, and the way back (user, 2026-12-23).</summary>
    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public async Task ShapeshifterLastResort(bool strain)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid body = default, mind = default, corpse = default, slug = default;

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var mobs = em.System<MobStateSystem>();
            body = em.SpawnEntity("MobHuman", map.GridCoords);
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(body);
            em.System<SkinWalkerSystem>().Issue(body, predator);
            mind = Mind(em, body);
            Assert.That(predator.LastResortAction, Is.Not.Null, "no Last Resort button");
            // The injector's abilities, bought in the Shapeshifter's own shop.
            var organ = predator.Organ!.Value;
            var shop = em.GetComponent<StoreComponent>(organ);
            shop.Balance["SkinWalkerDNA"] = 1700;
            foreach (var ability in new[] { "Voice", "Acid", "StealFace", "Mute", "Slow", "Shapes" })
                em.EventBus.RaiseLocalEvent(organ, new Content.Shared.Store.StoreBuyListingMessage("SkinWalkerBuy" + ability) { Actor = body });
            Assert.That(shop.Balance["SkinWalkerDNA"].Int(), Is.EqualTo(0), "wrong prices");
            Assert.That(em.GetComponent<ChangelingAdaptationsComponent>(body).Actions.Keys, Is.EquivalentTo(new[] { "Voice", "Acid", "StealFace", "Mute", "Slow" }));

            // Eat a mouse, become a mouse, and back.
            var mouse = em.SpawnEntity("MobMouse", map.GridCoords);
            mobs.ChangeMobState(mouse, MobState.Dead);
            Assert.That(em.System<SkinWalkerSystem>().Consume(body, mouse), "couldn't eat the mouse");
            var index = predator.Faces.Count;
            Assert.That(em.System<SkinWalkerSystem>().ChooseForm(body, predator, index, em.System<ChangelingCellsSystem>().FormName("MobMouse"), false), "couldn't become a mouse");
            var form = em.GetComponent<MindComponent>(mind).OwnedEntity!.Value;
            Assert.That(em.GetComponent<MetaDataComponent>(form).EntityPrototype?.ID, Is.EqualTo("MobMouse"));
            em.System<Content.Server.Polymorph.Systems.PolymorphSystem>().Revert((form, null));
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(body));
            shop.Balance["SkinWalkerDNA"] = 0;

            em.EventBus.RaiseLocalEvent(body, new SkinWalkerBuyArmorEvent());
            em.System<DamageableSystem>().TryChangeDamage(body, Hurt("Poison", 30), true);

            // A real death is final. Hybernate isn't.
            predator.ElixirDeath = true;
            mobs.ChangeMobState(body, MobState.Dead);
            predator.ElixirDeath = false;
            Assert.That(system.BurstShapeshifter((body, predator)), Is.Null, "got out of a real death");
            mobs.ChangeMobState(body, MobState.Alive);

            var burst = new ChangelingLastResortEvent { Performer = body };
            em.EventBus.RaiseLocalEvent(body, burst);
            slug = em.GetComponent<MindComponent>(mind).OwnedEntity!.Value;
            Assert.That(em.HasComponent<ChangelingSlugComponent>(slug), "the player isn't in a slug");
            corpse = em.SpawnEntity("MobHuman", map.GridCoords);
            mobs.ChangeMobState(corpse, MobState.Dead);
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
            var cells = em.GetComponent<ChangelingCellsComponent>(corpse);
            Assert.That(em.GetComponent<MetaDataComponent>(cells.Implant!.Value).EntityPrototype?.ID, Is.EqualTo(ChangelingCellsSystem.BorrowedShop), "the Shapeshifter got the wrong shop");
            // Their own shop works here: old adaptations go to the real body, and nothing can be bought twice.
            var away = em.GetComponent<SkinWalkerPredatorComponent>(body);
            var shared = em.GetComponent<StoreComponent>(cells.Implant.Value);
            em.GetComponent<StoreComponent>(away.Organ!.Value).Balance["SkinWalkerDNA"] = 1500;
            foreach (var id in new[] { "SkinWalkerBuyRegrow", "SkinWalkerBuyChameleon", "SkinWalkerBuyMute" })
                em.EventBus.RaiseLocalEvent(cells.Implant.Value, new Content.Shared.Store.StoreBuyListingMessage(id) { Actor = corpse });
            Assert.That(shared.Balance["SkinWalkerDNA"].Int(), Is.EqualTo(400), "the borrowed shop charged wrong");
            Assert.That(em.GetComponent<StoreComponent>(away.Organ.Value).Balance["SkinWalkerDNA"].Int(), Is.EqualTo(400), "the DNA isn't shared");
            Assert.That(away.RegrowAction, Is.Not.Null, "the real body didn't get what was bought");
            Assert.That(cells.Actions, Does.ContainKey("Chameleon"), "Chameleon Skin doesn't work in the borrowed body");
            shared.Balance["SkinWalkerDNA"] = 0;
            Assert.That(cells.Actions, Does.ContainKey("Restore").And.ContainKey("Feed").And.ContainKey("LastResort"));
            Assert.That(em.GetComponent<PoisonGlandComponent>(corpse).Store.Poison, Is.EqualTo(24f).Within(6.1f), "the gland didn't come along");
            Assert.That(system.AwayFrom(corpse), Is.EqualTo(body));
            Assert.That(em.GetComponent<ChangelingAdaptationsComponent>(corpse).Actions, Does.ContainKey("Mute"), "bought abilities got lost");

            var predator = em.GetComponent<SkinWalkerPredatorComponent>(body);
            var prey = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(prey, "Eaten Person");
            Mind(em, prey);
            em.System<MobStateSystem>().ChangeMobState(prey, MobState.Dead);
            Assert.That(system.Eat((corpse, cells), prey), "can't eat in a borrowed body");
            Assert.That(em.GetComponent<StoreComponent>(predator.Organ!.Value).Balance["SkinWalkerDNA"].Int(), Is.EqualTo(50), "the DNA got lost");
            Assert.That(predator.Faces.Any(f => f.Name == "Eaten Person"), "the face got lost");
            em.System<DamageableSystem>().TryChangeDamage(corpse, Hurt("Slash", 40), true, doPartDamage: false);

            if (strain)
                em.System<FEVStrainSystem>().Exposure(corpse, FEVStrain.Shapeshifter, 20);
        });

        if (strain)
        {
            await pair.RunSeconds(33);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.System<MobStateSystem>().IsDead(corpse), "a borrowed body saved them from the strain");
                em.EventBus.RaiseLocalEvent(corpse, new ChangelingLastResortEvent { Performer = corpse });
                Assert.That(em.HasComponent<ChangelingCellsComponent>(corpse), "they burst out after a real death");
            });
            await pair.CleanReturnAsync();
            return;
        }

        var before = 0f;
        await server.WaitPost(() => before = em.GetComponent<DamageableComponent>(corpse).Damage.DamageDict["Slash"].Float());
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(before - em.GetComponent<DamageableComponent>(corpse).Damage.DamageDict["Slash"].Float(), Is.LessThan(5f), "the Shapeshifter got the injector's healing");
            Assert.That(em.System<ChangelingCellsSystem>().Restore((corpse, em.GetComponent<ChangelingCellsComponent>(corpse))), "couldn't restore");
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(body), "the player isn't in their own body");
            var predator = em.GetComponent<SkinWalkerPredatorComponent>(body);
            Assert.That(predator.Armored && !predator.Sleeping, "adaptations got lost");
            Assert.That(em.System<MobStateSystem>().IsAlive(body));
            Assert.That(em.HasComponent<ChangelingCellsComponent>(body), Is.False, "they came back with the injector's cells");
        });
        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StrainKillsOnlyShapeshifters()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid shifter = default, half = default, human = default, injected = default, deer = default, animal = default;

        await server.WaitAssertion(() =>
        {
            shifter = em.SpawnEntity("MobHuman", map.GridCoords);
            half = em.SpawnEntity("MobHuman", map.GridCoords);
            foreach (var uid in new[] { shifter, half })
                em.System<SkinWalkerSystem>().Issue(uid, em.EnsureComponent<SkinWalkerPredatorComponent>(uid));
            human = em.SpawnEntity("MobHuman", map.GridCoords);
            injected = em.SpawnEntity("MobHuman", map.GridCoords);
            Inject(em, injected);
            var fev = em.System<FEVStrainSystem>();
            foreach (var uid in new[] { shifter, human, injected })
                fev.Exposure(uid, FEVStrain.Shapeshifter, 20);
            fev.Exposure(half, FEVStrain.Shapeshifter, 10);

            // Being an animal doesn't save them.
            animal = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SkinWalkerSystem>().Issue(animal, em.EnsureComponent<SkinWalkerPredatorComponent>(animal));
            em.EventBus.RaiseLocalEvent(animal, new SkinWalkerBuyDeerEvent());
            em.EventBus.RaiseLocalEvent(animal, new SkinWalkerDeerEvent { Performer = animal });
            deer = em.EntityQuery<SkinWalkerDeerFormComponent>().Single().Owner;
            fev.Exposure(deer, FEVStrain.Shapeshifter, 20);
            Assert.That(em.HasComponent<DrugHighComponent>(deer), "the animal isn't tripping");
            Assert.That(em.HasComponent<DrugHighComponent>(shifter), "the Shapeshifter isn't tripping");
            foreach (var uid in new[] { half, human, injected })
                Assert.That(em.HasComponent<DrugHighComponent>(uid), Is.False, "somebody else is tripping");
        });
        await pair.RunSeconds(20);
        await server.WaitAssertion(() => Assert.That(em.System<MobStateSystem>().IsDead(shifter), Is.False, "died before the 30 seconds were over"));
        await pair.RunSeconds(13);
        await server.WaitAssertion(() =>
        {
            var mobs = em.System<MobStateSystem>();
            var strain = em.GetComponentOrNull<ShapeshifterStrainComponent>(shifter);
            Assert.That(mobs.IsDead(shifter), $"20u didn't kill the Shapeshifter: {em.GetComponent<Content.Shared.Mobs.Components.MobStateComponent>(shifter).CurrentState}, " +
                $"damage {em.GetComponent<DamageableComponent>(shifter).TotalDamage}, dies at {strain?.DiesAt}, metabolized {strain?.Metabolized}, now {server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime}");
            Assert.That(em.GetComponent<SkinWalkerPredatorComponent>(shifter).Sleeping, Is.False, "the Shapeshifter can wake up again");
            Assert.That(mobs.IsDead(animal), "20u didn't kill the Shapeshifter in animal form");
            Assert.That(em.EntityExists(deer), Is.False, "the animal is still there");
            Assert.That(em.GetComponent<TransformComponent>(animal).MapID, Is.EqualTo(map.MapId), "the dead Shapeshifter isn't here");
            foreach (var uid in new[] { half, human, injected })
                Assert.That(mobs.IsAlive(uid), "it killed somebody else");
        });
        await pair.CleanReturnAsync();
    }
}
