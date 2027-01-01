using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.CloseCombat;
using Content.Server._ReclamationProject.Hostage;
using Content.Server._ReclamationProject.Powers;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Powers;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Roles;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project (user, 2026-12-25): relay step, threat sense, command voice, mind read, shock skin and the weaker versions.</summary>
[TestFixture]
public sealed class PowersTest
{
    private const string Gun = "N14WeaponPistol9mm";

    private static async Task Run(Func<Pair.TestPair, IEntityManager, EntityCoordinates, Task> test)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitPost(() =>
        {
            // A floor to stand on: 12 x 3 tiles.
            for (var x = -6; x <= 6; x++)
                for (var y = -1; y <= 1; y++)
                    em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
        });
        await test(pair, em, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
        await pair.CleanReturnAsync();
    }

    private static Task RunNow(Action<IEntityManager, EntityCoordinates> test) =>
        Run((pair, em, at) => pair.Server.WaitAssertion(() => test(em, at)));

    private static EntityUid Fighter(IEntityManager em, string proto, EntityCoordinates at, string augment = null)
    {
        var uid = em.SpawnEntity(proto, at);
        if (augment != null)
            em.System<SharedSubdermalImplantSystem>().AddImplant(uid, augment);
        em.System<SharedCombatModeSystem>().SetInCombatMode(uid, true);
        return uid;
    }

    private static EntityUid Give(IEntityManager em, EntityUid uid, string proto)
    {
        var item = em.SpawnEntity(proto, em.GetComponent<TransformComponent>(uid).Coordinates);
        Assert.That(em.System<SharedHandsSystem>().TryPickup(uid, item, checkActionBlocker: false), proto);
        return item;
    }

    private static bool RightClick(IEntityManager em, EntityUid user, EntityUid target)
    {
        var melee = em.System<SharedMeleeWeaponSystem>();
        Assert.That(melee.TryGetWeapon(user, out var weapon, out var comp));
        comp.NextAttack = TimeSpan.Zero;
        return melee.AttemptDisarmAttack(user, weapon, comp, target);
    }

    private static void Punch(IEntityManager em, EntityUid user, EntityUid target)
    {
        var melee = em.System<SharedMeleeWeaponSystem>();
        Assert.That(melee.TryGetWeapon(user, out var weapon, out var comp));
        comp.NextAttack = TimeSpan.Zero;
        Assert.That(melee.AttemptLightAttack(user, weapon, comp, target));
    }

    private static float Hurt(IEntityManager em, EntityUid uid, string type = null) => type == null
        ? em.GetComponent<DamageableComponent>(uid).TotalDamage.Float()
        : em.GetComponent<DamageableComponent>(uid).Damage.DamageDict.TryGetValue(type, out var hurt) ? hurt.Float() : 0f;

    [Test]
    public Task WhoHasWhat() => RunNow((em, at) =>
    {
        var director = em.SpawnEntity("MobInstituteDirector", at);
        var step = em.GetComponent<RelayStepComponent>(director);
        Assert.That((step.Range, step.Recharge.TotalSeconds, step.Action != null), Is.EqualTo((5f, 15d, true)));
        Assert.That(em.GetComponent<ThreatSenseComponent>(director).Arrows);
        Assert.That(em.GetComponent<CommandVoiceComponent>(director).Speed, Is.EqualTo(1.2f));
        Assert.That(em.GetComponent<MindReadComponent>(director).NameOnly, Is.False);
        Assert.That(em.HasComponent<ShockSkinComponent>(director), Is.False, "shock skin is not a Director power");

        var courser = em.SpawnEntity("MobCourser", at);
        step = em.GetComponent<RelayStepComponent>(courser);
        Assert.That((step.Range, step.Recharge.TotalSeconds), Is.EqualTo((3f, 45d)));
        var skill = em.GetComponent<CloseCombatComponent>(courser);
        Assert.That((skill.Skill.Master, skill.Skill.CatchCost, skill.Skill.DisarmCost), Is.EqualTo((false, 60f, 45f)));
        Assert.That(skill.CatchAction, Is.Not.Null, "Coursers have the Catch button");
        Assert.That(skill.GrappleAction, Is.Null, "but not Grapple");

        // Combat reflexes are better than what a Courser is born with, and taking them out gives the old skill back.
        var implant = em.System<SharedSubdermalImplantSystem>().AddImplant(courser, "RPAugCombatReflexesAdv")!.Value;
        Assert.That((skill.Skill.CatchCost, skill.Skill.HitStamina, skill.GrappleAction != null), Is.EqualTo((40f, 10f, true)));
        em.DeleteEntity(implant);
        em.System<CloseCombatSystem>().RefreshSkill(courser);
        Assert.That((em.GetComponent<CloseCombatComponent>(courser).Skill.CatchCost, em.GetComponent<CloseCombatComponent>(courser).GrappleAction == null),
            Is.EqualTo((60f, true)));

        foreach (var normal in new[] { "MobHuman", "MobAugmentedHuman", "MobGen3Synth", "MobInstituteHuman" })
        {
            var uid = em.SpawnEntity(normal, at);
            Assert.That(em.HasComponent<RelayStepComponent>(uid) || em.HasComponent<CommandVoiceComponent>(uid)
                || em.HasComponent<MindReadComponent>(uid) || em.HasComponent<ThreatSenseComponent>(uid) || em.HasComponent<CloseCombatComponent>(uid), Is.False, normal);
        }
    });

