// #Reclamation Project - Director's Muscles: Director only, no knockback or knockdown, and the two hostage moves.
using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.CloseCombat;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Hostage;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Misfits.MeleeCharge;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Bed.Sleep;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Slippery;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;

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

    [Test]
    public async Task OnlyADirectorCanUseThem()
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
            foreach (var body in new[] { "MobHuman", "MobAugmentedHuman", "MobGen3Synth" })
            {
                var other = em.SpawnEntity(body, map.GridCoords);
                Assert.That(cyber.CanFit(other, loose, aug, out var why), Is.False, $"{body} can have them fitted");
                Assert.That(why.Id, Is.EqualTo("cyber-fit-director-only"));
                Assert.That(Loc.TryGetString(why, out _));

                // Forced in anyway (an old save, an admin): they do nothing.
                em.System<SharedSubdermalImplantSystem>().AddImplant(other, Muscles);
                Assert.That(cyber.GetAugments(other).Single().Comp.Active, Is.False, $"they work in {body}");
                Assert.That(em.HasComponent<DirectorMusclesComponent>(other), Is.False);
                Assert.That(hostages.HasHoldAugment(other), Is.False, $"{body} takes hostages with them");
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
            Assert.That(bio.BuildAugmentScreen(director, synth).Augments.Single().Name, Is.EqualTo("advanced muscle enhancer"));
            Assert.That(bio.BuildAugmentScreen(director, director).Augments.Single().Name, Is.EqualTo("advanced muscle enhancer"));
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
