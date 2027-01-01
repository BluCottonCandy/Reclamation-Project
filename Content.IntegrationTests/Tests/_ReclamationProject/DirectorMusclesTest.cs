// #Reclamation Project - Director's Muscles: any body, all of the Director's powers and eyes, no knockback or knockdown, and the two hostage moves.
using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.CloseCombat;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Hostage;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server.Body.Components;
using Content.Shared._Misfits.MeleeCharge;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.HookArm;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Nanites;
using Content.Shared._ReclamationProject.Powers;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Bed.Sleep;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Implants;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Overlays.Switchable;
using Content.Shared.Slippery;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class DirectorMusclesTest
{
    private const string Muscles = "RPAugDirectorMuscles";

    private static EntityUid Director(IEntityManager em, EntityCoordinates at, bool muscles = true)
    {
        var director = em.SpawnEntity("MobInstituteDirector", at);
        if (muscles)
            em.System<SharedSubdermalImplantSystem>().AddImplant(director, Muscles);
        return director;
    }

    private static string RobotBody(IEntityManager em) =>
        Robust.Shared.IoC.IoCManager.Resolve<IPrototypeManager>().EnumeratePrototypes<SpeciesPrototype>().First(x => x.ID.StartsWith("Robot")).Prototype;

    /// <summary>Every power and the eyes, with a real Director's numbers, and all of it gone again without the augment.</summary>
    [Test]
    [TestCase("MobHuman")]
    [TestCase("MobCourser")]
    [TestCase("N14MobSuperMutant")]
    public async Task TheyCarryTheDirectorsPowers(string body)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var cyber = em.System<CyberwareSystem>();
            var director = Director(em, map.GridCoords, false);
            var other = em.SpawnEntity(body, map.GridCoords);
            var untouched = em.SpawnEntity(body, map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(other, Muscles);
            var muscles = cyber.GetAugments(other).Single().Uid;
            var given = em.GetComponent<CyberGrantComponentsComponent>(muscles).Components.Values.Select(x => x.Component.GetType()).ToList();

            object[] Numbers(EntityUid uid)
            {
                var (hook, step, sense, voice, mind) = (em.GetComponentOrNull<HookArmComponent>(uid), em.GetComponentOrNull<RelayStepComponent>(uid),
                    em.GetComponentOrNull<ThreatSenseComponent>(uid), em.GetComponentOrNull<CommandVoiceComponent>(uid), em.GetComponentOrNull<MindReadComponent>(uid));
                var (stamina, thermal) = (em.GetComponentOrNull<StaminaComponent>(uid), em.GetComponentOrNull<ThermalVisionComponent>(uid));
                return new object[]
                {
                    (hook?.Range, hook?.Recharge, hook?.ReelSpeed, hook?.HoldOnArrival), (step?.Range, step?.Recharge), (sense?.Arrows, sense?.Range),
                    (voice?.Range, voice?.Duration, voice?.Recharge, voice?.Speed, voice?.DamageTaken), (mind?.Time, mind?.NameOnly),
                    (stamina?.CritThreshold, stamina?.Decay), (thermal?.Color, thermal?.LightRadius),
                    em.GetComponentOrNull<InstituteAugmentComponent>(uid)?.DamageMultiplier, em.GetComponentOrNull<ContentEyeComponent>(uid)?.MaxZoom,
                    em.GetComponentOrNull<SyntheticStrengthComponent>(uid)?.Multiplier, em.GetComponentOrNull<BloodstreamComponent>(uid)?.BloodlossThreshold,
                };
            }

            // A Courser already takes less damage and a super mutant has more stamina: those stay theirs. The rest is the Director's.
            void IsTheDirectors(string when)
            {
                var (theirs, best, own) = (Numbers(other), Numbers(director), Numbers(untouched));
                var (tired, wasTired, bestTired) = (em.GetComponent<StaminaComponent>(other), em.GetComponent<StaminaComponent>(untouched), em.GetComponent<StaminaComponent>(director));
                Assert.That((tired.CritThreshold, tired.Decay), Is.EqualTo((System.MathF.Max(wasTired.CritThreshold, bestTired.CritThreshold), System.MathF.Max(wasTired.Decay, bestTired.Decay))), when);
                Assert.That((float) theirs[7], Is.EqualTo(System.MathF.Min((float) best[7], own[7] as float? ?? 1f)), when);
                (theirs[5], theirs[7]) = (best[5], best[7]);
                Assert.That(theirs, Is.EqualTo(best), $"the numbers aren't the Director's {when}");
            }

            Assert.Multiple(() =>
            {
                IsTheDirectors("fitted");
                foreach (var type in given)
                    Assert.That(em.HasComponent(other, type), type.Name);
                foreach (var type in given.Where(x => x != typeof(DirectorMusclesComponent) && x.Name != "PryingComponent"))
                    Assert.That(em.HasComponent(director, type), $"a Director has no {type.Name}");
                Assert.That(em.GetComponent<HookArmComponent>(other).Action, Is.Not.Null, "no hook button");
                Assert.That(em.GetComponent<RelayStepComponent>(other).Action, Is.Not.Null, "no relay step button");
                Assert.That(em.GetComponent<CommandVoiceComponent>(other).Action, Is.Not.Null, "no command voice button");
                Assert.That(em.GetComponent<DirectorKillSwitchComponent>(other).Action, Is.Not.Null, "no kill switch button");
                Assert.That(em.GetComponent<DirectorDisguiseComponent>(other).Action, Is.Not.Null, "no disguise button");
                Assert.That(em.GetComponent<ThermalVisionComponent>(other).ToggleActionEntity, Is.Not.Null, "no thermal button");
                Assert.That(DirectorRace.Is(other, em), Is.False, "never a real Director");
            });

            // Their eyes, only with thermal on.
            Assert.That(DirectorRace.SeesInvisible(other, em), Is.False);
            em.EventBus.RaiseLocalEvent(other, new ToggleThermalVisionEvent { Performer = other });
            Assert.That(DirectorRace.SeesInvisible(other, em), "invisible people stay invisible");

            // Switched off in a disguise: their own face again, and nothing left behind.
            var name = em.GetComponent<MetaDataComponent>(other).EntityName;
            Assert.That(em.System<DirectorDisguiseSystem>().SetDisguiseName((other, em.GetComponent<DirectorDisguiseComponent>(other)), "Somebody Else"));
            cyber.SetShutDown(muscles, true);
            Assert.Multiple(() =>
            {
                Assert.That(em.GetComponent<MetaDataComponent>(other).EntityName, Is.EqualTo(em.HasComponent<DirectorDisguiseComponent>(untouched) ? "Somebody Else" : name),
                    "stuck in the disguise (a Courser has their own, and keeps it)");
                Assert.That(Numbers(other), Is.EqualTo(Numbers(untouched)), "something stayed behind");
                foreach (var type in given)
                    Assert.That(em.HasComponent(other, type), Is.EqualTo(em.HasComponent(untouched, type)), type.Name);
                Assert.That(DirectorRace.SeesInvisible(other, em), Is.False);
            });
            cyber.SetShutDown(muscles, false);
            IsTheDirectors("on again");
            em.DeleteEntity(muscles);
            Assert.That(Numbers(other), Is.EqualTo(Numbers(untouched)), "taken out");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>With a second augment that gives the same things, taking either one out leaves the other one's.</summary>
    [Test]
    public async Task TheyShareWithOtherAugments([Values] bool musclesFirst)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var cyber = em.System<CyberwareSystem>();
            var uid = em.SpawnEntity("MobHuman", map.GridCoords);
            foreach (var id in musclesFirst ? new[] { Muscles, "RPAugHookArmAdv", "RPAugCyberEyesAdv" } : new[] { "RPAugHookArmAdv", "RPAugCyberEyesAdv", Muscles })
                em.System<SharedSubdermalImplantSystem>().AddImplant(uid, id);
            Assert.That(em.GetComponent<HookArmComponent>(uid).Range, Is.EqualTo(8f));

            em.DeleteEntity(cyber.GetAugments(uid).First(x => em.HasComponent<CyberDirectorPowersComponent>(x.Uid)).Uid);
            cyber.Recalculate(uid);
            Assert.That(em.GetComponent<HookArmComponent>(uid).Range, Is.EqualTo(5f), "the hook arm's own hook");
            Assert.That(em.HasComponent<ThermalVisionComponent>(uid), "the eyes still see");
            Assert.That(em.GetComponent<ContentEyeComponent>(uid).MaxZoom.X, Is.EqualTo(1.5f));

            foreach (var (left, _) in cyber.GetAugments(uid).ToList())
                em.DeleteEntity(left);
            cyber.Recalculate(uid);
            Assert.That(em.HasComponent<HookArmComponent>(uid), Is.False);
            Assert.That(em.HasComponent<ThermalVisionComponent>(uid), Is.False);
            Assert.That(em.GetComponent<ContentEyeComponent>(uid).MaxZoom.X, Is.EqualTo(1f), "zoom stayed behind");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Only a real Director keeps them for the next round, and nothing in the game sells or makes them.</summary>
    [Test]
    public async Task OnlySpawnedAndOnlyThisRound()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var saves = em.System<CyberPersistenceSystem>();
            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(human, Muscles);
            Assert.That(saves.Snapshot(human).Augments, Is.Empty);
            var kept = saves.Snapshot(Director(em, map.GridCoords));
            Assert.That(kept.Augments.Single().Proto, Is.EqualTo(Muscles));
            var next = em.SpawnEntity("MobHuman", map.GridCoords);
            saves.Restore(next, kept);
            Assert.That(em.System<CyberwareSystem>().GetAugments(next), Is.Empty, "an old save");

            // Some fabricators take every recipe in a category, so there can't be any recipe at all.
            foreach (var recipe in protos.EnumeratePrototypes<Content.Shared.Research.Prototypes.LatheRecipePrototype>())
                Assert.That(recipe.Result?.Id, Is.Not.EqualTo(Muscles).And.Not.EqualTo(Muscles + "Implanter"), recipe.ID);

            // Cutting them out of somebody destroys them.
            var surgery = em.System<CyberSurgerySystem>();
            var inside = em.System<CyberwareSystem>().GetAugments(human).Single().Uid;
            Assert.That(surgery.TakeOut(human, inside, out _), Is.Null, "somebody can cut them out and use them");
            Assert.That(em.System<CyberwareSystem>().GetAugments(human), Is.Empty);
            Assert.That(em.HasComponent<DirectorMusclesComponent>(human), Is.False);
            foreach (var listing in protos.EnumeratePrototypes<Content.Shared.Store.ListingPrototype>())
                Assert.That(listing.ProductEntity?.Id, Is.Not.EqualTo(Muscles).And.Not.EqualTo(Muscles + "Implanter"), listing.ID);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AnyBodyCanUseThem()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var cyber = em.System<CyberwareSystem>();
            var hostages = em.System<HostageSystem>();
            var loose = em.SpawnEntity(Muscles, map.GridCoords);
            var aug = em.GetComponent<CyberAugmentComponent>(loose);

            var plainDirector = Director(em, map.GridCoords, false);
            Assert.That(cyber.CanFit(plainDirector, loose, aug, out _), "a Director can't have them fitted");
            // Any body, also the ones that can't take any other augment.
            foreach (var body in new[] { "MobHuman", "MobAugmentedHuman", "MobGen3Synth", "MobCourser", "N14MobSuperMutant", "N14MobGhoul", RobotBody(em) })
            {
                var other = em.SpawnEntity(body, map.GridCoords);
                Assert.That(cyber.CanFit(other, loose, aug, out _), $"{body} can't have them fitted");
                em.System<SharedSubdermalImplantSystem>().AddImplant(other, Muscles);
                Assert.That(cyber.GetAugments(other).Single().Comp.Active, $"they don't work in {body}");
                Assert.That(em.HasComponent<DirectorMusclesComponent>(other), body);
                Assert.That(hostages.HasHoldAugment(other), $"{body} can't take hostages with them");
                Assert.That(DirectorRace.Is(other, em), Is.False, $"{body} counts as a real Director");
            }

            var director = Director(em, map.GridCoords);
            Assert.That(em.HasComponent<DirectorMusclesComponent>(director));
            Assert.That(hostages.HasHoldAugment(director, true), "they're as strong as the advanced muscle booster");
            Assert.That(cyber.CanFit(director, loose, aug, out _), Is.False, "two of them fit");

            // 20 a punch, and a Director without it still does 8.25 (user, 2026-12-25).
            var melee = em.System<Content.Shared.Weapons.Melee.SharedMeleeWeaponSystem>();
            Assert.That(melee.GetDamage(director, director).GetTotal().Float(), Is.EqualTo(20f).Within(0.02f));
            Assert.That(melee.GetDamage(plainDirector, plainDirector).GetTotal().Float(), Is.EqualTo(8.25f).Within(0.01f));

            // A scan by an outsider doesn't give a disguised Director away.
            var bio = em.System<BioMonitorSystem>();
            var stranger = em.SpawnEntity("MobHuman", map.GridCoords);
            var synth = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            Assert.That(bio.BuildAugmentScreen(director, stranger).Augments.Single().Name, Is.EqualTo("???"));
            Assert.That(bio.BuildAugmentScreen(director, outsiders: true).Augments.Single().Prototype, Is.Empty);
            Assert.That(bio.BuildAugmentScreen(director, synth).Augments.Single().Name, Is.EqualTo("Director's Blessing"));
            Assert.That(bio.BuildAugmentScreen(director, director).Augments.Single().Name, Is.EqualTo("Director's Blessing"));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NothingKnocksThemBackOrDown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var stun = em.System<SharedStunSystem>();
            var throwing = em.System<ThrowingSystem>();
            var standing = em.System<StandingStateSystem>();
            var hands = em.System<SharedHandsSystem>();
            var second = TimeSpan.FromSeconds(5);

            var director = Director(em, map.GridCoords);
            var plain = Director(em, map.GridCoords, false);
            var attacker = em.SpawnEntity("MobHuman", map.GridCoords);
            var knife = em.SpawnEntity("CombatKnife", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(director, knife));

            // Thrown by someone, or by a blast (nobody).
            foreach (var by in new EntityUid?[] { attacker, null })
            {
                throwing.TryThrow(director, new Vector2(3, 0), 10f, by);
                Assert.That(em.HasComponent<ThrownItemComponent>(director), Is.False, "they got thrown");
            }
            throwing.TryThrow(plain, new Vector2(3, 0), 10f, attacker);
            Assert.That(em.HasComponent<ThrownItemComponent>(plain), "a Director without them isn't thrown, so this test proves nothing");

            // Knockdowns.
            Assert.That(stun.TryKnockdown(director, second, true), Is.False, "they got knocked down");
            Assert.That(em.HasComponent<KnockedDownComponent>(director), Is.False);
            Assert.That(stun.TryKnockdown(plain, second, true), "a Director without them can't be knocked down");
            Assert.That(standing.IsDown(plain));

            // A stun still stops them, on their feet and with their things in hand.
            Assert.That(stun.TryParalyze(director, second, true), "a stun does nothing to them");
            Assert.That(em.HasComponent<StunnedComponent>(director));
            Assert.That(em.HasComponent<KnockedDownComponent>(director), Is.False);
            Assert.That(standing.IsDown(director), Is.False, "a stun put them on the ground");
            Assert.That(hands.IsHolding(director, knife), "a stun made them drop their knife");

            var slip = new SlipAttemptEvent();
            em.EventBus.RaiseLocalEvent(director, slip);
            Assert.That(slip.Cancelled, "they slip");

            // Switched off with the kill switch: back to normal. Switched on: works again.
            var cyber = em.System<CyberwareSystem>();
            var aug = cyber.GetAugments(director).Single().Uid;
            cyber.SetShutDown(aug, true);
            Assert.That(em.HasComponent<DirectorMusclesComponent>(director), Is.False);
            Assert.That(stun.TryKnockdown(director, second, true), "they still work while switched off");
            cyber.SetShutDown(aug, false);
            Assert.That(em.HasComponent<DirectorMusclesComponent>(director));

            // Their own dash and weapon charge still move them.
            var dasher = Director(em, map.GridCoords);
            throwing.TryThrow(dasher, new Vector2(3, 0), 10f, dasher);
            Assert.That(em.HasComponent<ThrownItemComponent>(dasher), "their own dash doesn't work");
            var charger = Director(em, map.GridCoords);
            em.EnsureComponent<MeleeChargeComponent>(charger);
            throwing.TryThrow(charger, new Vector2(3, 0), 10f);
            Assert.That(em.HasComponent<ThrownItemComponent>(charger), "their own weapon charge doesn't work");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HeadKnocksOutChestKnocksDown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var hostages = em.System<HostageSystem>();
        EntityUid director = default, target = default, knife = default;

        GrappleMove Move(EntityUid uid) =>
            em.System<CloseCombatSystem>().MoveFor((uid, em.GetComponent<CloseCombatComponent>(uid)), out _);

        EntityUid Hold(EntityUid holder, TargetBodyPart part)
        {
            var held = em.SpawnEntity("MobHuman", em.GetComponent<TransformComponent>(holder).Coordinates.Offset(new Vector2(0.5f, 0f)));
            em.EnsureComponent<TargetingComponent>(holder).Target = part;
            Assert.That(em.System<PullingSystem>().TryStartPull(holder, held), "pulls them");
            Assert.That(hostages.TryTakeHostage(holder, held), "takes them hostage");
            return held;
        }

        await pair.Server.WaitAssertion(() =>
        {
            // An ordinary booster gives neither move.
            var human = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(4f, 0f)));
            em.System<SharedSubdermalImplantSystem>().AddImplant(human, "RPAugMuscleBoosterAdv");
            var other = Hold(human, TargetBodyPart.Head);
            Assert.That(hostages.KnockFor(human, other), Is.EqualTo(HostageKnock.None));
            Assert.That(hostages.Knock(human, other), Is.False);
            Assert.That(em.GetComponent<HostageButtonsComponent>(human).KnockOutAction, Is.Null);
            hostages.Release(human, other, true);

            director = Director(em, map.GridCoords);

            // By the arm: neither.
            var arm = Hold(director, TargetBodyPart.LeftArm);
            Assert.That(hostages.KnockFor(director, arm), Is.EqualTo(HostageKnock.None));
            hostages.Release(director, arm, true);

            // By the head: the knock out button, and it takes a moment.
            target = Hold(director, TargetBodyPart.Head);
            var buttons = em.GetComponent<HostageButtonsComponent>(director);
            // Their one Grapple button does it (user, 2026-12-25), so there's no second button for the same thing.
            Assert.That(buttons.KnockOutAction, Is.Null);
            Assert.That(Move(director), Is.EqualTo(GrappleMove.ChokeOut));
            Assert.That(hostages.StartKnock(director, target));
            Assert.That(em.HasComponent<SleepingComponent>(target), Is.False, "out cold right away");
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<SleepingComponent>(target), "not knocked out");
            Assert.That(em.HasComponent<ForcedSleepingComponent>(target), "anyone can shake them awake");
            Assert.That(em.HasComponent<CyberHostageComponent>(target), Is.False, "still held");
            Assert.That(em.GetComponent<TransformComponent>(target).ParentUid, Is.Not.EqualTo(director), "not put down");
            Assert.That(em.HasComponent<HostageButtonsComponent>(director), Is.False, "buttons left behind");

            // By the chest: thrown to the ground, dropping what they hold.
            target = Hold(director, TargetBodyPart.Torso);
            knife = em.SpawnEntity("CombatKnife", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(target, knife));
            var buttons = em.GetComponent<HostageButtonsComponent>(director);
            Assert.That(buttons.KnockDownAction, Is.Null);
            Assert.That(Move(director), Is.EqualTo(GrappleMove.ThrowDown));
            Assert.That(hostages.StartKnock(director, target));
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<KnockedDownComponent>(target), "not knocked down");
            Assert.That(em.System<StandingStateSystem>().IsDown(target));
            Assert.That(em.HasComponent<SleepingComponent>(target), Is.False, "knocked out instead of down");
            Assert.That(em.System<SharedHandsSystem>().IsHolding(target, knife), Is.False, "kept their knife");
            Assert.That(em.HasComponent<CyberHostageComponent>(target), Is.False, "still held");
            Assert.That(em.HasComponent<KnockedDownComponent>(director), Is.False);
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
            Assert.That(em.HasComponent<KnockedDownComponent>(target), Is.False, "they never get up"));

        await pair.CleanReturnAsync();
    }
}
