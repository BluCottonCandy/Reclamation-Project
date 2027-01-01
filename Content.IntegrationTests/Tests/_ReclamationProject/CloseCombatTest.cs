using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.CloseCombat;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.HookArm;
using Content.Server._ReclamationProject.Hostage;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.HookArm;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project (user, 2026-12-25): the Director's hand to hand fighting, the weaker augment and the hook.</summary>
[TestFixture]
public sealed class CloseCombatTest
{
    private const string Reflexes = "RPAugCombatReflexesAdv";
    private const string Pistol = "N14WeaponPistol9mm";
    private const string LongGun = "N14WeaponShotgunSawedOff";

    /// <summary>Everyone faces down (south) when spawned, so "in front" is below.</summary>
    private static readonly Vector2 Front = new(0f, -0.9f);

    private sealed class Arena(IEntityManager em, EntityCoordinates at)
    {
        public readonly CloseCombatSystem Fight = em.System<CloseCombatSystem>();
        public readonly SharedHandsSystem Hands = em.System<SharedHandsSystem>();

        public EntityUid Spawn(string proto, Vector2 offset = default) => em.SpawnEntity(proto, at.Offset(offset));

        public EntityUid Director(bool muscles = true)
        {
            var uid = Spawn("MobInstituteDirector");
            if (muscles)
                em.System<SharedSubdermalImplantSystem>().AddImplant(uid, "RPAugDirectorMuscles");
            em.System<SharedCombatModeSystem>().SetInCombatMode(uid, true);
            return uid;
        }

        public EntityUid Human(Vector2 offset, string augment = null)
        {
            var uid = Spawn("MobHuman", offset);
            if (augment != null)
                em.System<SharedSubdermalImplantSystem>().AddImplant(uid, augment);
            em.System<SharedCombatModeSystem>().SetInCombatMode(uid, true);
            return uid;
        }

        public Entity<CloseCombatComponent> Skill(EntityUid uid) => (uid, em.GetComponent<CloseCombatComponent>(uid));
        public float Hurt(EntityUid uid) => em.GetComponent<DamageableComponent>(uid).TotalDamage.Float();
        public float Tired(EntityUid uid) => em.GetComponent<StaminaComponent>(uid).StaminaDamage;
        public void Tire(EntityUid uid, float amount) => em.System<StaminaSystem>().TakeStaminaDamage(uid, amount);
        public void Pick(EntityUid uid, TargetBodyPart part) => em.EnsureComponent<TargetingComponent>(uid).Target = part;
        public bool Down(EntityUid uid) => em.HasComponent<KnockedDownComponent>(uid);
        public GrappleMove Move(EntityUid uid) => Fight.MoveFor(Skill(uid), out _);
        public void Rested(EntityUid uid) => Skill(uid).Comp.NextCatch = TimeSpan.Zero;

        public EntityUid Give(EntityUid uid, string proto)
        {
            var item = em.SpawnEntity(proto, em.GetComponent<TransformComponent>(uid).Coordinates);
            Assert.That(Hands.TryPickup(uid, item, checkActionBlocker: false), $"can't hold {proto}");
            return item;
        }

        /// <summary>One left-click at someone, with whatever is in hand.</summary>
        public void Hit(EntityUid user, EntityUid target)
        {
            var melee = em.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(user, out var weapon, out var comp), "nothing to hit with");
            comp.NextAttack = TimeSpan.Zero;
            Assert.That(melee.AttemptLightAttack(user, weapon, comp, target), "the swing didn't happen");
        }