    [Test]
    public Task JobsGiveTheWeakerOnes() => RunNow((em, at) =>
    {
        var protos = IoCManager.Resolve<IPrototypeManager>();
        void Equip(EntityUid uid, string job)
        {
            foreach (var special in protos.Index<JobPrototype>(job).Special.OfType<AddMissingComponentSpecial>())
                special.AfterEquip(uid);
        }

        var head = em.SpawnEntity("MobInstituteHuman", at);
        Equip(head, "InstituteDivisionHead");
        var voice = em.GetComponent<CommandVoiceComponent>(head);
        Assert.That((voice.Range, voice.Speed, voice.DamageTaken, voice.Duration.TotalSeconds, voice.Action != null), Is.EqualTo((5f, 1.1f, 0.9f, 10d, true)));

        var handler = em.SpawnEntity("MobInstituteHuman", at);
        Equip(handler, "InstituteSRBHandler");
        var read = em.GetComponent<MindReadComponent>(handler);
        Assert.That((read.NameOnly, read.Time.TotalSeconds), Is.EqualTo((true, 8d)));

        // A Director can take any job, and never gets worse at it.
        var director = em.SpawnEntity("MobInstituteDirector", at);
        Equip(director, "InstituteDivisionHead");
        Equip(director, "InstituteSRBHandler");
        Assert.That(em.GetComponent<CommandVoiceComponent>(director).Speed, Is.EqualTo(1.2f));
        Assert.That(em.GetComponent<MindReadComponent>(director).NameOnly, Is.False);
    });

