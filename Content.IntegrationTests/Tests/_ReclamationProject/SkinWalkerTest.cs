using System;
using System.Linq;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Store.Systems;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Chemistry.Hypospray.Events;
using Content.Shared.Clumsy;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Projectiles;
using Content.Shared.Damage;
using Content.Shared.Medical;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class SkinWalkerTest
{
    [Test]
    public async Task CommanderFollowersHealWithoutFoodOrWater()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var followers = new EntityUid[4];
        await pair.Server.WaitAssertion(() =>
        {
            followers[0] = em.SpawnEntity("AntAgonizerFireAnt", map.GridCoords);
            followers[1] = em.SpawnEntity("ToyAssaultron", map.GridCoords);
            followers[2] = em.SpawnEntity("CommanderFireAntGunner", map.GridCoords);
            followers[3] = em.SpawnEntity("CommanderSentryBot", map.GridCoords);
            foreach (var uid in followers.Skip(2))
            {
                Assert.That(em.GetComponent<Content.Server.RatKing.AntAgonizerAntComponent>(uid).RangedDistance,
                    Is.GreaterThan(0f));
                Assert.That(em.HasComponent<Content.Shared.Weapons.Ranged.Components.GunComponent>(uid), Is.True);
                var ammo = em.GetComponent<Content.Shared.Weapons.Ranged.Components.BasicEntityAmmoProviderComponent>(uid);
                Assert.That(ammo.Capacity, Is.Null);
                Assert.That(ammo.Count, Is.Null);
                Assert.That(ammo.Proto.Id, Is.EqualTo(uid == followers[2] ? "BulletFlame" : "BulletLaser"));
            }

            foreach (var id in new[] { "AntPheromones", "MechanistNeuralProcessor" })
            {
                var item = em.SpawnEntity(id, map.GridCoords);
                Assert.That(em.GetComponent<Content.Shared.Stacks.StackComponent>(item).Count, Is.EqualTo(1));
            }
            foreach (var uid in followers)
            {
                em.System<DamageableSystem>().TryChangeDamage(uid,
                    new DamageSpecifier { DamageDict = { ["Slash"] = 10 } },
                    ignoreResistances: true, doPartDamage: false);
                Assert.That(em.GetComponent<DamageableComponent>(uid).Damage.DamageDict["Slash"].Int(), Is.EqualTo(10));
            }
        });
        await pair.RunSeconds(6);
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var uid in followers)
            {
                Assert.That(em.HasComponent<Content.Shared.Nutrition.Components.HungerComponent>(uid), Is.False);
                Assert.That(em.HasComponent<Content.Shared.Nutrition.Components.ThirstComponent>(uid), Is.False);
                Assert.That(em.GetComponent<DamageableComponent>(uid).Damage.DamageDict["Slash"].Int(), Is.LessThan(10));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void CommanderRollRequiresDistinctVolunteers()
    {
        Assert.That(SkinWalkerSystem.CommanderPairs<int>([1], [1]), Is.Empty);
        Assert.That(SkinWalkerSystem.CommanderPairs<int>([1], []), Is.Empty);
        Assert.That(SkinWalkerSystem.CommanderPairs<int>([1, 2], [1]), Is.EqualTo(new[] { (2, 1) }));
        Assert.That(SkinWalkerSystem.CommanderPairs<int>([1, 2], [1, 2]),
            Is.EquivalentTo(new[] { (1, 2), (2, 1) }));
    }

    [TestCase("Mechanist")]
    [TestCase("AntAgonizer")]
    public async Task CommanderTraitsDoNotStackOrChangeJobStats(string jobId)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var uid = em.SpawnEntity("MobHuman", map.GridCoords);
            var special = em.System<Content.Shared._Misfits.Special.SharedSpecialSystem>();
            var stats = em.EnsureComponent<Content.Shared._Misfits.Special.Components.SpecialComponent>(uid);
            var traits = em.System<Content.Server.Traits.TraitSystem>();
            var trauma = em.System<Content.Server._ReclamationProject.Medical.TraumaSystem>();
            var proto = pair.Server.ResolveDependency<IPrototypeManager>();
            traits.AddTrait(uid, proto.Index<Content.Shared.Traits.TraitPrototype>("N14UnnaturalReg"));
            var normal = em.GetComponent<PassiveDamageComponent>(uid).Damage;
            var recovery = trauma.RecoveryPerMinute(uid);
            var original = (stats.BaseStrength, stats.BaseEndurance, stats.BaseIntelligence);
            for (var i = 0; i < 2; i++)
            {
                traits.ApplyCommanderTraits(uid, jobId);
                Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Cyberware.CyberneticistComponent>(uid),
                    Is.EqualTo(jobId == "Mechanist"));
                Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Medieval.BlacksmithComponent>(uid),
                    Is.EqualTo(jobId == "AntAgonizer"));
                var boosted = em.GetComponent<PassiveDamageComponent>(uid);
                foreach (var (type, amount) in normal.DamageDict)
                    Assert.That(boosted.Damage.DamageDict[type], Is.EqualTo(amount * 2f));
                Assert.That(trauma.RecoveryPerMinute(uid), Is.EqualTo(recovery * 2f));
                Assert.That((stats.BaseStrength, stats.BaseEndurance, stats.BaseIntelligence), Is.EqualTo(original));
            }

            special.ApplyRolledCommanderStats(uid);
            Assert.That((stats.BaseStrength, stats.BasePerception, stats.BaseEndurance, stats.BaseCharisma,
                stats.BaseIntelligence, stats.BaseAgility, stats.BaseLuck), Is.EqualTo((10, 5, 10, 5, 10, 5, 5)));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AntAgonizerHasSeparateJobAndAntagWithArmedFireAnts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var proto = pair.Server.ResolveDependency<IPrototypeManager>();
            var em = pair.Server.ResolveDependency<IEntityManager>();
            Assert.That(proto.Index<JobPrototype>("AntAgonizer").Whitelisted, Is.True);
            Assert.That(proto.Index<AntagPrototype>("AntAgonizer").SetPreference, Is.True);
            var gear = proto.Index<StartingGearPrototype>("AntAgonizerGear");
            Assert.That(gear.Inhand.Select(item => item.Id), Is.EquivalentTo(new[] { "N14WeaponThermospear", "AntAgonizerShield" }));
            Assert.That(proto.Index<JobPrototype>("Mechanist").Whitelisted, Is.True);
            Assert.That(proto.Index<AntagPrototype>("Mechanist").SetPreference, Is.True);
            var kit = proto.Index<StartingGearPrototype>("MechanistGear");
            Assert.That(kit.Inhand.Select(item => item.Id), Is.EquivalentTo(new[] { "N14WeaponLaserGatling", "N14ShieldMetalLight" }));
            Assert.That(kit.Equipment["pocket1"].Id, Is.EqualTo("N14FusionCore"));
            Assert.That(kit.Equipment.ContainsKey("pocket2"), Is.False);
            Assert.That(kit.Equipment["belt"].Id, Is.EqualTo("MechanistRecharger"));
            var pack = em.SpawnEntity("MechanistRecharger", map.GridCoords);
            Assert.That(em.GetComponent<Content.Server.Power.Components.ChargerComponent>(pack).Portable, Is.True);
            var toy = em.SpawnEntity("ToyAssaultron", map.GridCoords);
            Assert.That(em.HasComponent<Content.Server.RatKing.AntAgonizerAntComponent>(toy), Is.True);
            var ant = em.SpawnEntity("AntAgonizerFireAnt", map.GridCoords);
            var fire = em.System<Content.Shared.Clothing.EntitySystems.FireProtectionSystem>();
            Assert.That(fire.GetProtection(ant).Multiplier, Is.Zero);
            Assert.That(fire.GetProtection(toy).Multiplier, Is.GreaterThan(0f));
            Assert.That(em.HasComponent<Content.Server.RatKing.AntAgonizerAntComponent>(ant), Is.True);
            Assert.That(em.HasComponent<Content.Shared.Weapons.Melee.MeleeWeaponComponent>(ant), Is.True);
            Assert.That(em.HasComponent<Content.Shared.CombatMode.CombatModeComponent>(ant), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true, true, false, false, "AntAgonizer", "Human", false)]
    [TestCase(true, true, false, false, "Mechanist", "Human", false)]
    [TestCase(true, true, false, false, "Wastelander", "Human", true)]
    [TestCase(false, true, false, false, "Wastelander", "Human", false)]
    [TestCase(true, false, false, false, "Wastelander", "Human", false)]
    [TestCase(true, true, true, false, "Wastelander", "Human", false)]
    [TestCase(true, true, false, true, "Wastelander", "Human", false)]
    [TestCase(true, true, false, false, "CryptidHunter", "Human", false)]
    [TestCase(true, true, false, false, "Wastelander", "Hunter", false)]
    [TestCase(true, true, false, false, "SkinWalker", "Human", false)]
    public void RoundStartEligibility(bool optedIn, bool allowed, bool banned, bool lateJoin,
        string job, string species, bool expected)
    {
        Assert.That(SkinWalkerSystem.CanRoll(optedIn, allowed, banned, lateJoin, job, species), Is.EqualTo(expected));
    }

    [TestCase(107999, false)]
    [TestCase(108000, true)]
    [TestCase(108001, true)]
    public void PlaytimeRollEligibility(int seconds, bool expected)
    {
        var time = TimeSpan.FromSeconds(seconds);
        Assert.That(SkinWalkerSystem.CanRoll(true, false, false, false, "Wastelander", "Human", time), Is.EqualTo(expected));
        Assert.That(SkinWalkerSystem.CanRoll(false, false, false, false, "Wastelander", "Human", time), Is.False);
        Assert.That(SkinWalkerSystem.CanRoll(true, false, true, false, "Wastelander", "Human", time), Is.False);
        Assert.That(SkinWalkerSystem.CanRoll(true, false, false, true, "Wastelander", "Human", time), Is.False);
        Assert.That(SkinWalkerSystem.CanRoll(true, false, false, false, "CryptidHunter", "Human", time), Is.False);
    }

    [Test]
    public async Task ShapeshifterBlocksGunsButKeepsBowsAndMedicalTools()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var user = Spawn("MobHuman");
            var patient = Spawn("MobHuman");
            var pistol = Spawn("WeaponPistolViper");

            bool Blocked(EntityUid weapon)
            {
                var attempt = new ShotAttemptedEvent
                {
                    User = user,
                    Used = (weapon, em.GetComponent<GunComponent>(weapon)),
                };
                em.EventBus.RaiseLocalEvent(user, ref attempt);
                return attempt.Cancelled;
            }

            Assert.That(Blocked(pistol), Is.False);
            em.System<SkinWalkerSystem>().Issue(user, em.EnsureComponent<SkinWalkerPredatorComponent>(user));
            Assert.That(em.HasComponent<ClumsyComponent>(user), Is.False);
            Assert.That(Blocked(pistol), Is.True);
            Assert.That(Blocked(pistol), Is.True, "Warning cooldown must not permit another shot");
            foreach (var bow in new[] { "BowImprovised", "N14TribalBow", "N14TribalWarBow", "N14TribalRecurveBow" })
                Assert.That(Blocked(Spawn(bow)), Is.False, bow);

            var zap = new SelfBeforeDefibrillatorZapsEvent(user, Spawn("Defibrillator"), patient);
            em.EventBus.RaiseLocalEvent(user, zap);
            Assert.That(zap.DefibTarget, Is.EqualTo(patient));
            Assert.That(zap.Cancelled, Is.False);
            var inject = new SelfBeforeHyposprayInjectsEvent(user, Spawn("Hypospray"), patient);
            em.EventBus.RaiseLocalEvent(user, inject);
            Assert.That(inject.TargetGettingInjected, Is.EqualTo(patient));
            Assert.That(inject.Cancelled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FaceWheelProtectsOriginalAndRejectsStaleChoices()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(user);
            var system = em.System<SkinWalkerSystem>();
            system.Issue(user, predator);
            var original = predator.Faces.Single();
            predator.Faces.Add(original with { Name = "First" });
            predator.Faces.Add(original with { Name = "Second" });
            Assert.That(system.ChooseFace(user, predator, 0, original.Name, true), Is.False);
            Assert.That(system.ChooseFace(user, predator, 2, "Second", false), Is.True);
            Assert.That(em.GetComponent<MetaDataComponent>(user).EntityName, Is.EqualTo("Second"));
            Assert.That(system.ChooseFace(user, predator, 1, "First", true), Is.True);
            Assert.That(predator.Current, Is.EqualTo(1));
            Assert.That(system.ChooseFace(user, predator, 1, "First", true), Is.False);
            Assert.That(system.ChooseFace(user, predator, 2, "Second", false), Is.False);
            Assert.That(system.ChooseFace(user, predator, 1, "Second", true), Is.True);
            Assert.That(predator.Current, Is.Zero);
            Assert.That(predator.Faces.Single(), Is.EqualTo(original));
            Assert.That(em.GetComponent<MetaDataComponent>(user).EntityName, Is.EqualTo(original.Name));
            em.DeleteEntity(user);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShapeshifterCrawlsEvenWhenIgnoringSlowdowns()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SkinWalkerSystem>().Issue(user, em.EnsureComponent<SkinWalkerPredatorComponent>(user));
            var standing = em.System<Content.Shared.Standing.StandingStateSystem>();
            var crawl = em.GetComponent<Content.Shared.Standing.LayingDownComponent>(user);
            float Speed(bool immune)
            {
                var ev = new Content.Shared.Movement.Systems.RefreshMovementSpeedModifiersEvent(immune);
                em.EventBus.RaiseLocalEvent(user, ev);
                ev.IgnoreSlowdowns = immune;
                return ev.SprintSpeedModifier;
            }

            var normal = Speed(false);
            var immuneSpeed = Speed(true);
            Assert.That(standing.Down(user), Is.True);
            Assert.That(Speed(false), Is.EqualTo(normal * crawl.LyingSpeedModifier).Within(0.0001f));
            Assert.That(Speed(true), Is.EqualTo(immuneSpeed * crawl.LyingSpeedModifier).Within(0.0001f));
            Assert.That(standing.Stand(user), Is.True);
            Assert.That(Speed(true), Is.EqualTo(immuneSpeed).Within(0.0001f));
            em.DeleteEntity(user);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShapeshifterExpelsFragmentsAndLodgedProjectiles()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default, star = default;

        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<SkinWalkerPredatorComponent>(user);
            var fragment = em.SpawnEntity("ReclamationBulletFragmentRifle", map.GridCoords);
            Assert.That(em.System<BioMonitorSystem>().EmbedFragment(fragment, user, TargetBodyPart.Torso), Is.True);
            star = em.SpawnEntity("ThrowingStar", map.GridCoords);
            var projectile = em.GetComponent<EmbeddableProjectileComponent>(star);
            em.System<SharedProjectileSystem>().Embed(star, user, null, projectile, TargetBodyPart.Torso);
            Assert.That(projectile.Target, Is.EqualTo(user));
        });

        // Allow two full intervals even if the timer ticked just before the embeds.
        await pair.RunSeconds(17);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<BioMonitorSystem>().HasStuckFragments(user), Is.False);
            Assert.That(em.GetComponent<EmbeddableProjectileComponent>(star).Target, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeathStartsHealingWithoutUsingHybernate()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default;
        var initialDamage = FixedPoint2.Zero;
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(user);
            em.System<SkinWalkerSystem>().Issue(user, predator);
            var lethal = em.System<MobThresholdSystem>().GetThresholdForState(user, MobState.Dead);
            var harm = new DamageSpecifier { DamageDict = { ["Cellular"] = lethal * 2 } };
            em.System<DamageableSystem>().TryChangeDamage(user, harm, ignoreResistances: true, doPartDamage: false);
            Assert.That(em.System<MobStateSystem>().IsDead(user), Is.True);
            Assert.That(predator.Sleeping, Is.True);
            initialDamage = em.GetComponent<DamageableComponent>(user).TotalDamage;
        });

        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(user).TotalDamage, Is.LessThan(initialDamage));
            Assert.That(em.System<MobStateSystem>().IsDead(user), Is.True);
            em.DeleteEntity(user);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AdminCentaurRoundTrip()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default, form = default;

        void Toggle(EntityUid uid, bool expected)
        {
            var action = new SkinWalkerCentaurEvent { Performer = uid };
            em.EventBus.RaiseLocalEvent(uid, action);
            Assert.That(action.Handled, Is.EqualTo(expected));
        }

        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var system = em.System<SkinWalkerSystem>();
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(user);
            system.Issue(user, predator);
            var store = em.GetComponent<StoreComponent>(predator.Organ!.Value);
            var dna = store.Balance["SkinWalkerDNA"];
            system.GrantShop(user, predator);
            system.GrantShop(user, predator);
            Assert.That(store.Balance["SkinWalkerDNA"], Is.EqualTo(dna));
            Assert.That(predator.Armored && predator.Regeneration, Is.True);
            Assert.That(predator.CentaurAction, Is.Null);
            Toggle(user, false);
            system.GrantCentaur(user, predator);
            Toggle(user, true);
            Toggle(user, false);
        });

        await pair.RunSeconds(29);
        await pair.Server.WaitAssertion(() =>
            Assert.That(em.EntityQuery<SkinWalkerCentaurComponent>().Any(), Is.False));
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            var centaur = em.EntityQuery<SkinWalkerCentaurComponent>().Single();
            form = centaur.Owner;
            Assert.That(centaur.Original, Is.EqualTo(user));
            Assert.That(centaur.Sting, Is.Not.Null);
            Assert.That(centaur.Blind, Is.Not.Null);
            Assert.That(centaur.Poison, Is.Not.Null);
            Assert.That(centaur.Regrow, Is.Not.Null);
            Assert.That(em.HasComponent<SkinWalkerPredatorComponent>(form), Is.False);
            Assert.That(em.HasComponent<PassiveDamageComponent>(form), Is.False);
            Assert.That(em.System<MobThresholdSystem>().GetThresholdForState(form, MobState.Dead).Int(), Is.EqualTo(1000));
            var damage = em.System<DamageableSystem>();
            damage.TryChangeDamage(form, new DamageSpecifier { DamageDict = { ["Slash"] = 100 } }, doPartDamage: false);
            damage.TryChangeDamage(form, new DamageSpecifier { DamageDict = { ["Slash"] = -10 } }, doPartDamage: false);
            Assert.That(em.GetComponent<DamageableComponent>(form).TotalDamage.Int(), Is.EqualTo(50));
            damage.TryChangeDamage(form, new DamageSpecifier { DamageDict = { ["Cellular"] = 200 } }, doPartDamage: false);
            Assert.That(em.GetComponent<DamageableComponent>(form).Damage.DamageDict["Cellular"].Int(), Is.EqualTo(100));
            Toggle(form, false);
            var regrow = new SkinWalkerRegrowEvent { Performer = form };
            em.EventBus.RaiseLocalEvent(form, regrow);
            Assert.That(regrow.Handled, Is.True);
        });

        await pair.RunSeconds(11);
        await pair.Server.WaitAssertion(() =>
        {
            var healed = em.GetComponent<DamageableComponent>(form);
            Assert.That(healed.TotalDamage, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(healed.Damage.DamageDict["Cellular"], Is.EqualTo(FixedPoint2.Zero));

            // Keep the round-trip check for injuries sustained after regrowth.
            em.System<DamageableSystem>().TryChangeDamage(form,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 100 } }, doPartDamage: false);
            Toggle(form, true);
        });

        await pair.RunSeconds(29);
        await pair.Server.WaitAssertion(() => Assert.That(em.EntityExists(form), Is.True));
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(form), Is.False);
            Assert.That(em.GetComponent<SkinWalkerPredatorComponent>(user).Armored, Is.True);
            Assert.That(em.GetComponent<DamageableComponent>(user).TotalDamage, Is.GreaterThan(FixedPoint2.Zero));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ForcedCentaurRecovery()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default, form = default;
        int Cellular(EntityUid uid) => em.GetComponent<DamageableComponent>(uid).Damage.DamageDict["Cellular"].Int();

        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(user);
            em.System<SkinWalkerSystem>().Issue(user, predator);
            Assert.That(predator.CentaurAction, Is.Null);
            em.System<DamageableSystem>().TryChangeDamage(user,
                new DamageSpecifier { DamageDict = { ["Cellular"] = 100 } },
                ignoreResistances: true, doPartDamage: false);
        });

        await pair.RunSeconds(31);
        await pair.Server.WaitAssertion(() =>
        {
            var beast = em.EntityQuery<SkinWalkerCentaurComponent>().Single();
            form = beast.Owner;
            Assert.That(beast.Feed, Is.Not.Null);
            Assert.That(Cellular(form), Is.EqualTo(100));
            var blocked = new SkinWalkerCentaurEvent { Performer = form };
            em.EventBus.RaiseLocalEvent(form, blocked);
            Assert.That(blocked.Handled, Is.False);
        });

        await pair.RunSeconds(15);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Cellular(form), Is.EqualTo(90));
            var toggle = new SkinWalkerCentaurEvent { Performer = form };
            em.EventBus.RaiseLocalEvent(form, toggle);
            Assert.That(toggle.Handled, Is.True);
        });

        await pair.RunSeconds(31);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(form), Is.False);
            Assert.That(Cellular(user), Is.EqualTo(70));
            Assert.That(em.GetComponent<SkinWalkerPredatorComponent>(user).CentaurAction, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FeedingShopAndSuppression()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var proto = pair.Server.ResolveDependency<IPrototypeManager>();
            Assert.That(proto.Index<JobPrototype>("SkinWalker").Whitelisted, Is.True);
            Assert.That(proto.Index<AntagPrototype>("SkinWalkerPredator").SetPreference, Is.True);
            var system = em.System<SkinWalkerSystem>();
            var mobs = em.System<MobStateSystem>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var user = Spawn("MobHuman");
            var hunger = em.GetComponent<Content.Shared.Nutrition.Components.HungerComponent>(user);
            var normalRate = hunger.BaseDecayRate;
            var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(user);
            system.Issue(user, predator);
            Assert.That(em.HasComponent<CryptidQuarryComponent>(user), Is.True);
            var organ = predator.Organ!.Value;
            var account = em.GetComponent<StoreComponent>(organ);
            int Dna() => account.Balance["SkinWalkerDNA"].Int();
            var hunter = Spawn("MobHuman");
            em.EnsureComponent<CryptidHunterComponent>(hunter);
            foreach (var protectedMob in new[] { hunter, Spawn("MobCryptidHunterSpecies") })
            {
                mobs.ChangeMobState(protectedMob, MobState.Dead);
                Assert.That(system.Consume(user, protectedMob), Is.False);
            }

            var human = Spawn("MobHuman");
            var minds = em.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(null, "Victim"), human);
            mobs.ChangeMobState(human, MobState.Dead);
            var damage = em.GetComponent<DamageableComponent>(human);
            var poison = damage.Damage.DamageDict["Poison"];
            Assert.That(system.Consume(user, human), Is.True);
            Assert.That(em.IsQueuedForDeletion(human), Is.False);
            Assert.That(damage.Damage.DamageDict["Poison"] - poison, Is.EqualTo((FixedPoint2) 100));
            Assert.That(Dna(), Is.EqualTo(50));
            Assert.That(system.Consume(user, human), Is.False);

            var raider = Spawn("N14MobRaiderPsycho");
            mobs.ChangeMobState(raider, MobState.Dead);
            Assert.That(system.Consume(user, raider), Is.True);
            Assert.That(Dna(), Is.EqualTo(75));

            var prey = Spawn("N14MobDeathclaw");
            Assert.That(system.Consume(user, prey), Is.False);
            mobs.ChangeMobState(prey, MobState.Dead);
            Assert.That(system.Consume(user, prey), Is.True);
            Assert.That(system.Consume(user, prey), Is.False);
            Assert.That(Dna(), Is.EqualTo(85));

            var stores = em.System<StoreSystem>();
            bool Offered(string id) => stores.GetAvailableListings(user, organ, account)
                .Any(l => l.ID == "SkinWalkerBuy" + id);
            void Buy(string id) => em.EventBus.RaiseLocalEvent(organ,
                new StoreBuyListingMessage("SkinWalkerBuy" + id) { Actor = user });
            Assert.That(predator.WakeAction, Is.Not.Null);
            account.Balance["SkinWalkerDNA"] = 4600;
            Assert.That(Offered("Deer"), Is.True);
            Buy("Deer");
            Assert.That(Dna(), Is.EqualTo(4200));
            Assert.That(predator.DeerAction, Is.Not.Null);
            Assert.That(Offered("Deer"), Is.False);
            var enterDeer = new SkinWalkerDeerEvent { Performer = user };
            em.EventBus.RaiseLocalEvent(user, enterDeer);
            Assert.That(enterDeer.Handled, Is.True);
            var deer = em.EntityQuery<SkinWalkerDeerFormComponent>().Single().Owner;
            var leaveDeer = new SkinWalkerDeerEvent { Performer = deer };
            em.EventBus.RaiseLocalEvent(deer, leaveDeer);
            Assert.That(leaveDeer.Handled, Is.True);
            Assert.That(Dna(), Is.EqualTo(4200));
            Assert.That(Offered("Hybernate"), Is.False);
            var thresholds = em.System<MobThresholdSystem>();
            var oldCrit = thresholds.GetThresholdForState(user, MobState.Critical);
            var oldDeath = thresholds.GetThresholdForState(user, MobState.Dead);
            Assert.That(Offered("Armor"), Is.True);
            Buy("Armor");
            Assert.That(Offered("Armor"), Is.False);
            Buy("Armor");
            Assert.That(Dna(), Is.EqualTo(3600));
            Assert.That(thresholds.GetThresholdForState(user, MobState.Critical), Is.EqualTo(oldCrit + 200));
            Assert.That(thresholds.GetThresholdForState(user, MobState.Dead), Is.EqualTo(oldDeath + 200));

            foreach (var name in new[] { "Regeneration", "Blade", "Regrow", "Sting", "Chameleon" })
            {
                Assert.That(Offered(name), Is.True, name);
                Buy(name);
                Assert.That(Offered(name), Is.False, name);
                Buy(name);
            }
            Assert.That(Dna(), Is.EqualTo(1700));
            Assert.That(predator.ChameleonAction, Is.Not.Null);
            var cloak = predator.ChameleonAction!.Value;
            var skin = em.GetComponent<Content.Shared._Misfits.Genetics.Abilities.ChameleonInvisibilityActionComponent>(cloak);
            Assert.That(skin.Active, Is.False);
            Assert.That(hunger.BaseDecayRate, Is.EqualTo(normalRate * 2f).Within(0.000001f));
            var enable = new Content.Shared._Misfits.Genetics.Abilities.ChameleonInvisibilityActionEvent { Performer = user };
            em.EventBus.RaiseLocalEvent(cloak, enable);
            Assert.That(skin.Active, Is.True);
            Assert.That(hunger.BaseDecayRate, Is.EqualTo(normalRate * 5f).Within(0.000001f));
            Assert.That(skin.Target, Is.EqualTo(user));
            Assert.That(em.HasComponent<Content.Shared.Stealth.Components.StealthComponent>(user), Is.True);
            var disable = new Content.Shared._Misfits.Genetics.Abilities.ChameleonInvisibilityActionEvent { Performer = user };
            em.EventBus.RaiseLocalEvent(cloak, disable);
            Assert.That(skin.Active, Is.False);
            Assert.That(skin.Target, Is.Null);
            Assert.That(hunger.BaseDecayRate, Is.EqualTo(normalRate * 2f).Within(0.000001f));
            Assert.That(em.HasComponent<Content.Shared.Stealth.Components.StealthComponent>(user), Is.False);
            Assert.That(predator.StingAction, Is.Not.Null);
            var recipient = Spawn("MobHuman");
            var solutions = em.System<Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem>();
            var sting = new SkinWalkerStingEvent { Performer = user, Target = recipient };
            em.EventBus.RaiseLocalEvent(user, sting);
            Assert.That(sting.Handled, Is.True);
            Assert.That(solutions.GetTotalPrototypeQuantity(recipient, "Nocturine"), Is.EqualTo((FixedPoint2) 20));
            Assert.That(solutions.GetTotalPrototypeQuantity(recipient, "ChloralHydrate"), Is.EqualTo((FixedPoint2) 5));
            em.DeleteEntity(recipient);

            foreach (var name in new[] { "BlindingSting", "PoisonSting" })
            {
                Assert.That(Offered(name), Is.True);
                Buy(name);
                Assert.That(Offered(name), Is.False);
            }
            Assert.That(Dna(), Is.EqualTo(1100));
            foreach (var inDeerForm in new[] { false, true })
            {
                var protectedTarget = Spawn("MobHuman");
                if (inDeerForm)
                    em.EnsureComponent<SkinWalkerDeerFormComponent>(protectedTarget);
                else
                    em.EnsureComponent<SkinWalkerPredatorComponent>(protectedTarget);

                var resisted = new SkinWalkerBlindingStingEvent { Performer = user, Target = protectedTarget };
                em.EventBus.RaiseLocalEvent(user, resisted);
                Assert.That(resisted.Handled, Is.True);
                Assert.That(em.HasComponent<StingBlindnessComponent>(protectedTarget), Is.False);
                em.DeleteEntity(protectedTarget);
            }

            var victim = Spawn("MobHuman");
            var blind = new SkinWalkerBlindingStingEvent { Performer = user, Target = victim };
            em.EventBus.RaiseLocalEvent(user, blind);
            Assert.That(blind.Handled, Is.True);
            var status = em.System<Content.Shared.StatusEffect.StatusEffectsSystem>();
            Assert.That(status.TryGetTime(victim, "StingBlindness", out var timer), Is.True);
            Assert.That(timer!.Value.Item2 - timer.Value.Item1, Is.EqualTo(TimeSpan.FromSeconds(20)));
            var toxin = new SkinWalkerPoisonStingEvent { Performer = user, Target = victim };
            em.EventBus.RaiseLocalEvent(user, toxin);
            Assert.That(toxin.Handled, Is.True);
            Assert.That(solutions.GetTotalPrototypeQuantity(victim, "NightstalkerVenom"), Is.EqualTo((FixedPoint2) 5));
            Assert.That(em.HasComponent<StingBlindnessComponent>(victim), Is.True);
            var water = solutions.GetTotalPrototypeQuantity(victim, "Water");
            var charcoal = Spawn("CryptidHunterCharcoal");
            var swallowed = new Content.Server.Nutrition.FoodSwallowedEvent(victim,
                new Content.Shared.Chemistry.Components.Solution());
            em.EventBus.RaiseLocalEvent(charcoal, ref swallowed);
            Assert.That(em.HasComponent<StingBlindnessComponent>(victim), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(victim, "NightstalkerVenom"), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(solutions.GetTotalPrototypeQuantity(victim, "Water"), Is.EqualTo(water));
            const string charcoalId = "HunterActivatedCharcoal";
            Assert.That(solutions.GetTotalPrototypeQuantity(victim, charcoalId), Is.EqualTo((FixedPoint2) 6));
            void StingAgain()
            {
                em.EventBus.RaiseLocalEvent(user, new SkinWalkerBlindingStingEvent { Performer = user, Target = victim });
                em.EventBus.RaiseLocalEvent(user, new SkinWalkerPoisonStingEvent { Performer = user, Target = victim });
            }

            StingAgain();
            Assert.That(em.HasComponent<StingBlindnessComponent>(victim), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(victim, "NightstalkerVenom"), Is.EqualTo(FixedPoint2.Zero));

            // A flush ends protection immediately, without waiting for a timer.
            var blood = em.GetComponent<Content.Server.Body.Components.BloodstreamComponent>(victim);
            Assert.That(solutions.ResolveSolution(victim, blood.ChemicalSolutionName, ref blood.ChemicalSolution), Is.True);
            solutions.RemoveReagent(blood.ChemicalSolution!.Value, charcoalId, 6);
            StingAgain();
            Assert.That(em.HasComponent<StingBlindnessComponent>(victim), Is.True);
            Assert.That(solutions.GetTotalPrototypeQuantity(victim, "NightstalkerVenom"), Is.EqualTo((FixedPoint2) 5));
            em.DeleteEntity(victim);
            Assert.That(predator.RegrowAction, Is.Not.Null);
            Assert.That(predator.Armored && predator.Regeneration && predator.WakeAction != null, Is.True);
            foreach (var name in new[] { "Duffel", "Tags", "Lockpick" })
            {
                Buy(name);
                Assert.That(Offered(name), Is.True, name);
            }
            Assert.That(Dna(), Is.EqualTo(400));
            Assert.That(em.GetComponent<PassiveDamageComponent>(user).Damage.DamageDict["Slash"],
                Is.EqualTo((FixedPoint2) (-0.8f)));
            var hit = new BeforeDamageChangedEvent(new DamageSpecifier { DamageDict = { ["Slash"] = 10 } },
                DamageSource: Spawn("CryptidSilverAxe"));
            em.EventBus.RaiseLocalEvent(user, ref hit);
            Assert.That(hit.Damage.DamageDict["Slash"], Is.EqualTo((FixedPoint2) 16));
            var end = predator.SuppressedUntil;
            Assert.That(end, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(em.GetComponent<PassiveDamageComponent>(user).DamageCap, Is.EqualTo((FixedPoint2) 20));
            Assert.That(SkinWalkerSystem.Suppress(predator, end - TimeSpan.FromSeconds(1)), Is.False);
            Assert.That(predator.SuppressedUntil, Is.EqualTo(end));
            Assert.That(SkinWalkerSystem.Suppress(predator, end), Is.True);
            Assert.That(predator.SuppressedUntil, Is.EqualTo(end + TimeSpan.FromMinutes(1)));

            var lethal = em.System<MobThresholdSystem>().GetThresholdForState(user, MobState.Dead);
            var harm = new DamageSpecifier { DamageDict = { ["Cellular"] = lethal * 2 } };
            em.System<DamageableSystem>().TryChangeDamage(user, harm, ignoreResistances: true, doPartDamage: false);
            Assert.That(mobs.IsDead(user), Is.True);
            Assert.That(predator.Sleeping, Is.True);
            var early = new SkinWalkerWakeEvent { Performer = user };
            em.EventBus.RaiseLocalEvent(user, early);
            Assert.That(mobs.IsDead(user), Is.True);
            em.System<DamageableSystem>().TryChangeDamage(user,
                new DamageSpecifier { DamageDict = { ["Cellular"] = 10 - em.GetComponent<DamageableComponent>(user).Damage.DamageDict["Cellular"] } },
                ignoreResistances: true, doPartDamage: false);
            var beforeWake = em.GetComponent<DamageableComponent>(user).TotalDamage;
            Assert.That(beforeWake, Is.GreaterThan(FixedPoint2.Zero));
            var wake = new SkinWalkerWakeEvent { Performer = user };
            em.EventBus.RaiseLocalEvent(user, wake);
            Assert.That(mobs.IsDead(user), Is.False);
            Assert.That(em.GetComponent<DamageableComponent>(user).TotalDamage, Is.EqualTo(beforeWake));

            // Feigning death holds the body down even after healing past crit.
            mobs.ChangeMobState(user, MobState.Critical);
            em.EventBus.RaiseLocalEvent(user, new SkinWalkerWakeEvent { Performer = user });
            Assert.That(mobs.IsDead(user), Is.False);
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(user), Is.True);
            Assert.That(predator.Sleeping, Is.True);
            Assert.That(em.GetComponent<DamageableComponent>(user).TotalDamage, Is.EqualTo(beforeWake));
            em.System<DamageableSystem>().TryChangeDamage(user,
                new DamageSpecifier { DamageDict = { ["Cellular"] = -5 } },
                ignoreResistances: true, doPartDamage: false);
            var healedDamage = em.GetComponent<DamageableComponent>(user).TotalDamage;
            Assert.That(healedDamage, Is.LessThan(beforeWake));
            Assert.That(mobs.IsCritical(user), Is.True);
            var standing = em.System<Content.Shared.Standing.StandingStateSystem>();
            Assert.That(standing.IsDown(user), Is.True);
            Assert.That(standing.Stand(user), Is.False);
            em.EventBus.RaiseLocalEvent(user, new SkinWalkerWakeEvent { Performer = user });
            Assert.That(mobs.IsDead(user), Is.False);
            Assert.That(predator.Sleeping, Is.False);
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(user), Is.False);
            Assert.That(mobs.IsAlive(user), Is.True);
            Assert.That(em.GetComponent<DamageableComponent>(user).TotalDamage, Is.EqualTo(healedDamage));

            // Even a normally safe roll with Hunter immunity cannot save a Shapeshifter.
            em.System<HunterElixirSystem>().Begin(user, true, 99);
            Assert.That(mobs.IsDead(user), Is.True);
            Assert.That(em.HasComponent<HunterElixirCourseComponent>(user), Is.False);
            Assert.That(predator.Sleeping, Is.False);
            em.EventBus.RaiseLocalEvent(user, new SkinWalkerWakeEvent { Performer = user });
            Assert.That(mobs.IsDead(user), Is.True);
            Assert.That(predator.ElixirDeath, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