        /// <summary>One wide swing at someone (right-click with a weapon).</summary>
        public void Swing(EntityUid user, EntityUid target)
        {
            var melee = em.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(user, out var weapon, out var comp));
            comp.NextAttack = TimeSpan.Zero;
            Assert.That(melee.AttemptWideAttack(user, weapon, comp, target), "the wide swing didn't happen");
        }

        /// <summary>One right-click at someone with empty hands (or the gun just taken).</summary>
        public bool RightClick(EntityUid user, EntityUid target)
        {
            var melee = em.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(user, out var weapon, out var comp));
            Assert.That(weapon, Is.EqualTo(user), "right-click would swing the thing in hand instead");
            comp.NextAttack = TimeSpan.Zero;
            return melee.AttemptDisarmAttack(user, weapon, comp, target);
        }

        public bool Broken(EntityUid uid, BodyPartType type, BodyPartSymmetry side) =>
            em.System<SharedBodySystem>().GetBodyChildrenOfType(uid, type, symmetry: side).Any(p => em.HasComponent<FractureComponent>(p.Id));
    }

    private static async Task Run(Func<Pair.TestPair, IEntityManager, Arena, Task> test)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await test(pair, em, new Arena(em, map.GridCoords.Offset(new Vector2(0.5f, 0.5f))));
        await pair.CleanReturnAsync();
    }

    private static Task RunNow(Action<IEntityManager, Arena> test) =>
        Run((pair, em, a) => pair.Server.WaitAssertion(() => test(em, a)));

    /// <summary>Any race an admin puts in the Director job fights like one too.</summary>
    [Test]
    public Task TheJobGivesItToo() => RunNow((em, a) =>
    {
        var job = IoCManager.Resolve<Robust.Shared.Prototypes.IPrototypeManager>().Index<Content.Shared.Roles.JobPrototype>("InstituteDirector");
        var human = a.Human(new Vector2(3, 0));
        foreach (var special in job.Special.OfType<Content.Server._ReclamationProject.Powers.AddMissingComponentSpecial>())
            special.AfterEquip(human);
        Assert.That(a.Skill(human).Comp.Skill.Master);
        Assert.That(a.Skill(human).Comp.CatchAction, Is.Not.Null);
    });

    /// <summary>Choke out and throw down work without the muscles too.</summary>
    [Test]
    public Task GrapplesWithoutTheMuscles() => RunNow((em, a) =>
    {
        var director = a.Director(false);
        var hostages = em.System<Content.Server._ReclamationProject.Hostage.HostageSystem>();
        foreach (var (part, move) in new[] { (TargetBodyPart.Head, GrappleMove.ChokeOut), (TargetBodyPart.Torso, GrappleMove.ThrowDown) })
        {
            var target = a.Human(Front);
            Assert.That(hostages.ForceHostage(director, target, part));
            Assert.That(a.Move(director), Is.EqualTo(move));
            Assert.That(hostages.Knock(director, target), $"{move} did nothing");
        }
    });

    /// <summary>The recharge set while the button is being used has to stay (it was lost, found in a play-test 2026-12-26).</summary>
    [Test]
    public Task HookRechargesAfterAMiss() => RunNow((em, a) =>
    {
        var me = a.Director();
        var heavy = a.Director(); // can't be hooked
        em.System<SharedTransformSystem>().SetCoordinates(heavy, em.GetComponent<TransformComponent>(me).Coordinates.Offset(new Vector2(0f, -2f)));
        var arm = em.GetComponent<HookArmComponent>(me);
        var actions = em.System<Content.Shared.Actions.SharedActionsSystem>();
        var now = IoCManager.Resolve<Robust.Shared.Timing.IGameTiming>().CurTime;
        void Click(EntityUid at)
        {
            Assert.That(actions.TryGetActionData(arm.Action, out var action), Is.True);
            actions.PerformAction(me, null, arm.Action!.Value, action, new HookArmActionEvent
            {
                Performer = me,
                Entity = at,
                Coords = em.GetComponent<TransformComponent>(at).Coordinates,
            }, now, false);
        }

        Click(heavy);
        Assert.That(arm.Hook, Is.Null);
        Assert.That(actions.TryGetActionData(arm.Action, out var after), Is.True);
        Assert.That(after!.Cooldown?.End - now, Is.EqualTo(TimeSpan.FromSeconds(15)));
    });

    [Test]
    public Task WhoHasIt() => RunNow((em, a) =>
    {
        // The Director: 420 stamina, the hook and all of the fighting, without any augment (user, 2026-12-26).
        var plain = a.Director(false);
        Assert.That(em.GetComponent<StaminaComponent>(plain).CritThreshold, Is.EqualTo(420f));
        Assert.That(em.GetComponent<StaminaComponent>(plain).Decay, Is.EqualTo(6f));
        var born = a.Skill(plain).Comp;
        Assert.That(born.Skill.Master);
        Assert.That(born.CatchAction, Is.Not.Null);
        Assert.That(born.GrappleAction, Is.Not.Null);
        var hook = em.GetComponent<HookArmComponent>(plain);
        Assert.That((hook.Range, hook.Recharge.TotalSeconds, hook.HoldOnArrival), Is.EqualTo((8f, 15d, true)));
        Assert.That(hook.Action, Is.Not.Null);

        var director = a.Director();
        var skill = a.Skill(director).Comp;
        // Their own and the augment's are the same, so fitting it never makes them worse.
        foreach (var field in typeof(CloseCombatSkill).GetProperties().Cast<System.Reflection.MemberInfo>().Concat(typeof(CloseCombatSkill).GetFields()))
        {
            object Get(object from) => field is System.Reflection.FieldInfo f ? f.GetValue(from) : ((System.Reflection.PropertyInfo) field).GetValue(from);
            var augment = cyberSkill();
            Assert.That(Get(born.Skill), Is.EqualTo(Get(augment)), field.Name);
        }
        CloseCombatSkill cyberSkill() => em.System<CyberwareSystem>().GetAugments(director)
            .Select(x => em.GetComponentOrNull<CyberCloseCombatComponent>(x.Uid)).First(x => x != null).Skill;
        Assert.That(skill.Skill.Master);
        Assert.That((skill.Skill.CatchCost, skill.Skill.HitStamina, skill.Skill.SnapWindow.TotalSeconds), Is.EqualTo((35f, 25f, 1d)));
        Assert.That(skill.CatchAction, Is.Not.Null);
        Assert.That(skill.GrappleAction, Is.Not.Null);

        // The weaker augments.
        var human = a.Human(new Vector2(3, 0), Reflexes);
        Assert.That(a.Skill(human).Comp.Skill.Master, Is.False);
        Assert.That((a.Skill(human).Comp.Skill.CatchCost, a.Skill(human).Comp.Skill.DisarmCost), Is.EqualTo((40f, 30f)));
        var hooker = a.Human(new Vector2(3, 0), "RPAugHookArmAdv");
        var weak = em.GetComponent<HookArmComponent>(hooker);
        Assert.That((weak.Range, weak.Recharge.TotalSeconds, weak.HoldOnArrival), Is.EqualTo((5f, 30d, false)));

        // A Director with both keeps the good one, whichever is switched off and on.
        em.System<SharedSubdermalImplantSystem>().AddImplant(director, Reflexes);
        Assert.That(a.Skill(director).Comp.Skill.Master);
        var cyber = em.System<CyberwareSystem>();
        var muscles = cyber.GetAugments(director).First(x => em.HasComponent<CyberDirectorPowersComponent>(x.Uid)).Uid;
        cyber.SetShutDown(muscles, true);
        Assert.That(a.Skill(director).Comp.Skill.Master, "lost it with their muscles off");
        cyber.SetShutDown(muscles, false);
        em.DeleteEntity(muscles);
        Assert.That(a.Skill(director).Comp.Skill.Master, "lost it with their muscles taken out");
        Assert.That(a.Skill(director).Comp.GrappleAction, Is.Not.Null);

        // Switched off: all of it goes.
        var own = cyber.GetAugments(human).Single().Uid;
        cyber.SetShutDown(own, true);
        Assert.That(em.HasComponent<CloseCombatComponent>(human), Is.False);
    });

    [Test]
    public Task CatchStopsPunches() => RunNow((em, a) =>
    {
        var director = a.Director();
        var attacker = a.Human(Front);
        a.Hit(attacker, director);
        Assert.That(a.Hurt(director), Is.GreaterThan(0), "it's caught with Catch off");

        var before = a.Hurt(director);
        var tired = a.Tired(director);
        a.Fight.SetCatching(a.Skill(director), true);
        a.Hit(attacker, director);
        Assert.That(a.Hurt(director), Is.EqualTo(before), "the caught punch hurt");
        Assert.That(a.Tired(director) - tired, Is.EqualTo(35f).Within(0.5f));
        Assert.That(a.Skill(director).Comp.Opening, Is.EqualTo(attacker));

        // Too soon after the last one.
        a.Hit(attacker, director);
        Assert.That(a.Hurt(director), Is.GreaterThan(before), "there's no gap between catches");

        // From behind.
        a.Rested(director);
        before = a.Hurt(director);
        a.Hit(a.Human(-Front), director);
        Assert.That(a.Hurt(director), Is.GreaterThan(before), "caught a punch from behind");

        // Both hands full of things that can't parry.
        a.Rested(director);
        var gun = a.Give(director, Pistol);
        a.Hands.SetActiveHand(director, a.Hands.EnumerateHands(director).First(h => h.IsEmpty));
        a.Give(director, Pistol);
        before = a.Hurt(director);
        a.Hit(attacker, director);
        Assert.That(a.Hurt(director), Is.GreaterThan(before), "caught it without a free hand");
        a.Hands.TryDrop(director, gun);

        // Too tired: Catch switches itself off, and it never knocks them out.
        a.Rested(director);
        a.Tire(director, 420 - a.Tired(director) - 20);
        before = a.Hurt(director);
        a.Hit(attacker, director);
        Assert.That(a.Hurt(director), Is.GreaterThan(before));
        Assert.That(a.Skill(director).Comp.Catching, Is.False);
        Assert.That(em.GetComponent<StaminaComponent>(director).Critical, Is.False);
    });

    /// <summary>The augment is never better than the Director's muscles, in any number.</summary>
    [Test]
    public Task TheAugmentIsWeakerThanTheDirector() => RunNow((em, a) =>
    {
        var best = a.Skill(a.Director()).Comp.Skill;
        var weak = a.Skill(a.Human(new Vector2(5, 0), Reflexes)).Comp.Skill;
        Assert.Multiple(() =>
        {
            Assert.That(best.Master && !weak.Master);
            Assert.That(weak.CatchCost, Is.GreaterThan(best.CatchCost));
            Assert.That(weak.CatchGap, Is.GreaterThan(best.CatchGap));
            Assert.That(weak.SnapWindow, Is.LessThan(best.SnapWindow));
            Assert.That(weak.DisarmCost, Is.GreaterThan(best.DisarmCost));
            Assert.That(weak.DisarmTime, Is.GreaterThanOrEqualTo(best.DisarmTime));
            Assert.That(weak.HitStamina, Is.LessThan(best.HitStamina));
            Assert.That(weak.WeaponRate, Is.LessThan(best.WeaponRate));
        });
    });

    /// <summary>The weaker version mostly fails on the Director, and only on the Director (user, 2026-12-26).</summary>
    [Test]
    public Task TheAugmentMostlyFailsOnTheDirector() => RunNow((em, a) =>
    {
        const int tries = 60;
        var director = a.Director();
        em.System<SharedTransformSystem>().SetCoordinates(director, em.GetComponent<TransformComponent>(director).Coordinates.Offset(Front));

        // The one with the augment stands at the middle, facing whoever hits them.
        int Works(EntityUid other, bool grapple)
        {
            var worked = 0;
            for (var i = 0; i < tries; i++)
            {
                var fighter = a.Human(Vector2.Zero, Reflexes);
                a.Pick(fighter, TargetBodyPart.LeftArm);
                var skill = a.Skill(fighter);
                a.Fight.SetCatching(skill, true);
                if (grapple)
                {
                    skill.Comp.Opening = other;
                    skill.Comp.OpeningStart = TimeSpan.Zero;
                    skill.Comp.OpeningEnd = TimeSpan.MaxValue;
                    Assert.That(a.Fight.Grapple(skill));
                    if (em.HasComponent<CyberHostageComponent>(other))
                    {
                        worked++;
                        em.System<HostageSystem>().EndHold(fighter, other);
                    }
                }
                else
                {
                    var hit = new MeleeCatchAttemptEvent(other, other);
                    em.EventBus.RaiseLocalEvent(fighter, ref hit);
                    Assert.That(a.Tired(fighter), Is.EqualTo(40f).Within(0.5f), "every try costs stamina");
                    if (hit.Caught)
                        worked++;
                }
                em.DeleteEntity(fighter);
            }
            return worked;
        }

        Assert.That(Works(director, false), Is.InRange(3, 30), "catches on the Director, out of 60");
        Assert.That(Works(director, true), Is.InRange(3, 30), "grapples on the Director, out of 60");
        var human = a.Human(Front);
        Assert.That(Works(human, false), Is.EqualTo(tries), "it fails on normal people too");
        Assert.That(Works(human, true), Is.EqualTo(tries), "it fails on normal people too");
    });

    [Test]
    public Task CatchTakesWeaponsAndParriesSnapThem() => RunNow((em, a) =>
    {
        var director = a.Director();
        var attacker = a.Human(Front);
        var knife = a.Give(attacker, "CombatKnife");
        a.Fight.SetCatching(a.Skill(director), true);
        a.Hit(attacker, director);
        Assert.That(a.Hurt(director), Is.Zero);
        Assert.That(a.Hands.IsHolding(director, knife), "didn't take the knife");

        // Now they hold a melee weapon: a parry, a wide swing too. The third one snaps the other weapon.
        var second = a.Give(attacker, "CombatKnife");
        for (var i = 1; i <= 3; i++)
        {
            Assert.That(em.EntityExists(second) && !em.IsQueuedForDeletion(second), $"snapped before parry {i}");
            a.Rested(director);
            if (i == 2)
                a.Swing(attacker, director);
            else
                a.Hit(attacker, director);
            Assert.That(a.Hurt(director), Is.Zero, $"parry {i} let it through");
        }
        Assert.That(em.IsQueuedForDeletion(second) || !em.EntityExists(second), "the third parry didn't snap it");
        Assert.That(a.Hands.IsHolding(director, knife));

        // Super sledges don't snap.
        var sledger = a.Human(Front);
        var sledge = a.Give(sledger, "N14SuperSledgeHammer");
        for (var i = 0; i < 4; i++)
        {
            a.Tire(director, -200);
            a.Rested(director);
            a.Hit(sledger, director);
        }
        Assert.That(em.EntityExists(sledge) && !em.IsQueuedForDeletion(sledge), "a super sledge snapped");
    });

    [Test]
    public Task PunchesKnockDownAndGiveStaminaBack() => RunNow((em, a) =>
    {
        var director = a.Director();
        var target = a.Human(Front);
        var bat = a.Give(target, "CombatKnife");
        a.Tire(director, 100);
        var tired = a.Tired(director);
        a.Hit(director, target);
        Assert.That(a.Tired(director), Is.EqualTo(tired - 25).Within(0.5f), "no stamina back");
        Assert.That(a.Down(target), "a punch doesn't knock down");
        Assert.That(em.HasComponent<ThrownItemComponent>(target), "a punch doesn't knock back");
        var plain = a.Hurt(target);
        Assert.That(plain, Is.GreaterThan(10f)); // 20 before what the body part soaks up (DirectorMusclesTest checks the 20)

        // A counter hits harder and makes them drop what they hold.
        var other = a.Human(Front);
        var knife = a.Give(other, "CombatKnife");
        var comp = a.Skill(director).Comp;
        comp.Opening = other;
        comp.OpeningEnd = TimeSpan.MaxValue;
        a.Hit(director, other);
        Assert.That(a.Hurt(other), Is.GreaterThan(plain * 1.3f), "a counter doesn't hit harder");
        Assert.That(a.Hands.IsHolding(other, knife), Is.False, "a counter doesn't make them drop it");
        Assert.That(comp.Opening, Is.Null, "one catch gives more than one counter");

        // The third one in a row.
        comp.ComboTarget = other;
        comp.ComboCount = 2;
        comp.ComboEnd = TimeSpan.MaxValue;
        a.Hit(director, other);
        Assert.That(comp.ComboCount, Is.Zero, "the combo didn't finish");

        // The weaker augment punches like everyone else.
        var human = a.Human(new Vector2(5, 0), Reflexes);
        var victim = a.Human(new Vector2(5, -0.9f));
        a.Hit(human, victim);
        Assert.That(a.Down(victim), Is.False, "combat reflexes knock people down");
    });

    [Test]
    public Task FinishersHitTwiceAsHard() => RunNow((em, a) =>
    {
        var director = a.Director();
        a.Give(director, "CombatKnife");
        var standing = a.Human(Front);
        a.Swing(director, standing);
        var normal = a.Hurt(standing);
        em.DeleteEntity(standing);

        var floored = a.Human(Front);
        em.System<SharedStunSystem>().TryKnockdown(floored, TimeSpan.FromSeconds(5), true);
        a.Swing(director, floored);
        Assert.That(a.Hurt(floored), Is.EqualTo(normal * 2).Within(normal * 0.2f));
        Assert.That(normal, Is.GreaterThan(0));

        // 15% faster with a weapon, not with fists.
        var melee = em.System<SharedMeleeWeaponSystem>();
        var knife = a.Hands.EnumerateHeld(director).First();
        var human = a.Human(new Vector2(5, 0));
        Assert.That(melee.GetAttackRate(knife, director) / melee.GetAttackRate(knife, human), Is.EqualTo(1.15f).Within(0.01f));
    });

    [Test]
    public Task DisarmAndGunWhip() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, rifle = default;
        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            foreach (var (gun, isLong) in new[] { (Pistol, false), (LongGun, true) })
            {
                var target = a.Human(Front);
                var item = a.Give(target, gun);
                Assert.That(em.HasComponent<WieldableComponent>(item), Is.EqualTo(isLong), $"{gun} is the wrong kind of gun for this test");
                Assert.That(a.RightClick(director, target));
                Assert.That(a.Hands.IsHolding(director, item), $"didn't take the {gun}");
                Assert.That(a.Hurt(target), Is.Zero);
                if (isLong)
                    Assert.That(em.GetComponent<WieldableComponent>(item).Wielded, "isn't aiming it already");

                Assert.That(a.RightClick(director, target));
                Assert.That(a.Hurt(target), Is.GreaterThan(5f), "the whip does nothing");
                Assert.That(a.Down(target), Is.EqualTo(isLong), $"{gun} whip");
                Assert.That(em.HasComponent<SlowedDownComponent>(target), Is.EqualTo(!isLong), $"{gun} whip");
                em.DeleteEntity(target);
                if (!isLong)
                    em.DeleteEntity(item);
                rifle = item;
            }
        });

        // After 3 seconds it's just a gun.
        await pair.RunSeconds(3.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<SharedCloseCombatSystem>().CanWhip(director), Is.False);

            // The weaker one: guns too, 30 stamina, a long gun only staggers, and not when they're too tired.
            var human = a.Human(new Vector2(5, 0), Reflexes);
            var target = a.Human(new Vector2(5, -0.9f));
            var gun = a.Give(target, LongGun);
            Assert.That(a.RightClick(human, target));
            Assert.That(a.Hands.IsHolding(human, gun));
            Assert.That(a.Tired(human), Is.EqualTo(30f).Within(0.5f));
            Assert.That(a.RightClick(human, target));
            Assert.That(a.Down(target), Is.False);
            Assert.That(em.HasComponent<SlowedDownComponent>(target));

            a.Hands.TryDrop(human, gun, checkActionBlocker: false);
            var knife = a.Give(target, "CombatKnife");
            a.Tire(human, 50);
            a.RightClick(human, target);
            Assert.That(a.Hands.IsHolding(target, knife), "disarmed while too tired");

            // Nobody takes things out of a Director's hands.
            var other = a.Director();
            var kept = a.Give(other, "CombatKnife");
            a.Tire(human, -200);
            a.RightClick(human, other);
            Assert.That(a.Hands.IsHolding(other, kept));
        });
    });

    [Test]
    public Task NumbArmAndWallSlam() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, target = default, victim = default;
        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            target = a.Human(Front);
            a.Pick(director, TargetBodyPart.RightArm);
            Assert.That(a.RightClick(director, target));
            Assert.That(a.Hands.EnumerateHands(target).Count(h => h.IsEmpty), Is.EqualTo(1), "the arm isn't numb");

            // A wall right behind them.
            victim = a.Human(new Vector2(0f, -0.6f));
            a.Pick(director, TargetBodyPart.Torso);
            a.RightClick(director, victim);
            Assert.That(em.HasComponent<StunnedComponent>(victim), Is.False, "slammed into a wall that isn't there");
            // A wall needs a floor to stand on, or it's just a loose object.
            var grid = em.GetComponent<TransformComponent>(director).GridUid!.Value;
            em.System<SharedMapSystem>().SetTile(grid, em.GetComponent<MapGridComponent>(grid), new Vector2i(0, -1), new Tile(1));
            var wall = a.Spawn("WallSolid", new Vector2(0f, -1f));
            Assert.That(em.GetComponent<TransformComponent>(wall).Anchored, "the test wall is loose");
            em.System<SharedTransformSystem>().SetCoordinates(victim, em.GetComponent<TransformComponent>(director).Coordinates.Offset(new Vector2(0f, -0.3f)));
        });
        await pair.RunTicksSync(3); // the wall has to exist for the physics first
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.RightClick(director, victim));
            Assert.That(em.HasComponent<StunnedComponent>(victim), "no wall slam");
        });
        await pair.RunSeconds(6);
        await pair.Server.WaitAssertion(() =>
            Assert.That(a.Hands.EnumerateHands(target).Count(h => h.IsEmpty), Is.EqualTo(2), "the arm stays numb"));
    });

    [Test]
    public Task GoodTimingSnapsTheLimb() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, attacker = default;
        void Caught(TargetBodyPart picked)
        {
            attacker = a.Human(Front);
            a.Pick(director, picked);
            a.Rested(director);
            a.Fight.SetCatching(a.Skill(director), true);
            a.Hit(attacker, director);
        }

        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.None));

            Caught(TargetBodyPart.LeftArm);
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.CounterArmBar));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(a.Broken(attacker, BodyPartType.Arm, BodyPartSymmetry.Left), "the arm didn't snap");
            Assert.That(a.Broken(attacker, BodyPartType.Arm, BodyPartSymmetry.Right), Is.False);
            em.DeleteEntity(attacker);

            Caught(TargetBodyPart.RightLeg);
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.CounterLegSweep));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(a.Broken(attacker, BodyPartType.Leg, BodyPartSymmetry.Right), "the leg didn't snap");
            Assert.That(a.Down(attacker));
            em.DeleteEntity(attacker);

            Caught(TargetBodyPart.RightLeg);
        });

        // Late: still a sweep, nothing snaps.
        await pair.RunSeconds(1.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(a.Down(attacker), "no sweep");
            Assert.That(a.Broken(attacker, BodyPartType.Leg, BodyPartSymmetry.Right), Is.False, "snapped it without the timing");
            em.DeleteEntity(attacker);
            Caught(TargetBodyPart.LeftArm);
        });

        // Late with an arm: an arm bar, which breaks it after a moment.
        await pair.RunSeconds(1.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(em.HasComponent<CyberHostageComponent>(attacker), "no arm bar");
            Assert.That(a.Broken(attacker, BodyPartType.Arm, BodyPartSymmetry.Left), Is.False);
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Broken(attacker, BodyPartType.Arm, BodyPartSymmetry.Left), "the arm bar never breaks it");
            em.System<HostageSystem>().EndHold(director, attacker);
            em.DeleteEntity(attacker);
            Caught(TargetBodyPart.LeftArm);
        });

        // Far too late.
        await pair.RunSeconds(2.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.None));
            Assert.That(a.Fight.Grapple(a.Skill(director)), Is.False);
        });
    });

    [Test]
    public Task HoldsPinsAndReversals() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, target = default;
        await pair.Server.WaitAssertion(() =>
        {
            var pulling = em.System<PullingSystem>();
            var hostages = em.System<HostageSystem>();
            director = a.Director();
            target = a.Human(Front);

            // Pull, hold by the leg, sweep.
            a.Pick(director, TargetBodyPart.LeftLeg);
            Assert.That(pulling.TryStartPull(director, target));
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.Hold));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(em.GetComponent<CyberHostageComponent>(target).Part, Is.EqualTo(TargetBodyPart.LeftLeg));
            Assert.That(em.GetComponent<HostageButtonsComponent>(director).BreakAction, Is.Not.Null, "can't break a held leg anymore");
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.LegSweep));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(a.Down(target));
            Assert.That(em.HasComponent<CyberHostageComponent>(target), Is.False);

            // They're on the floor: pin.
            Assert.That(pulling.TryStartPull(director, target));
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.Pin));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(em.HasComponent<GroundPinnedComponent>(target));
        });

        // Longer than the knockdown was: only the pin keeps them there.
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Down(target), "they get up while pinned");
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.PinRelease));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(em.HasComponent<GroundPinnedComponent>(target), Is.False);
            Assert.That(em.HasComponent<GroundPinningComponent>(director), Is.False, "they can't walk after letting go");
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Down(target), Is.False, "they never get up");

            // Someone pulls them, then takes them hostage: turned around both times.
            var pulling = em.System<PullingSystem>();
            var hostages = em.System<HostageSystem>();
            var strong = a.Human(Front, "RPAugMuscleBoosterAdv");
            Assert.That(pulling.TryStartPull(strong, director));
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.Reversal));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(em.GetComponent<CyberHostageComponent>(strong).Holder, Is.EqualTo(director));
            hostages.EndHold(director, strong);

            Assert.That(pulling.TryStartPull(strong, director));
            Assert.That(hostages.TryTakeHostage(strong, director));
            Assert.That(a.Move(director), Is.EqualTo(GrappleMove.Reversal));
            Assert.That(a.Fight.Grapple(a.Skill(director)));
            Assert.That(em.HasComponent<CyberHostageComponent>(director), Is.False);
            Assert.That(em.GetComponent<CyberHostageComponent>(strong).Holder, Is.EqualTo(director));
            hostages.EndHold(director, strong);

            // The weaker one can't.
            var human = a.Human(new Vector2(5, 0), Reflexes);
            var puller = a.Human(new Vector2(5, -0.9f));
            Assert.That(pulling.TryStartPull(puller, human));
            Assert.That(a.Move(human), Is.EqualTo(GrappleMove.None));

            // Held by the chest: thrown into someone else, and both go down.
            var bystander = a.Human(new Vector2(0f, -3f));
            a.Pick(director, TargetBodyPart.Torso);
            Assert.That(hostages.ForceHostage(director, strong, TargetBodyPart.Torso));
            Assert.That(a.RightClick(director, bystander));
            Assert.That(em.HasComponent<CyberHostageComponent>(strong), Is.False, "didn't let go of them");
            target = bystander;
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() => Assert.That(a.Down(target), "whoever they crash into stays standing"));
    });

    [Test]
    public Task CloseGunshotsArePushedAside() => RunNow((em, a) =>
    {
        bool Pushed(EntityUid at, EntityUid shooter)
        {
            var bullet = a.Spawn("BulletPistol");
            var projectile = em.GetComponent<ProjectileComponent>(bullet);
            projectile.Shooter = shooter;
            var ev = new ProjectileDeflectAttemptEvent(bullet, projectile, false);
            em.EventBus.RaiseLocalEvent(at, ref ev);
            return ev.Deflected;
        }

        var director = a.Director();
        var near = a.Human(Front);
        var far = a.Human(new Vector2(0, -4));
        Assert.That(Pushed(director, near), Is.False, "with Catch off");
        a.Fight.SetCatching(a.Skill(director), true);
        Assert.That(Pushed(director, far), Is.False, "from far away");
        Assert.That(Pushed(director, near), "from touching distance");
        Assert.That(Pushed(director, near), "the rest of the same shotgun blast");
        a.Skill(director).Comp.LastShot = TimeSpan.FromSeconds(-10);
        Assert.That(Pushed(director, near), Is.False, "a second shot right after");

        var human = a.Human(new Vector2(5, 0), Reflexes);
        a.Fight.SetCatching(a.Skill(human), true);
        Assert.That(Pushed(human, a.Human(new Vector2(5, -0.9f))), Is.False, "combat reflexes push guns aside");
    });

    [Test]
    public Task StaminaWaitsWhileCatchIsOn() => Run(async (pair, em, a) =>
    {
        EntityUid on = default, off = default;
        await pair.Server.WaitAssertion(() =>
        {
            on = a.Director();
            off = a.Director();
            a.Tire(on, 200);
            a.Tire(off, 200);
            a.Fight.SetCatching(a.Skill(on), true);
        });
        await pair.RunSeconds(8);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(a.Tired(on), Is.EqualTo(200f).Within(0.5f), "stamina comes back with Catch on");
            Assert.That(a.Tired(off), Is.LessThan(185f), "stamina doesn't come back at all");
            a.Fight.SetCatching(a.Skill(on), false);
        });
        await pair.RunSeconds(6);
        await pair.Server.WaitAssertion(() => Assert.That(a.Tired(on), Is.LessThan(190f), "it never starts again"));
    });

    [Test]
    public Task HookBringsThemInHeld() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, target = default, other = default, human = default;
        var hooks = em.System<HookArmSystem>();
        Entity<HookArmComponent> Arm(EntityUid uid) => (uid, em.GetComponent<HookArmComponent>(uid));
        float Apart(EntityUid x, EntityUid y) => (em.System<SharedTransformSystem>().GetWorldPosition(x) - em.System<SharedTransformSystem>().GetWorldPosition(y)).Length();

        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            Assert.That(hooks.Fire(Arm(director), a.Human(new Vector2(-9, 0))), Is.False, "too far away");
            target = a.Human(new Vector2(0, -6));
            Assert.That(hooks.Fire(Arm(director), target));
            Assert.That(em.HasComponent<HookedComponent>(target));

            // 5 tiles for everyone else, and a wall stops it.
            human = a.Human(new Vector2(12, 0), "RPAugHookArmAdv");
            Assert.That(hooks.Fire(Arm(human), a.Human(new Vector2(12, -6))), Is.False, "further than 5 tiles");
            a.Spawn("WallSolid", new Vector2(14, 0));
            Assert.That(hooks.Fire(Arm(human), a.Human(new Vector2(16, 0))), Is.False, "through a wall");
            other = a.Human(new Vector2(12, -4));
            Assert.That(hooks.Fire(Arm(human), other));
        });
        // Hooked, but nothing pulls until they press Z (user, 2026-12-26).
        void PressZ(EntityUid uid)
        {
            var key = new UseHandKeyEvent();
            em.EventBus.RaiseLocalEvent(uid, ref key);
            Assert.That(key.Handled, "Z used the item in hand too");
        }
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Apart(director, target), Is.EqualTo(6f).Within(0.1f), "reeled in by itself");
            Assert.That(Apart(human, other), Is.EqualTo(4f).Within(0.1f), "reeled in by itself");
            PressZ(director);
            PressZ(human);
        });
        // Reeled in at the speed it says, not at once (user, 2026-12-26): half a second in, 2.5 and 2 tiles closer.
        await pair.RunSeconds(0.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Apart(director, target), Is.EqualTo(3.5f).Within(0.5f));
            Assert.That(Apart(human, other), Is.EqualTo(2f).Within(0.5f));
            Assert.That(em.HasComponent<CyberHostageComponent>(target), Is.False, "held before they arrived");
            PressZ(director); // and Z stops it
        });
        await pair.RunSeconds(0.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Apart(director, target), Is.EqualTo(3.5f).Within(0.6f), "Z didn't stop it");
            PressZ(director);
        });
        await pair.RunSeconds(1.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.TryGetComponent<CyberHostageComponent>(target, out var held) && held.Holder == director, "not held on arrival");
            Assert.That(em.HasComponent<HookedComponent>(target), Is.False, "the hook stays in");
            Assert.That(Arm(director).Comp.Hook, Is.Null);
            var after = new UseHandKeyEvent();
            em.EventBus.RaiseLocalEvent(director, ref after);
            Assert.That(after.Handled, Is.False, "Z doesn't use items any more");
            Assert.That(Apart(human, other), Is.LessThan(1.6f), "wasn't reeled in");
            Assert.That(em.HasComponent<CyberHostageComponent>(other), Is.False, "the augment holds people too");
        });
    });

    [Test]
    public Task HookCanBeStaked() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, target = default;
        var hooks = em.System<HookArmSystem>();
        var xforms = em.System<SharedTransformSystem>();
        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            target = a.Human(new Vector2(0, -3));
            var arm = (director, em.GetComponent<HookArmComponent>(director));
            Assert.That(hooks.Fire(arm, target));
            var hook = arm.Item2.Hook!.Value;
            Assert.That(hooks.Stake(arm, (hook, em.GetComponent<HookArmLineComponent>(hook)), em.GetComponent<TransformComponent>(director).Coordinates));
            Assert.That(arm.Item2.Hook, Is.Null, "the arm isn't free");
            xforms.SetCoordinates(target, em.GetComponent<TransformComponent>(target).Coordinates.Offset(new Vector2(0, -4)));
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            var apart = (xforms.GetWorldPosition(target) - xforms.GetWorldPosition(director)).Length();
            Assert.That(apart, Is.LessThan(3.2f), "they got away from the stake");
            Assert.That(em.HasComponent<HookedComponent>(target));
            em.DeleteEntity(em.GetComponent<HookedComponent>(target).Hook);
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<HookedComponent>(target), Is.False);
            Assert.That(em.EntityQuery<HookArmLineComponent>().Any(), Is.False);
        });
    });

    /// <summary>The Stake line button comes with the hook, stakes it at your feet and goes away again (user, 2026-12-26).</summary>
    [Test]
    public Task HookStakeButton() => Run(async (pair, em, a) =>
    {
        EntityUid director = default, target = default;
        HookArmComponent arm = default!;
        var actions = em.System<Content.Shared.Actions.SharedActionsSystem>();
        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            arm = em.GetComponent<HookArmComponent>(director);
            Assert.That(arm.StakeAction, Is.Null);
            target = a.Human(new Vector2(0, -5));
            Assert.That(em.System<HookArmSystem>().Fire((director, arm), target));
            var button = arm.StakeAction!.Value;
            Assert.That(actions.TryGetActionData(button, out var data));
            actions.PerformAction(director, null, button, data, new HookStakeActionEvent(), TimeSpan.Zero, false);
            Assert.That(em.GetComponent<HookArmLineComponent>(em.GetComponent<HookedComponent>(target).Hook).Stake, Is.Not.Null, "not staked");
            Assert.That(arm.Hook, Is.Null);
            Assert.That(arm.StakeAction, Is.Null, "the button stays");
        });
        await pair.RunTicksSync(5);
    });

    /// <summary>
    /// The whole way a player does it: Hook, click the ground, through the client's own click handling. Far away
    /// ground works too: the stake goes in as far that way as they can reach (user, 2026-12-26: "it won't let me").
    /// </summary>
    [Test]
    public async Task HookStakesWhereYouClick()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var cem = pair.Client.ResolveDependency<IEntityManager>();
        var a = new Arena(em, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
        EntityUid director = default, target = default;
        HookArmComponent arm = default!;
        await pair.Server.WaitAssertion(() =>
        {
            director = a.Director();
            arm = em.GetComponent<HookArmComponent>(director);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, director, true);
            target = a.Human(new Vector2(0, -5));
        });
        // The action bar only listens to clicks on the playing screen.
        await pair.Client.WaitPost(() => pair.Client.ResolveDependency<Robust.Client.State.IStateManager>()
            .RequestStateChange<Content.Client.Gameplay.GameplayState>());
        await pair.RunTicksSync(30);

        async Task Click(EntityUid? who, Vector2 offset)
        {
            var action = em.GetNetEntity(arm.Action!.Value);
            var where = em.GetNetCoordinates(em.GetComponent<TransformComponent>(director).Coordinates.Offset(offset));
            var on = who is { } uid ? em.GetNetEntity(uid) : NetEntity.Invalid;
            await pair.Client.WaitAssertion(() =>
            {
                var ui = pair.Client.ResolveDependency<Robust.Client.UserInterface.IUserInterfaceManager>()
                    .GetUIController<Content.Client.UserInterface.Systems.Actions.ActionUIController>();
                ui.MagicStartTargeting(cem.GetEntity(action));
                Assert.That(ui.SelectingTargetFor, Is.Not.Null, "the Hook button doesn't let you aim");
                var timing = pair.Client.ResolveDependency<Robust.Shared.Timing.IGameTiming>();
                var func = pair.Client.ResolveDependency<Robust.Client.Input.IInputManager>().NetworkBindMap.KeyFunctionID(Robust.Shared.Input.EngineKeyFunctions.Use);
                cem.System<Robust.Client.GameObjects.InputSystem>().HandleInputCommand(pair.Client.Session, Robust.Shared.Input.EngineKeyFunctions.Use,
                    new Robust.Shared.Input.ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction, func)
                    {
                        State = Robust.Shared.Input.BoundKeyState.Down,
                        Coordinates = cem.GetCoordinates(where),
                        Uid = cem.GetEntity(on),
                    });
                Assert.That(ui.SelectingTargetFor, Is.Null, "the click was thrown away");
                cem.System<Robust.Client.GameObjects.InputSystem>().HandleInputCommand(pair.Client.Session, Robust.Shared.Input.EngineKeyFunctions.Use,
                    new Robust.Shared.Input.ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction, func)
                    {
                        State = Robust.Shared.Input.BoundKeyState.Up,
                        Coordinates = cem.GetCoordinates(where),
                    });
            });
            await pair.RunTicksSync(20);
        }

        await Click(target, new Vector2(0, -5));
        Assert.That(arm.Hook, Is.Not.Null, "didn't hook them");
        await Click(null, new Vector2(4, 0)); // further than the reach of 2
        await pair.Server.WaitAssertion(() =>
        {
            var line = em.GetComponent<HookArmLineComponent>(em.GetComponent<HookedComponent>(target).Hook);
            Assert.That(line.Stake, Is.Not.Null, "the ground click did nothing");
            var xforms = em.System<SharedTransformSystem>();
            var off = xforms.GetWorldPosition(line.Stake!.Value) - xforms.GetWorldPosition(director);
            Assert.That(off.X, Is.InRange(1f, 2.1f), $"the stake went to {off}");
            Assert.That(arm.Hook, Is.Null, "the arm isn't free");
        });
        await pair.CleanReturnAsync();
    }
}
