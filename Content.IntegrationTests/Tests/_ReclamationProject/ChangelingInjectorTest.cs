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
using Content.Shared._Misfits.Genetics.Abilities;
using Content.Shared._Misfits.Genetics.Mutations;
using Content.Shared.Nutrition.Components;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
using Content.Shared.Implants;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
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
            damage.TryChangeDamage(body, Hurt("Poison", 900), true);
            Assert.That(cells.Comp.State.Gland.Poison, Is.EqualTo(600f), "the gland doesn't hold exactly 600");

            var system = em.System<ChangelingCellsSystem>();
            Assert.That(system.CanTakeCells(body), Is.False, "the injector works twice");
            var shifter = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<SkinWalkerPredatorComponent>(shifter);
            Assert.That(system.CanTakeCells(shifter), Is.False, "the injector works on a normal Shapeshifter");

            foreach (var key in new[] { "Feed", "Shape", "LastResort" })
                Assert.That(cells.Comp.Actions, Does.ContainKey(key));
            Assert.That(em.GetComponent<PoisonGlandComponent>(body).Actions, Has.Count.EqualTo(4), "the gland buttons are missing");
            Assert.That(em.GetComponent<ChangelingAdaptationsComponent>(body).Actions, Is.Empty, "the shop abilities are free");

            var shot = new ChangelingNeedleEvent { Performer = body, Target = new EntityCoordinates(map.Grid, new System.Numerics.Vector2(4.5f, 0.5f)) };
            em.EventBus.RaiseLocalEvent(body, shot);
            Assert.That(shot.Handled, "the bone needle didn't fire");
            Assert.That(cells.Comp.State.Gland.Poison, Is.EqualTo(580f).Within(0.01f), "the needle didn't use 20 poison");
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
            Assert.That(gland.Actions, Has.Count.EqualTo(shapeshifter ? 3 : 4), "the gland buttons are missing");

            var stomach = em.System<BodySystem>().GetBodyOrgans(body).First(o => em.HasComponent<Content.Server.Body.Components.StomachComponent>(o.Id)).Id;
            Assert.That(solutions.TryGetSolution(stomach, StomachSystem.DefaultSolutionName, out var inside));
            Assert.That(solutions.TryAddSolution(inside!.Value, new Content.Shared.Chemistry.Components.Solution("Water", 20)), "couldn't drink");
            em.EventBus.RaiseLocalEvent(body, new ChangelingFillGlandEvent { Performer = body });
            Assert.That(inside.Value.Comp.Solution.Volume.Float(), Is.EqualTo(0f), "the drink is still in the stomach");
            Assert.That(gland.Store.Liquid.Volume.Float(), Is.EqualTo(20f), "the drink isn't in the gland");

            // Poison shares the room: 80 fits in 100, or 580 in the injector's 600. After that only the Shapeshifter gets hurt.
            var fits = shapeshifter ? 80f : 580f;
            em.System<DamageableSystem>().TryChangeDamage(body, Hurt("Poison", fits + 10), true, doPartDamage: false);
            Assert.That(gland.Store.Poison, Is.EqualTo(fits).Within(0.01f), "the gland holds the wrong amount");
            var hurt = em.GetComponent<DamageableComponent>(body).Damage.DamageDict.GetValueOrDefault("Poison").Float();
            Assert.That(hurt, shapeshifter ? Is.GreaterThan(0f) : Is.EqualTo(0f), "wrong damage from a full gland");

            victim = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new System.Numerics.Vector2(2.5f, 0.5f)));
            var spit = new ChangelingSpitEvent { Performer = body, Target = em.GetComponent<TransformComponent>(victim).Coordinates };
            em.EventBus.RaiseLocalEvent(body, spit);
            Assert.That(spit.Handled, "the spit didn't fire");
            Assert.That(gland.Store.Liquid.Volume.Float(), Is.EqualTo(shapeshifter ? 12f : 18.67f).Within(0.05f), "the spit didn't take its share of the drink");
            Assert.That(gland.Store.Poison, Is.EqualTo(shapeshifter ? 48f : 541.33f).Within(0.05f), "the spit didn't take its share of the poison");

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
            Assert.That(blood!.GetTotalPrototypeQuantity("Water").Float(), Is.EqualTo(shapeshifter ? 8f : 1.33f).Within(0.05f), "the drink didn't get into the victim");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Injector users put chems straight in from their hand or by right-click. The normal Shapeshifter can't (user, 2026-12-24).</summary>
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task ChemsGoStraightIntoTheGland(bool shapeshifter)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var solutions = em.System<Content.Server.Chemistry.Containers.EntitySystems.SolutionContainerSystem>();
            var hands = em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            if (shapeshifter)
                em.System<SkinWalkerSystem>().Issue(body, em.EnsureComponent<SkinWalkerPredatorComponent>(body));
            else
                Inject(em, body);
            var store = em.GetComponent<PoisonGlandComponent>(body).Store;
            Assert.That(store.Size, Is.EqualTo(shapeshifter ? 100f : 600f));

            Content.Shared.Chemistry.Components.Solution Inside(EntityUid container, string name)
            {
                Assert.That(solutions.TryGetSolution(container, name, out _, out var found), $"no {name}");
                return found!;
            }

            // The button takes what is in their hand.
            var beaker = em.SpawnEntity("Beaker", map.GridCoords);
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out var fill));
            solutions.TryAddSolution(fill!.Value, new Content.Shared.Chemistry.Components.Solution("Water", 40));
            Assert.That(hands.TryPickupAnyHand(body, beaker), "couldn't hold the beaker");
            hands.TrySetActiveHand(body, em.GetComponent<Content.Shared.Hands.Components.HandsComponent>(body).Hands.Values.First(h => h.HeldEntity == beaker).Name);
            em.EventBus.RaiseLocalEvent(body, new ChangelingFillGlandEvent { Performer = body });
            Assert.That(Inside(beaker, "beaker").Volume.Float(), Is.EqualTo(shapeshifter ? 40f : 0f), "wrong amount left in the beaker");
            Assert.That(store.Liquid.Volume.Float(), Is.EqualTo(shapeshifter ? 0f : 40f), "wrong amount in the gland");

            // Right-click works on a syringe and a big jug on the floor. What doesn't fit stays behind.
            var verbs = em.System<Content.Server.Verbs.VerbSystem>();
            bool Click(EntityUid target)
            {
                var verb = verbs.GetLocalVerbs(target, body, typeof(Content.Shared.Verbs.InnateVerb)).FirstOrDefault(v => v.Text == Loc.GetString("changeling-cells-gland-verb"));
                verb?.Act?.Invoke();
                return verb != null;
            }
            var syringe = em.SpawnEntity("Syringe", map.GridCoords);
            Assert.That(solutions.TryGetSolution(syringe, "injector", out var needle));
            solutions.TryAddSolution(needle!.Value, new Content.Shared.Chemistry.Components.Solution("Water", 10));
            var jug = em.SpawnEntity("Jug", map.GridCoords);
            Assert.That(solutions.TryGetSolution(jug, "beaker", out var big));
            solutions.TryAddSolution(big!.Value, new Content.Shared.Chemistry.Components.Solution("Water", 200));
            var before = big.Value.Comp.Solution.Volume.Float();
            Assert.That(Click(syringe), Is.EqualTo(!shapeshifter));
            store.Poison = shapeshifter ? 0f : 400f; // leaves room for 150 of the jug's 200
            Assert.That(Click(jug), Is.EqualTo(!shapeshifter));
            Assert.That(Click(beaker), Is.False, "an empty beaker has the verb");
            Assert.That(before, Is.EqualTo(200f), "the jug is too small for this test");
            if (!shapeshifter)
            {
                Assert.That(Inside(syringe, "injector").Volume.Float(), Is.EqualTo(0f));
                Assert.That(store.Liquid.Volume.Float(), Is.EqualTo(200f), "the gland doesn't hold 600");
                Assert.That(Inside(jug, "beaker").Volume.Float(), Is.EqualTo(50f), "what didn't fit is gone");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>An advanced changeling picks how much a bone needle carries, up to 100 (user, 2026-12-24).</summary>
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task NeedleDoseCanBeSet(bool shapeshifter)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var solutions = em.System<Content.Server.Chemistry.Containers.EntitySystems.SolutionContainerSystem>();
            var glands = em.System<PoisonGlandSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            if (shapeshifter)
                em.System<SkinWalkerSystem>().Issue(body, em.EnsureComponent<SkinWalkerPredatorComponent>(body));
            else
                Inject(em, body);
            var gland = em.GetComponent<PoisonGlandComponent>(body);

            foreach (var (asked, carries) in new[] { (60f, 60f), (100f, 100f), (5000f, 100f), (-3f, 5f) })
            {
                gland.Store.Poison = 0f;
                gland.Store.Liquid.RemoveAllSolution();
                gland.Store.Add(new Content.Shared.Chemistry.Components.Solution("Water", 100));
                glands.SetDose((body, gland), asked);
                var amount = shapeshifter ? 20f : carries;
                em.EventBus.RaiseLocalEvent(body, new ChangelingNeedleEvent { Performer = body, Target = new EntityCoordinates(map.Grid, new System.Numerics.Vector2(4.5f, 0.5f)) });
                Assert.That(gland.Store.Liquid.Volume.Float(), Is.EqualTo(100f - amount).Within(0.05f), $"asked for {asked}");
                var needles = em.EntityQueryEnumerator<Content.Shared.Projectiles.ProjectileComponent>();
                Assert.That(needles.MoveNext(out var needle, out _), "no needle");
                Assert.That(solutions.TryGetSolution(needle, "gland", out _, out var inside));
                Assert.That(inside!.Volume.Float(), Is.EqualTo(amount).Within(0.05f), "the needle carries the wrong amount");

                // All of it goes into whoever it hits.
                var victim = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new System.Numerics.Vector2(6.5f, 0.5f)));
                var hit = new Content.Shared.Projectiles.ProjectileHitEvent(Hurt("Piercing", 1), victim, body);
                em.EventBus.RaiseLocalEvent(needle, ref hit);
                Assert.That(solutions.TryGetSolution(victim, Content.Server.Body.Components.BloodstreamComponent.DefaultChemicalsSolutionName, out _, out var blood));
                Assert.That(blood!.GetTotalPrototypeQuantity("Water").Float(), Is.EqualTo(amount).Within(0.05f), "it didn't get into the victim");
                em.DeleteEntity(needle);
                em.DeleteEntity(victim);
            }

            var names = gland.Actions.Select(a => em.GetComponent<MetaDataComponent>(a).EntityName).ToList();
            Assert.That(names, shapeshifter ? Does.Contain("Bone needle") : Does.Contain("Bone needle (5u)"));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A slug understands everything, and other shapes what their own body knows (user, 2026-12-24).</summary>
    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public async Task ChangelingsStillUnderstandPeople(bool injector)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var languages = em.System<Content.Server.Language.LanguageSystem>();
            var body = em.SpawnEntity(injector ? "MobInstituteDirector" : "MobHuman", map.GridCoords);
            Mind(em, body);
            string[] knows = injector ? ["English", "InstituteTechnospeak"] : ["English"];
            if (injector)
                Inject(em, body);
            else
                em.System<SkinWalkerSystem>().Issue(body, em.EnsureComponent<SkinWalkerPredatorComponent>(body));

            // As a mouse.
            var mouse = system.BecomeCreature(body, "MobMouse")!.Value;
            foreach (var language in knows)
                Assert.That(languages.CanUnderstand(mouse, language), $"a mouse shape doesn't understand {language}");
            em.System<Content.Server.Polymorph.Systems.PolymorphSystem>().Revert((mouse, null));

            // As a slug: every language there is.
            var slug = injector
                ? system.Burst((body, em.GetComponent<ChangelingCellsComponent>(body)))
                : system.BurstShapeshifter((body, em.GetComponent<SkinWalkerPredatorComponent>(body)))!.Value;
            foreach (var language in server.ProtoMan.EnumeratePrototypes<Content.Shared.Language.LanguagePrototype>())
                Assert.That(languages.CanUnderstand(slug, language.ID), $"the slug doesn't understand {language.ID}");

            // In a borrowed body: their own languages, not everything.
            var corpse = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
            foreach (var language in knows)
                Assert.That(languages.CanUnderstand(corpse, language) && languages.CanSpeak(corpse, language), $"lost {language} in a borrowed body");
            Assert.That(languages.CanUnderstand(corpse, "InstituteTechnospeak"), Is.EqualTo(injector), "learned Technospeak from being a slug");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Advanced changelings can tell who else is one, in any shape. Nobody else can (user, 2026-12-24).</summary>
    [Test]
    [TestCase("Injector")]
    [TestCase("Evolved")]
    [TestCase("EvolvedBorrowed")]
    public async Task AdvancedOnesKnowOtherChangelings(string kind)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var advancedLine = Loc.GetString("changeling-sense-examine-advanced");
            var normalLine = Loc.GetString("changeling-sense-examine");
            EntityUid Human() => em.SpawnEntity("MobHuman", map.GridCoords);
            EntityUid Shifter()
            {
                var body = Human();
                em.System<SkinWalkerSystem>().Issue(body, em.EnsureComponent<SkinWalkerPredatorComponent>(body));
                Mind(em, body);
                return body;
            }
            EntityUid Borrow(EntityUid body)
            {
                var slug = system.BurstShapeshifter((body, em.GetComponent<SkinWalkerPredatorComponent>(body)))!.Value;
                var corpse = Human();
                em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
                system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
                return corpse;
            }
            string Look(EntityUid from, EntityUid at) =>
                em.System<Content.Shared.Examine.ExamineSystemShared>().GetExamineText(at, from).ToMarkup();
            int Lines(string text) => System.Text.RegularExpressions.Regex.Matches(text, "Your cells know what this is").Count;

            EntityUid user;
            if (kind == "Injector")
            {
                user = Human();
                Mind(em, user);
                Inject(em, user);
                Assert.That(em.GetComponent<ChangelingCellsComponent>(user).Actions, Does.ContainKey("Sense"));
            }
            else
            {
                user = Human();
                Mind(em, user);
                var predator = Evolved(em, user);
                Assert.That(predator.SenseAction, Is.Not.Null, "Evolution gives no button");
                if (kind == "EvolvedBorrowed")
                {
                    user = Borrow(user);
                    Assert.That(em.GetComponent<ChangelingCellsComponent>(user).Actions, Does.ContainKey("Sense"));
                }
            }

            var human = Human();
            var normal = Shifter();
            em.System<MetaDataSystem>().SetEntityName(normal, "Somebody Else"); // a worn face changes nothing
            var borrowed = Borrow(Shifter());
            var injected = Human();
            Mind(em, injected);
            var cells = Inject(em, injected);
            var other = Human();
            Mind(em, other);
            var mouse = system.BecomeCreature(Inject(em, other), "MobMouse")!.Value;
            var bursting = Shifter();
            var slug = system.BurstShapeshifter((bursting, em.GetComponent<SkinWalkerPredatorComponent>(bursting)))!.Value;

            var expected = new Dictionary<EntityUid, bool> { [normal] = false, [borrowed] = false, [slug] = false, [injected] = true, [mouse] = true };
            foreach (var (target, advanced) in expected)
            {
                var text = Look(user, target);
                Assert.That(Lines(text), Is.EqualTo(1), $"{em.ToPrettyString(target)}: {text}");
                Assert.That(system.CanSense(user, target, out var isAdvanced) && isAdvanced == advanced, $"wrong kind for {em.ToPrettyString(target)}");
                Assert.That(Lines(Look(human, target)), Is.Zero, "a human can tell");
                Assert.That(Lines(Look(normal, target)), Is.Zero, "a normal Shapeshifter can tell");
            }
            Assert.That(advancedLine, Is.Not.EqualTo(normalLine));
            Assert.That(Lines(Look(user, human)), Is.Zero, "called a human a changeling");
            Assert.That(Lines(Look(user, user)), Is.Zero, "they sense themselves");
            Assert.That(Lines(Look(mouse, normal)), Is.EqualTo(1), "it stops working as a creature");
            Assert.That(system.SenseNearby(user).ToDictionary(f => f.Target, f => f.Advanced), Is.EquivalentTo(expected));

            var press = new ChangelingSenseEvent { Performer = user };
            em.EventBus.RaiseLocalEvent(user, press);
            Assert.That(press.Handled, "the button does nothing");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Every kind of changeling can press Last Resort after they died, and get their own body back alive (user, 2026-12-24).</summary>
    [Test]
    [TestCase("Shapeshifter")]
    [TestCase("Borrowed")]
    [TestCase("Evolved")]
    [TestCase("Injector")]
    public async Task LastResortWorksAfterDeath(string kind)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid real = default, body = default, mind = default, corpse = default, slug = default;
        NetEntity button = default;

        await server.WaitAssertion(() =>
        {
            real = body = em.SpawnEntity("MobHuman", map.GridCoords);
            mind = Mind(em, body);
            em.System<SharedMindSystem>().SetUserId(mind, pair.Player!.UserId);
            Assert.That(pair.Player.AttachedEntity, Is.EqualTo(body), "the player isn't in the body");
            if (kind == "Injector")
                Inject(em, body);
            else if (kind == "Evolved")
                Evolved(em, body);
            else
                em.System<SkinWalkerSystem>().Issue(body, em.EnsureComponent<SkinWalkerPredatorComponent>(body));

            if (kind == "Borrowed")
            {
                var first = em.System<ChangelingCellsSystem>().BurstShapeshifter((body, em.GetComponent<SkinWalkerPredatorComponent>(body)))!.Value;
                body = em.SpawnEntity("MobHuman", map.GridCoords);
                em.System<MobStateSystem>().ChangeMobState(body, MobState.Dead);
                em.System<ChangelingCellsSystem>().TakeOver((first, em.GetComponent<ChangelingSlugComponent>(first)), body);
            }

            em.System<DamageableSystem>().TryChangeDamage(body, Hurt("Slash", 900), true, doPartDamage: false);
            Assert.That(em.System<MobStateSystem>().IsDead(body), "they aren't dead");
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(body));
            button = em.GetNetEntity(em.System<Content.Shared.Actions.SharedActionsSystem>().GetActions(body)
                .Single(a => em.GetComponent<MetaDataComponent>(a.Id).EntityPrototype?.ID == "ActionChangelingCellsLastResort").Id);
        });
        await pair.RunTicksSync(30);

        // Press it, wait, press it again to confirm.
        for (var press = 0; press < 2; press++)
        {
            await client.WaitAssertion(() =>
            {
                var action = client.EntMan.GetEntity(button);
                Assert.That(client.EntMan.TryGetComponent<Content.Shared.Actions.InstantActionComponent>(action, out var comp), "a dead player has no button");
                client.EntMan.System<Content.Client.Actions.ActionsSystem>().TriggerAction(action, comp!);
            });
            await pair.RunSeconds(1.5f);
        }

        await server.WaitAssertion(() =>
        {
            slug = em.GetComponent<MindComponent>(mind).OwnedEntity!.Value;
            Assert.That(em.HasComponent<ChangelingSlugComponent>(slug), "the button did nothing");
            Assert.That(em.System<MobStateSystem>().IsAlive(slug), "the slug is dead");
            corpse = em.SpawnEntity("MobHuman", em.GetComponent<TransformComponent>(slug).Coordinates);
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
        });
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            Assert.That(system.CanTakeOver(slug, corpse), "can't take a new body");
            system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(corpse));
            Assert.That(system.Restore((corpse, em.GetComponent<ChangelingCellsComponent>(corpse))), "can't restore their own body");
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(real), "not in their own body");
            Assert.That(em.System<MobStateSystem>().IsAlive(real), "their own body came back dead");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Everything that mixes at body heat without a machine mixes when the spit or the needle hits someone (user, 2026-12-24).
    /// Blood that is nearly full of chems still takes what fits.
    /// </summary>
    [Test]
    [TestCase("ChangelingPoisonSpit", 40f)]
    [TestCase("ChangelingBoneNeedle", 100f)]
    public async Task ShotsMixInWhoeverTheyHit(string prototype, float most)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
        await server.WaitAssertion(() =>
        {
            var solutions = em.System<Content.Server.Chemistry.Containers.EntitySystems.SolutionContainerSystem>();
            var glands = em.System<PoisonGlandSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            Inject(em, body);
            var gland = em.GetComponent<PoisonGlandComponent>(body);
            glands.SetDose((body, gland), PoisonGlandSystem.NeedleMost);
            var victim = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new System.Numerics.Vector2(2.5f, 0.5f)));
            Assert.That(solutions.TryGetSolution(victim, Content.Server.Body.Components.BloodstreamComponent.DefaultChemicalsSolutionName, out var chems, out var blood));
            var mixed = 0;
            Assert.Multiple(() =>
            {
                foreach (var reaction in protos.EnumeratePrototypes<Content.Shared.Chemistry.Reaction.ReactionPrototype>())
                {
                    var parts = reaction.Reactants.Sum(r => r.Value.Amount.Float());
                    if (reaction.MinimumTemperature > PoisonGlandSystem.BodyHeat || reaction.MaximumTemperature < PoisonGlandSystem.BodyHeat ||
                        reaction.MixingCategories != null || parts > most)
                        continue;

                    mixed++;
                    var times = System.MathF.Max(1f, System.MathF.Floor(most / parts));
                    foreach (var (reagent, reactant) in reaction.Reactants)
                        gland.Store.Add(new Content.Shared.Chemistry.Components.Solution(reagent, reactant.Amount * times));
                    Hit();
                    Assert.That(reaction.Reactants.Any(r => !r.Value.Catalyst && blood!.GetTotalPrototypeQuantity(r.Key) < r.Value.Amount * times),
                        $"{reaction.ID} didn't happen");
                    Assert.That(gland.Store.Liquid.Volume.Float(), Is.EqualTo(0f).Within(0.05f), $"{reaction.ID}: some stayed in the gland");
                    solutions.RemoveAllSolution(chems!.Value);
                    gland.Store.Liquid.RemoveAllSolution();
                }
            });
            Assert.That(mixed, Is.GreaterThan(200), "hardly any reactions were tested");

            // Room for only 10 more.
            solutions.TryAddSolution(chems!.Value, new Content.Shared.Chemistry.Components.Solution("Water", blood!.MaxVolume - 10));
            gland.Store.Add(new Content.Shared.Chemistry.Components.Solution("Nutriment", 40));
            Hit();
            Assert.That(blood.GetTotalPrototypeQuantity("Nutriment").Float(), Is.EqualTo(10f).Within(0.05f), "a nearly full victim took the wrong amount");

            void Hit()
            {
                var target = em.GetComponent<TransformComponent>(victim).Coordinates;
                if (prototype == "ChangelingPoisonSpit")
                    em.EventBus.RaiseLocalEvent(body, new ChangelingSpitEvent { Performer = body, Target = target });
                else
                    em.EventBus.RaiseLocalEvent(body, new ChangelingNeedleEvent { Performer = body, Target = target });
                var shots = em.EntityQueryEnumerator<GlandShotComponent>();
                Assert.That(shots.MoveNext(out var shot, out _), "nothing was shot");
                Assert.That(em.GetComponent<MetaDataComponent>(shot).EntityPrototype!.ID, Is.EqualTo(prototype));
                var hit = new Content.Shared.Projectiles.ProjectileHitEvent(Hurt("Poison", 1), victim, body);
                em.EventBus.RaiseLocalEvent(shot, ref hit);
                em.DeleteEntity(shot);
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>No reaction in the game may happen in the gland or in the shot: nobody blows up from what they put in (user, 2026-12-24).</summary>
    [Test]
    public async Task NothingReactsInTheGland()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
        await server.WaitAssertion(() =>
        {
            var solutions = em.System<Content.Server.Chemistry.Containers.EntitySystems.SolutionContainerSystem>();
            var glands = em.System<PoisonGlandSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            Inject(em, body);
            var gland = em.GetComponent<PoisonGlandComponent>(body);
            var target = new EntityCoordinates(map.Grid, new System.Numerics.Vector2(4.5f, 0.5f));
            var explosive = 0;
            Assert.Multiple(() =>
            {
                foreach (var reaction in protos.EnumeratePrototypes<Content.Shared.Chemistry.Reaction.ReactionPrototype>())
                {
                    if (reaction.Effects.Any(e => e is Content.Server.EntityEffects.Effects.ExplosionReactionEffect))
                        explosive++;

                    // Hot enough to react, poured in one ingredient at a time, so they only meet inside the gland.
                    foreach (var (reagent, _) in reaction.Reactants)
                    {
                        var beaker = em.SpawnEntity("Beaker", map.GridCoords);
                        Assert.That(solutions.TryGetSolution(beaker, "beaker", out var fill));
                        fill!.Value.Comp.Solution.CanReact = false;
                        solutions.TryAddSolution(fill.Value, new Content.Shared.Chemistry.Components.Solution(reagent, 10) { Temperature = System.MathF.Max(1000f, reaction.MinimumTemperature + 50f) });
                        Assert.That(glands.Pour((body, gland), beaker).Float(), Is.EqualTo(10f), $"{reagent} didn't go in");
                        em.DeleteEntity(beaker);
                    }
                    foreach (var (reagent, _) in reaction.Reactants)
                        Assert.That(gland.Store.Liquid.GetTotalPrototypeQuantity(reagent).Float(), Is.EqualTo(10f), $"{reaction.ID} happened in the gland");
                    Assert.That(gland.Store.Liquid.Temperature, Is.EqualTo(PoisonGlandSystem.BodyHeat).Within(0.1f), $"{reaction.ID}: the gland got hot");

                    var shot = new ChangelingSpitEvent { Performer = body, Target = target };
                    em.EventBus.RaiseLocalEvent(body, shot);
                    Assert.That(shot.Handled, $"{reaction.ID}: the spit didn't fire");
                    var projectiles = em.EntityQueryEnumerator<Content.Shared.Projectiles.ProjectileComponent>();
                    var spat = new List<EntityUid>();
                    while (projectiles.MoveNext(out var uid, out _))
                        spat.Add(uid);
                    Assert.That(spat, Has.Count.EqualTo(1));
                    Assert.That(solutions.TryGetSolution(spat[0], "gland", out _, out var inside));
                    foreach (var (reagent, _) in reaction.Reactants)
                        Assert.That(inside!.GetTotalPrototypeQuantity(reagent).Float(), Is.GreaterThan(0f), $"{reaction.ID} happened in the shot");
                    em.DeleteEntity(spat[0]);
                    gland.Store.Liquid.RemoveAllSolution();
                }
            });
            Assert.That(explosive, Is.GreaterThan(0), "no explosive reactions were tested");
            Assert.That(em.GetComponent<DamageableComponent>(body).TotalDamage.Float(), Is.EqualTo(0f), "something hurt them");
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
            // The quiet one, from the real button of each.
            foreach (var (user, button) in new[] { (injected, cells.Comp.Actions["QuietDraw"]), (shifter, predator.QuietDrawAction!.Value) })
            {
                var asleep = em.SpawnEntity("MobHuman", map.GridCoords);
                var quiet = (ChangelingDrawDnaEvent) em.GetComponent<Content.Shared.Actions.EntityTargetActionComponent>(button).Event!;
                Assert.That(quiet.Quiet, "the quiet straw isn't quiet");
                (quiet.Handled, quiet.Performer, quiet.Target) = (false, user, asleep);
                em.EventBus.RaiseLocalEvent(user, (object) quiet, true);
                Assert.That(quiet.Handled, "the quiet straw did nothing");
                Assert.That(em.GetComponent<DamageableComponent>(asleep).TotalDamage.Float(), Is.Zero, "the quiet straw hurts");
                Assert.That(system.Draw(user, asleep), Is.Zero, "both straws work on the same victim");
            }
            foreach (var shop in new[] { cells.Comp.Implant!.Value, predator.Organ!.Value })
            {
                var balance = em.GetComponent<StoreComponent>(shop).Balance;
                Assert.That(balance["SkinWalkerDNA"].Int(), Is.EqualTo(10), "wrong amount of DNA from the quiet straw");
                balance["SkinWalkerDNA"] = 0;
            }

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
                // Any living mob will do: nobody has to be playing it, and it doesn't need a brain of its own.
                foreach (var mob in new[] { "MobMouse", "MobHuman", "MobMonkey" })
                    Assert.That(system.Draw(user, em.SpawnEntity(mob, map.GridCoords)), Is.EqualTo(10), $"nothing from a {mob}");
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
            // It has to be able to get away, also while invisible (user, 2026-12-24).
            var speed = em.GetComponent<Content.Shared.Movement.Components.MovementSpeedModifierComponent>(slug);
            Assert.That((speed.CurrentWalkSpeed, speed.CurrentSprintSpeed), Is.EqualTo((4f, 6.5f)), "the slug is slower than it should be");
            Assert.That(em.GetComponent<Content.Shared.Weapons.Melee.MeleeWeaponComponent>(slug).Damage.GetTotal().Float(), Is.EqualTo(10f), "wrong bite damage");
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
                Assert.That(protos.Index<Robust.Shared.Prototypes.EntityPrototype>(id).TryGetComponent(out Robust.Shared.Physics.FixturesComponent comp, factory), id);
                return comp;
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

    /// <summary>
    /// 20u kills injector users and evolved Shapeshifters in every body and shape, and changing afterwards doesn't help.
    /// Only a Director survives it (user, 2026-12-24).
    /// </summary>
    [Test]
    [TestCase("MobHuman", false)]
    [TestCase("MobHuman", true)]
    [TestCase("MobInstituteDirector", false)]
    public async Task StrainKillsChangelingsInEveryBody(string race, bool evolved)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var director = race == "MobInstituteDirector";
        var minds = new List<(string What, EntityUid Mind)>();
        EntityUid lateCreature = default, lateSlug = default;

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var strain = em.System<FEVStrainSystem>();
            EntityUid Changeling(string what)
            {
                var uid = em.SpawnEntity(race, map.GridCoords);
                minds.Add((what, Mind(em, uid)));
                if (evolved)
                    Evolved(em, uid);
                else
                    Inject(em, uid);
                return uid;
            }

            EntityUid Slug(EntityUid uid) => evolved
                ? system.BurstShapeshifter((uid, em.GetComponent<SkinWalkerPredatorComponent>(uid)))!.Value
                : system.Burst((uid, em.GetComponent<ChangelingCellsComponent>(uid)));

            EntityUid Corpse(EntityUid slug)
            {
                var corpse = em.SpawnEntity("MobHuman", map.GridCoords);
                em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
                system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
                return corpse;
            }

            // Dosed in every shape.
            var dosed = new List<EntityUid>
            {
                Changeling("own body"),
                system.BecomeCreature(Changeling("creature"), "MobMouse")!.Value,
                Slug(Changeling("slug")),
                Corpse(Slug(Changeling("borrowed body"))),
            };
            // Dosed first, and then they try to get away from it.
            lateCreature = Changeling("changed into a creature afterwards");
            lateSlug = Changeling("became a slug afterwards");
            dosed.Add(lateCreature);
            dosed.Add(lateSlug);
            foreach (var uid in dosed)
            {
                strain.Exposure(uid, FEVStrain.Shapeshifter, 20);
                Assert.That(em.HasComponent<DrugHighComponent>(uid), Is.EqualTo(!director), $"tripping is wrong for {em.ToPrettyString(uid)}");
            }
            system.BecomeCreature(lateCreature, "MobMouse");
            Slug(lateSlug);
        });
        await pair.RunSeconds(33);
        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var (what, mind) in minds)
                {
                    var now = em.GetComponent<MindComponent>(mind).OwnedEntity;
                    Assert.That(now, Is.Not.Null, what);
                    Assert.That(em.System<MobStateSystem>().IsDead(now!.Value), Is.EqualTo(!director), $"{what}: {em.ToPrettyString(now.Value)}");
                    if (director)
                        continue;
                    em.EventBus.RaiseLocalEvent(now.Value, new ChangelingLastResortEvent { Performer = now.Value });
                    Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(now), $"{what}: got out of a real death");
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A full dose in the blood counts at once, so nobody can outrun it by changing right away (user, 2026-12-24).</summary>
    [Test]
    public async Task ChangingRightAfterTheNeedleDoesNotHelp()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid mind = default, slug = default;
        await server.WaitAssertion(() =>
        {
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            mind = Mind(em, body);
            var cells = Inject(em, body);
            Assert.That(em.System<BloodstreamSystem>().TryAddToChemicals(body,
                new Content.Shared.Chemistry.Components.Solution("FEVShapeshifterStrain", 20)), "couldn't inject it");
            slug = em.System<ChangelingCellsSystem>().Burst(cells);
        });
        await pair.RunSeconds(33);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<MindComponent>(mind).OwnedEntity, Is.EqualTo(slug));
            Assert.That(em.System<MobStateSystem>().IsDead(slug), "a slug outran the strain");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A Shapeshifter with everything Evolution changes, bought in their own shop.</summary>
    private static SkinWalkerPredatorComponent Evolved(IEntityManager em, EntityUid body)
    {
        var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(body);
        em.System<SkinWalkerSystem>().Issue(body, predator);
        em.GetComponent<StoreComponent>(predator.Organ!.Value).Balance["SkinWalkerDNA"] = 1000;
        Purchase(em, body, predator.Organ.Value, "SkinWalkerBuyEvolution");
        Assert.That(predator.Evolved, "Evolution can't be bought");
        return predator;
    }

    private static void Purchase(IEntityManager em, EntityUid body, EntityUid shop, string listing) =>
        em.EventBus.RaiseLocalEvent(shop, new Content.Shared.Store.StoreBuyListingMessage(listing) { Actor = body });

    /// <summary>1000 DNA makes a normal Shapeshifter an advanced one, who keeps what they bought and loses the weaknesses (user, 2026-12-24).</summary>
    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public async Task EvolutionMakesThemAdvanced(bool borrowed)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid real = default, body = default, cloak = default;
        SkinWalkerPredatorComponent predator = default!;
        float normalHunger = 0;

        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var damage = em.System<DamageableSystem>();
            real = body = em.SpawnEntity("MobHuman", map.GridCoords);
            Mind(em, body);
            normalHunger = em.GetComponent<HungerComponent>(real).BaseDecayRate;
            predator = em.EnsureComponent<SkinWalkerPredatorComponent>(body);
            em.System<SkinWalkerSystem>().Issue(body, predator);
            var shop = predator.Organ!.Value;
            em.GetComponent<StoreComponent>(shop).Balance["SkinWalkerDNA"] = 5000;
            foreach (var id in new[] { "SkinWalkerBuyArmor", "SkinWalkerBuyChameleon", "SkinWalkerBuyRegrow", "SkinWalkerBuyRegeneration" })
                Purchase(em, body, shop, id);

            if (borrowed)
            {
                var slug = system.BurstShapeshifter((body, predator))!.Value;
                body = em.SpawnEntity("MobHuman", map.GridCoords);
                em.System<MobStateSystem>().ChangeMobState(body, MobState.Dead);
                system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), body);
                shop = em.GetComponent<ChangelingCellsComponent>(body).Implant!.Value;
            }

            var balance = em.GetComponent<StoreComponent>(shop).Balance;
            balance["SkinWalkerDNA"] = 999;
            Purchase(em, body, shop, "SkinWalkerBuyEvolution");
            Assert.That(predator.Evolved, Is.False, "evolved for less than 1000 DNA");
            balance["SkinWalkerDNA"] = 2100;
            Purchase(em, body, shop, "SkinWalkerBuyEvolution");
            Assert.That(predator.Evolved, "didn't evolve");
            Assert.That(balance["SkinWalkerDNA"].Int(), Is.EqualTo(1100), "wrong price");
            Purchase(em, body, shop, "SkinWalkerBuyEvolution");
            Assert.That(balance["SkinWalkerDNA"].Int(), Is.EqualTo(1100), "evolved twice");

            Assert.That(predator.Armored && predator.RegrowAction != null && predator.ChameleonAction != null, "lost what they had bought");
            Assert.That(system.IsAdvanced(body) && system.IsAdvanced(real));
            Assert.That(em.HasComponent<Content.Server._ReclamationProject.Cryptids.CryptidQuarryComponent>(body), Is.False, "Hunter weapons still hurt more");
            Assert.That(em.GetComponent<HungerComponent>(real).BaseDecayRate, Is.EqualTo(normalHunger).Within(0.000001f), "still hungry twice as fast");

            // What is left costs a quarter.
            Purchase(em, body, shop, "SkinWalkerBuyDeer");
            Assert.That(balance["SkinWalkerDNA"].Int(), Is.EqualTo(1000), "the deer didn't cost a quarter of 400");

            // The injector's gland.
            damage.TryChangeDamage(body, Hurt("Poison", 500), true);
            Assert.That(em.GetComponent<DamageableComponent>(body).Damage.DamageDict.GetValueOrDefault("Poison").Float(), Is.Zero, "poison still hurts");
            Assert.That(em.GetComponent<PoisonGlandComponent>(body).Store.Size, Is.EqualTo(PoisonGlandSystem.InjectorSize));

            // The Hunter's pill does nothing.
            em.System<Content.Server._ReclamationProject.Cryptids.HunterElixirSystem>().Begin(body, false, 99);
            Assert.That(em.System<MobStateSystem>().IsAlive(body), "the elixir killed them");

            damage.TryChangeDamage(body, Hurt("Slash", 30), true, doPartDamage: false);
            cloak = borrowed ? em.GetComponent<ChangelingCellsComponent>(body).Actions["Chameleon"] : predator.ChameleonAction!.Value;
            em.EventBus.RaiseLocalEvent(cloak, new ChameleonInvisibilityActionEvent { Performer = body });
            Assert.That(em.HasComponent<Content.Shared.Stealth.Components.StealthComponent>(body), "didn't go invisible");
        });
        var before = 0f;
        await pair.RunTicksSync(5);
        await server.WaitPost(() => before = em.GetComponent<DamageableComponent>(body).TotalDamage.Float());
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            var now = em.GetComponent<DamageableComponent>(body);
            Assert.That(now.Damage.DamageDict.GetValueOrDefault("Cellular").Float(), Is.Zero, "invisibility still hurts");
            Assert.That(before - now.TotalDamage.Float(), Is.InRange(8f, 13f), "doesn't heal 2 a second");
            FreeCloak(em, cloak, body);
            if (!borrowed)
            {
                Assert.That(em.GetComponent<HungerComponent>(body).BaseDecayRate, Is.EqualTo(normalHunger).Within(0.000001f), "invisibility changed their hunger");
                return;
            }
            Assert.That(em.System<ChangelingCellsSystem>().Restore((body, em.GetComponent<ChangelingCellsComponent>(body))), "can't get back to their own body");
            Assert.That(predator.Evolved && em.System<ChangelingCellsSystem>().IsAdvanced(real), "their own body isn't evolved");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Turning it off starts no recharge.</summary>
    private static void FreeCloak(IEntityManager em, EntityUid cloak, EntityUid body)
    {
        em.EventBus.RaiseLocalEvent(cloak, new ChameleonInvisibilityActionEvent { Performer = body });
        Assert.That(em.HasComponent<Content.Shared.Stealth.Components.StealthComponent>(body), Is.False, "still invisible");
        Assert.That(em.System<Content.Shared.Actions.SharedActionsSystem>().TryGetActionData(cloak, out var data));
        var now = IoCManager.Resolve<Robust.Shared.Timing.IGameTiming>().CurTime;
        Assert.That((data!.Cooldown?.End ?? now) - now, Is.LessThan(TimeSpan.FromSeconds(3)), "invisibility has to recharge");
    }

    /// <summary>The Chameleon mutation costs an injector user nothing, and everybody else what it always did (user, 2026-12-24).</summary>
    [Test]
    public async Task InvisibilityIsFreeForInjectorUsers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid advanced = default, normal = default;
        EntityUid Cloak(EntityUid user) => em.EntityQuery<ChameleonInvisibilityActionComponent>().Single(c => c.Target == user).Owner;

        await server.WaitAssertion(() =>
        {
            var mutations = em.System<MutationSystem>();
            advanced = em.SpawnEntity("MobHuman", map.GridCoords);
            normal = em.SpawnEntity("MobHuman", map.GridCoords);
            Inject(em, advanced);
            foreach (var uid in new[] { advanced, normal })
            {
                mutations.EnsureMutatable(uid);
                mutations.AddMutation(uid, "MutationChameleon", automatic: true);
            }
            foreach (var action in em.EntityQuery<ChameleonInvisibilityActionComponent>().Where(c => !c.DirectGrant).ToArray())
                em.EventBus.RaiseLocalEvent(action.Owner, new ChameleonInvisibilityActionEvent());
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<PoisonGlandComponent>(advanced).Store.Poison, Is.Zero, "invisibility still poisons them");
            Assert.That(em.GetComponent<DamageableComponent>(advanced).TotalDamage.Float(), Is.Zero);
            Assert.That(em.GetComponent<DamageableComponent>(normal).Damage.DamageDict["Poison"].Float(), Is.Positive, "it became free for everybody");
            FreeCloak(em, Cloak(advanced), advanced);
            var cloak = Cloak(normal);
            em.EventBus.RaiseLocalEvent(cloak, new ChameleonInvisibilityActionEvent());
            em.System<Content.Shared.Actions.SharedActionsSystem>().TryGetActionData(cloak, out var data);
            Assert.That(data!.Cooldown, Is.Not.Null, "a normal person's invisibility doesn't recharge");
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

            // A Hunter elixir is final.
            em.System<Content.Server._ReclamationProject.Cryptids.HunterElixirSystem>().Begin(body, true, 99);
            Assert.That(mobs.IsDead(body));
            Assert.That(system.BurstShapeshifter((body, predator)), Is.Null, "got out of a Hunter elixir");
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
    public async Task StrainKillsOnlyChangelings()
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
            Assert.That(em.HasComponent<DrugHighComponent>(injected), "the injector user isn't tripping");
            foreach (var uid in new[] { half, human })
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
            Assert.That(mobs.IsDead(injected), "20u didn't kill the injector user");
            foreach (var uid in new[] { half, human })
                Assert.That(mobs.IsAlive(uid), "it killed somebody else");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InjectorGetsTheOlderStingsToo()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var chems = em.System<Content.Server.Chemistry.Containers.EntitySystems.SolutionContainerSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            var cells = Inject(em, body);
            var implant = cells.Comp.Implant!.Value;
            var shop = em.GetComponent<StoreComponent>(implant);
            var victim = em.SpawnEntity("MobHuman", map.GridCoords);

            // Nothing happens before it is bought.
            em.EventBus.RaiseLocalEvent(body, new SkinWalkerStingEvent { Performer = body, Target = victim });
            Assert.That(InBlood("Nocturine"), Is.Zero, "stung without buying it");

            shop.Balance["SkinWalkerDNA"] = 225;
            foreach (var ability in new[] { "Sedate", "Blind", "Poison" })
                em.EventBus.RaiseLocalEvent(implant, new Content.Shared.Store.StoreBuyListingMessage("ChangelingCellsBuy" + ability) { Actor = body });
            Assert.That(shop.Balance["SkinWalkerDNA"].Int(), Is.Zero, "wrong prices");
            Assert.That(em.GetComponent<ChangelingAdaptationsComponent>(body).Actions.Keys, Is.EquivalentTo(new[] { "Sedate", "Blind", "Poison" }));

            var sedate = new SkinWalkerStingEvent { Performer = body, Target = victim };
            em.EventBus.RaiseLocalEvent(body, sedate);
            Assert.That(sedate.Handled, "the sting did nothing");
            Assert.That(InBlood("Nocturine"), Is.EqualTo(20f).Within(0.01f));
            Assert.That(InBlood("ChloralHydrate"), Is.EqualTo(5f).Within(0.01f));

            em.EventBus.RaiseLocalEvent(body, new SkinWalkerPoisonStingEvent { Performer = body, Target = victim });
            Assert.That(InBlood("NightstalkerVenom"), Is.EqualTo(5f).Within(0.01f));
            em.EventBus.RaiseLocalEvent(body, new SkinWalkerBlindingStingEvent { Performer = body, Target = victim });
            Assert.That(em.HasComponent<StingBlindnessComponent>(victim), "not blinded");

            float InBlood(string reagent) => chems.TryGetSolution(victim, "chemicals", out _, out var blood)
                ? blood.GetTotalPrototypeQuantity(reagent).Float()
                : 0f;
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>200 DNA each, and only for advanced ones (user, 2026-12-24).</summary>
    [Test]
    [TestCase("injector")]
    [TestCase("evolved")]
    [TestCase("borrowed")]
    public async Task BloodSlashAndBoneBreakAreForAdvancedOnes(string kind)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            Mind(em, body);
            EntityUid shop;
            if (kind == "injector")
                shop = Inject(em, body).Comp.Implant!.Value;
            else
            {
                var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(body);
                em.System<SkinWalkerSystem>().Issue(body, predator);
                shop = predator.Organ!.Value;
                if (kind == "borrowed")
                {
                    var slug = system.BurstShapeshifter((body, predator))!.Value;
                    body = em.SpawnEntity("MobHuman", map.GridCoords);
                    em.System<MobStateSystem>().ChangeMobState(body, MobState.Dead);
                    system.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), body);
                    shop = em.GetComponent<ChangelingCellsComponent>(body).Implant!.Value;
                }
                Set(1400);
                Buy();
                Assert.That(Dna(), Is.EqualTo(1400), "a normal Shapeshifter bought them");
                Purchase(em, body, shop, "SkinWalkerBuyEvolution");
            }
            Set(399);
            Buy();
            Assert.That(Dna(), Is.EqualTo(199), "one of them doesn't cost 200");
            Set(200);
            Buy();
            Buy();
            Assert.That(Dna(), Is.Zero, "the other one doesn't cost 200");

            var actions = em.GetComponent<ChangelingAdaptationsComponent>(body).Actions;
            Assert.That(actions.Keys, Is.SupersetOf(new[] { "Rend", "Shatter" }));
            var bodies = em.System<Content.Server.Body.Systems.BodySystem>();
            var victim = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<Content.Shared.Inventory.InventorySystem>().SpawnItemInSlot(victim, "outerClothing", "ClothingOuterArmorBasic", true, true);
            em.EnsureComponent<Content.Shared._Shitmed.Targeting.TargetingComponent>(body).Target = Content.Shared._Shitmed.Targeting.TargetBodyPart.LeftArm;
            var limbs = Limbs();
            Use("Rend");
            Assert.That(em.GetComponent<DamageableComponent>(victim).Damage.DamageDict["Slash"].Float(), Is.EqualTo(50f).Within(0.1f), "armor stopped some of it");
            Assert.That(em.GetComponent<Content.Server.Body.Components.BloodstreamComponent>(victim).BleedAmount, Is.GreaterThan(0f), "not bleeding");
            Assert.That(Limbs(), Is.EqualTo(limbs), "one cut took a limb off");
            Use("Rend");
            Assert.That(Limbs(), Is.LessThan(limbs), "the second cut didn't take the arm off");

            em.GetComponent<Content.Shared._Shitmed.Targeting.TargetingComponent>(body).Target = Content.Shared._Shitmed.Targeting.TargetBodyPart.LeftLeg;
            Use("Shatter");
            Assert.That(bodies.GetBodyChildren(victim).Count(part => em.HasComponent<Content.Shared._ReclamationProject.Medical.FractureComponent>(part.Id)), Is.EqualTo(1), "no broken bone");

            int Limbs() => bodies.GetBodyChildren(victim).Count();
            int Dna() => em.GetComponent<StoreComponent>(shop).Balance["SkinWalkerDNA"].Int();
            void Set(int amount) => em.GetComponent<StoreComponent>(shop).Balance["SkinWalkerDNA"] = amount;
            void Buy()
            {
                Purchase(em, body, shop, "ChangelingCellsBuyRend");
                Purchase(em, body, shop, "ChangelingCellsBuyShatter");
            }
            void Use(string ability)
            {
                var action = em.GetComponent<Content.Shared.Actions.EntityTargetActionComponent>(actions[ability]);
                var use = (Content.Shared._ReclamationProject.Magic.MagicTouchSpellEvent) action.Event!;
                (use.Handled, use.Performer, use.Target, use.Action) = (false, body, victim, actions[ability]);
                em.EventBus.RaiseLocalEvent(body, (object) use, true);
                Assert.That(use.Handled, $"{ability} did nothing");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>An admin's DNA injector works on every kind of changeling in every shape, and on nobody else (user, 2026-12-24).</summary>
    [Test]
    public async Task AdminInjectorAddsDna()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var system = em.System<ChangelingCellsSystem>();
            var tool = em.SpawnEntity("ChangelingDnaInjectorAdmin", map.GridCoords);
            var admin = em.SpawnEntity("MobHuman", map.GridCoords);
            Jab(admin);
            Assert.That(em.HasComponent<ChangelingCellsComponent>(admin), Is.False);

            // An injector user: by hand, as a creature, and as a slug.
            var cells = Inject(em, em.SpawnEntity("MobHuman", map.GridCoords));
            Mind(em, cells);
            em.EventBus.RaiseLocalEvent(tool, new Content.Shared.Interaction.Events.UseInHandEvent(cells));
            Assert.That(Dna(cells.Comp.Implant!.Value), Is.EqualTo(1000));
            Jab(cells);
            var form = system.BecomeCreature(cells, "MobMouse")!.Value;
            Jab(form);
            Assert.That(Dna(cells.Comp.Implant!.Value), Is.EqualTo(3000), "it didn't work as a creature");
            var state = new ChangelingState();
            var slug = em.SpawnEntity(ChangelingCellsSystem.Slug, map.GridCoords);
            em.GetComponent<ChangelingSlugComponent>(slug).State = state;
            Jab(slug);
            Assert.That(state.Dna.Int(), Is.EqualTo(1000), "it didn't work as a slug");

            // A normal Shapeshifter.
            var shifter = em.SpawnEntity("MobHuman", map.GridCoords);
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(shifter);
            em.System<SkinWalkerSystem>().Issue(shifter, predator);
            var before = Dna(predator.Organ!.Value);
            Jab(shifter);
            Assert.That(Dna(predator.Organ.Value) - before, Is.EqualTo(1000));
            Assert.That(em.Deleted(tool), Is.False, "it ran out");

            int Dna(EntityUid shop) => em.GetComponent<StoreComponent>(shop).Balance.GetValueOrDefault("SkinWalkerDNA").Int();
            void Jab(EntityUid target) => em.EventBus.RaiseLocalEvent(tool,
                new Content.Shared.Interaction.AfterInteractEvent(admin, tool, target, map.GridCoords, true));
        });
        await pair.CleanReturnAsync();
    }
}