    [Test]
    public Task RelayStepNeedsAFreeSpotInSight() => RunNow((em, at) =>
    {
        var powers = em.System<PowersSystem>();
        var xform = em.System<SharedTransformSystem>();
        var director = em.SpawnEntity("MobInstituteDirector", at);
        Entity<RelayStepComponent> step = (director, em.GetComponent<RelayStepComponent>(director));
        float X() => em.GetComponent<TransformComponent>(director).Coordinates.X;

        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(6, 0))), Is.False, "too far");
        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(0, 4))), Is.False, "no floor there");
        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(4, 0))), Is.True);
        Assert.That(X(), Is.EqualTo(at.X + 4).Within(0.01f));
        Assert.That(powers.TryRelayStep(step, at), Is.True);

        var wall = em.SpawnEntity("WallSolid", at.Offset(new Vector2(2, 0)));
        Assert.That(em.GetComponent<TransformComponent>(wall).Anchored);
        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(2, 0))), Is.False, "into a wall");
        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(4, 0))), Is.False, "through a wall");

        // Someone dragging you is left with nothing. Whoever has you hostage keeps you.
        var other = em.SpawnEntity("MobHuman", at.Offset(new Vector2(-0.7f, 0)));
        Assert.That(em.System<PullingSystem>().TryStartPull(other, director), Is.True);
        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(-4, 0))), Is.True);
        Assert.That(em.GetComponent<PullableComponent>(director).Puller, Is.Null);
        xform.SetCoordinates(director, at);
        Assert.That(em.System<HostageSystem>().ForceHostage(other, director, TargetBodyPart.Torso), Is.True);
        Assert.That(powers.TryRelayStep(step, at.Offset(new Vector2(-4, 0))), Is.False, "held");
    });

    /// <summary>Pressing the buttons starts the whole recharge (it didn't, found in a play-test 2026-12-26).</summary>
    [Test]
    public Task ButtonsRecharge() => RunNow((em, at) =>
    {
        var actions = em.System<Content.Shared.Actions.SharedActionsSystem>();
        var now = pairTime(em);
        var director = em.SpawnEntity("MobInstituteDirector", at);
        em.SpawnEntity("MobGen3Synth", at.Offset(new Vector2(2, 0)));

        void Use(EntityUid? id, Content.Shared.Actions.BaseActionEvent ev, double seconds)
        {
            Assert.That(actions.TryGetActionData(id, out var action), Is.True);
            ev.Performer = director;
            actions.PerformAction(director, null, id!.Value, action, ev, now, false);
            Assert.That(ev.Handled, Is.True);
            Assert.That(action!.Cooldown?.End - now, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
        }

        Use(em.GetComponent<RelayStepComponent>(director).Action, new RelayStepActionEvent { Target = at.Offset(new Vector2(-3, 0)) }, 15);
        Use(em.GetComponent<CommandVoiceComponent>(director).Action, new CommandVoiceActionEvent(), 60);
    });

    [Test]
    public Task ThreatSenseSeesGunsPointedAtYou() => RunNow((em, at) =>
    {
        var powers = em.System<PowersSystem>();
        var xform = em.System<SharedTransformSystem>();
        var me = em.SpawnEntity("MobInstituteDirector", at);
        var them = Fighter(em, "MobHuman", at.Offset(new Vector2(5, 0)));
        void Face(Vector2 dir) => xform.SetWorldRotation(them, dir.ToWorldAngle());

        Face(new Vector2(-1, 0));
        Assert.That(powers.AimingAt(me, 12), Is.Empty, "no gun");
        Give(em, them, Gun);
        Assert.That(powers.AimingAt(me, 12), Is.EquivalentTo(new[] { them }));
        Assert.That(powers.AimingAt(me, 4), Is.Empty, "out of range");

        em.System<SharedCombatModeSystem>().SetInCombatMode(them, false);
        Assert.That(powers.AimingAt(me, 12), Is.Empty, "gun lowered");
        em.System<SharedCombatModeSystem>().SetInCombatMode(them, true);

        Face(new Vector2(1, 0));
        Assert.That(powers.AimingAt(me, 12), Is.Empty, "aiming the other way");

        // A player's body only faces 4 ways, so what their own game says about the gun counts.
        var aim = em.EnsureComponent<GunAimComponent>(them);
        aim.At = pairTime(em);
        aim.Angle = new Vector2(-1, 0).ToWorldAngle();
        Assert.That(powers.AimingAt(me, 12), Has.Count.EqualTo(1));
        aim.Angle = new Vector2(-1, 0.4f).ToWorldAngle();
        Assert.That(powers.AimingAt(me, 12), Is.Empty, "aiming past you");
        aim.Angle = new Vector2(-1, 0).ToWorldAngle();

        var between = em.SpawnEntity("MobHuman", at.Offset(new Vector2(3, 0)));
        Assert.That(powers.AimingAt(me, 12), Has.Count.EqualTo(1), "a person between doesn't hide it");
        em.DeleteEntity(between);

        em.SpawnEntity("WallSolid", at.Offset(new Vector2(2, 0)));
        Assert.That(powers.AimingAt(me, 12), Is.Empty, "a wall between");
    });

    private static TimeSpan pairTime(IEntityManager em) => IoCManager.Resolve<Robust.Shared.Timing.IGameTiming>().CurTime;

    [Test]
    public async Task CommandVoiceSpeedsUpSynths()
    {
        await Run(async (pair, em, at) =>
        {
            EntityUid synth = default;
            float before = 0;
            float Speed() => em.GetComponent<MovementSpeedModifierComponent>(synth).CurrentSprintSpeed;
            await pair.Server.WaitAssertion(() =>
            {
                var powers = em.System<PowersSystem>();
                var director = em.SpawnEntity("MobInstituteDirector", at);
                Entity<CommandVoiceComponent> voice = (director, em.GetComponent<CommandVoiceComponent>(director));
                Assert.That(powers.Command(voice), Is.EqualTo(0), "nobody to command");

                synth = em.SpawnEntity("MobGen3Synth", at.Offset(new Vector2(2, 0)));
                var human = em.SpawnEntity("MobHuman", at.Offset(new Vector2(-2, 0)));
                before = Speed();
                voice.Comp.Duration = TimeSpan.FromSeconds(1);
                Assert.That(powers.Command(voice), Is.EqualTo(1));
                Assert.That(em.HasComponent<CommandedComponent>(human), Is.False);
                Assert.That(Speed(), Is.EqualTo(before * 1.2f).Within(0.01f));

                // A weaker voice doesn't take the strong one away.
                var weak = em.EnsureComponent<CommandVoiceComponent>(human);
                weak.Speed = 1.1f;
                powers.Command((human, weak));
                Assert.That(em.GetComponent<CommandedComponent>(synth).Speed, Is.EqualTo(1.2f));

                var twin = em.SpawnEntity("MobGen3Synth", at.Offset(new Vector2(40, 0)));
                var hit = new DamageSpecifier { DamageDict = { ["Heat"] = 20 } };
                em.System<DamageableSystem>().TryChangeDamage(synth, hit);
                em.System<DamageableSystem>().TryChangeDamage(twin, hit);
                Assert.That(Hurt(em, synth), Is.EqualTo(Hurt(em, twin) * 0.8f).Within(0.1f));
            });
            await pair.RunSeconds(2);
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.HasComponent<CommandedComponent>(synth), Is.False);
                Assert.That(Speed(), Is.EqualTo(before).Within(0.3f));
            });
        });
    }

    [Test]
    public Task MindReadOnlyWorksOnTheKnockedOut() => RunNow((em, at) =>
    {
        var powers = em.System<PowersSystem>();
        var target = em.SpawnEntity("MobHuman", at);
        em.System<MetaDataSystem>().SetEntityName(target, "Nick Valentine");
        Assert.That(powers.CanRead(target), Is.False, "awake");
        em.System<MobStateSystem>().ChangeMobState(target, MobState.Critical);
        Assert.That(powers.CanRead(target), Is.True);
        Assert.That(powers.Read(target, true), Does.Contain("Nick Valentine").And.Not.Contain("Job"));
        Assert.That(powers.Read(target, false), Does.Contain("Nick Valentine").And.Contain("Job").And.Contain("Faction"));
        em.System<MobStateSystem>().ChangeMobState(target, MobState.Dead);
        Assert.That(powers.CanRead(target), Is.False, "dead");
    });

    [Test]
    public Task ShockSkinShocksWhoeverTouchesYou() => RunNow((em, at) =>
    {
        var me = Fighter(em, "MobHuman", at, "RPAugShockSkinAdv");
        var them = Fighter(em, "MobHuman", at.Offset(new Vector2(0.8f, 0)));
        var skin = em.GetComponent<ShockSkinComponent>(me);

        Punch(em, them, me);
        var shocked = Hurt(em, them, "Shock");
        Assert.That(shocked, Is.GreaterThan(5f));
        Assert.That(em.HasComponent<SlowedDownComponent>(them), "slowed");
        Punch(em, them, me);
        Assert.That(Hurt(em, them, "Shock"), Is.EqualTo(shocked), "still recharging");

        // Grabbing you: shocked, and they let go.
        skin.Next = TimeSpan.Zero;
        em.System<PullingSystem>().TryStartPull(them, me);
        Assert.That(Hurt(em, them, "Shock"), Is.GreaterThan(shocked));
        Assert.That(em.GetComponent<PullableComponent>(me).Puller, Is.Null, "let go");

        // Insulated gloves.
        var gloved = Fighter(em, "MobHuman", at.Offset(new Vector2(-0.8f, 0)));
        Assert.That(em.System<InventorySystem>().SpawnItemInSlot(gloved, "gloves", "ClothingHandsGlovesColorYellow", true, true), Is.True);
        skin.Next = TimeSpan.Zero;
        Punch(em, gloved, me);
        Assert.That(Hurt(em, gloved, "Shock"), Is.EqualTo(0));

        // The plain one: a small zap, no slowdown, and they keep hold of you.
        var plain = Fighter(em, "MobHuman", at.Offset(new Vector2(3, 0)), "RPAugShockSkin");
        var grabber = Fighter(em, "MobHuman", at.Offset(new Vector2(3.8f, 0)));
        Assert.That(em.System<PullingSystem>().TryStartPull(grabber, plain), Is.True);
        Assert.That(Hurt(em, grabber, "Shock"), Is.GreaterThan(0).And.LessThan(shocked));
        Assert.That(em.HasComponent<SlowedDownComponent>(grabber), Is.False);
        Assert.That(em.GetComponent<PullableComponent>(plain).Puller, Is.EqualTo(grabber));
    });

    [Test]
    public async Task MuscleBoosterDisarmsSlowlyAndNotGuns()
    {
        await Run(async (pair, em, at) =>
        {
            EntityUid me = default, them = default, knife = default;
            await pair.Server.WaitAssertion(() =>
            {
                me = Fighter(em, "MobHuman", at, "RPAugMuscleBooster");
                var skill = em.GetComponent<CloseCombatComponent>(me);
                Assert.That((skill.CatchAction, skill.GrappleAction), Is.EqualTo(((EntityUid?) null, (EntityUid?) null)), "no new buttons");
                Assert.That(em.System<HostageSystem>().CanTakeHostages(me), Is.False, "the plain one doesn't take hostages");

                var gunman = Fighter(em, "MobHuman", at.Offset(new Vector2(-0.8f, 0)));
                var gun = Give(em, gunman, Gun);
                RightClick(em, me, gunman);
                Assert.That(em.System<SharedHandsSystem>().IsHolding(me, gun), Is.False);
                em.DeleteEntity(gunman);

                them = Fighter(em, "MobHuman", at.Offset(new Vector2(0.8f, 0)));
                knife = Give(em, them, "CombatKnife");
                RightClick(em, me, them);
                Assert.That(em.System<SharedHandsSystem>().IsHolding(them, knife), "not at once");
            });
            await pair.RunSeconds(2);
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.System<SharedHandsSystem>().IsHolding(me, knife), Is.True);
                Assert.That(em.GetComponent<StaminaComponent>(me).StaminaDamage, Is.GreaterThan(0));
            });
        });
    }

    [Test]
    public Task TenStrengthSweepsAHeldLeg() => RunNow((em, at) =>
    {
        var hostages = em.System<HostageSystem>();
        var me = em.SpawnEntity("MobHuman", at);
        var stats = em.EnsureComponent<SpecialComponent>(me);
        Assert.That(em.System<SharedSpecialSystem>().TrySetBase(me, SpecialStat.Strength, 10, stats));
        var them = em.SpawnEntity("MobHuman", at.Offset(new Vector2(0.8f, 0)));

        Assert.That(hostages.ForceHostage(me, them, TargetBodyPart.RightArm), Is.True);
        Assert.That(em.GetComponent<HostageButtonsComponent>(me).SweepAction, Is.Null, "an arm can't be swept");
        hostages.EndHold(me, them);

        Assert.That(hostages.ForceHostage(me, them, TargetBodyPart.LeftLeg), Is.True);
        Assert.That(em.GetComponent<HostageButtonsComponent>(me).SweepAction, Is.Not.Null);
        em.EventBus.RaiseLocalEvent(me, new HostageSweepActionEvent { Performer = me });
        Assert.That(em.HasComponent<KnockedDownComponent>(them), Is.True);
        Assert.That(em.HasComponent<CyberHostageComponent>(them), Is.False, "let go");
    });
}
