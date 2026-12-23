using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Bed.Sleep;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Mind;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the Director's kill switch (user, 2026-12-21): only the Director can use it, only on
/// Gen 3 Synths, Coursers and Augmented Humans. The target falls asleep and is relayed alone onto the chosen pad.
/// Also: the Director race takes no radiation damage.
/// </summary>
[TestFixture]
public sealed class InstituteKillSwitchTest
{
    [Test]
    public async Task OnlyTheDirectorCanShutDownSynths()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var uplink = em.System<InstituteUplinkSystem>();
            var minds = em.System<SharedMindSystem>();
            var overwatch = em.System<InstituteOverwatchSystem>();
            var xform = em.System<SharedTransformSystem>();

            (EntityUid Body, Entity<InstituteOverwatchComponent> Implant) Staff(string mob, string job)
            {
                var body = em.SpawnEntity(mob, map.GridCoords);
                var implant = uplink.GiveUplink(body, 0)!.Value;
                var mind = minds.CreateMind(null);
                minds.TransferTo(mind, body);
                em.EnsureComponent<InstituteMemberComponent>(mind).Job = job;
                return (body, (implant, em.GetComponent<InstituteOverwatchComponent>(implant)));
            }

            var director = Staff("MobInstituteDirector", InstituteUplinkSystem.Director);
            var head = Staff("MobInstituteHuman", InstituteUplinkSystem.DivisionHead);

            var pad = em.SpawnEntity("InstituteRelayPad", new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f)));
            var away = new EntityCoordinates(map.Grid, new Vector2(0.5f, 6.5f));
            var synth = em.SpawnEntity("MobGen3Synth", away);
            var courser = em.SpawnEntity("MobCourser", away);
            var augmented = em.SpawnEntity("MobAugmentedHuman", away);
            var human = em.SpawnEntity("MobHuman", away);
            var instituteHuman = em.SpawnEntity("MobInstituteHuman", away);

            Assert.That(overwatch.CanKillSwitch(synth) && overwatch.CanKillSwitch(courser) && overwatch.CanKillSwitch(augmented),
                "the kill switch doesn't cover Gen 3 Synths, Coursers and Augmented Humans");
            Assert.That(overwatch.CanKillSwitch(human), Is.False, "a normal human has a kill switch");
            Assert.That(overwatch.CanKillSwitch(instituteHuman), Is.False, "an Institute Human has a kill switch");
            Assert.That(overwatch.CanKillSwitch(director.Body), Is.False, "the Director has a kill switch");

            // A Division Head can't use it.
            Assert.That(overwatch.KillSwitch(head.Implant, synth, pad), Is.False, "a Division Head used the kill switch");
            Assert.That(em.HasComponent<ForcedSleepingComponent>(synth), Is.False);

            // The synth is dragging a human: the human stays behind.
            Assert.That(em.System<PullingSystem>().TryStartPull(synth, human), "couldn't start the pull");
            Assert.That(overwatch.KillSwitch(director.Implant, synth, pad), "the Director's kill switch failed");
            var padPos = xform.GetWorldPosition(pad);
            Assert.That((xform.GetWorldPosition(synth) - padPos).Length(), Is.LessThan(0.6f), "the synth didn't land on the pad");
            Assert.That((xform.GetWorldPosition(human) - padPos).Length(), Is.GreaterThan(3f), "the dragged human came along");
            Assert.That(em.HasComponent<ForcedSleepingComponent>(synth), "the synth wasn't shut down");

            // Turning them back on: only a Director, and only after the kill switch (user, 2026-12-23).
            Assert.That(overwatch.IsShutDown(synth), "the synth isn't listed as shut down");
            Assert.That(overwatch.TurnOn(head.Body, synth), Is.False, "a Division Head turned a synth on");
            Assert.That(overwatch.TurnOn(director.Body, synth), "the Director couldn't turn the synth on");
            Assert.That(em.HasComponent<ForcedSleepingComponent>(synth) || em.HasComponent<SleepingComponent>(synth), Is.False, "the synth is still asleep");
            Assert.That(overwatch.IsShutDown(synth), Is.False);
            Assert.That(overwatch.TurnOn(director.Body, synth), Is.False, "turned on somebody who is awake");
            Assert.That(overwatch.KillSwitch(director.Implant, synth, pad), "couldn't shut the synth down again");

            Assert.That(overwatch.KillSwitch(director.Implant, human, pad), Is.False, "the kill switch worked on a normal human");

            // The powers are on the race: a Director-race person in another job still has them (user, 2026-12-21).
            var otherDirector = Staff("MobInstituteDirector", "InstituteSecurity");
            Assert.That(overwatch.IsDirector(otherDirector.Body), "the Director race doesn't count as a Director");
            Assert.That(overwatch.CanHear(otherDirector.Implant) && overwatch.IsHead(otherDirector.Implant), "the Director race has no Overwatch powers");
            Assert.That(overwatch.KillSwitch(otherDirector.Implant, courser, pad), "the Director race can't use the kill switch");
            // But one Director can't shut down another.
            Assert.That(overwatch.KillSwitch(director.Implant, otherDirector.Body, pad), Is.False, "a Director shut down another Director");
            Assert.That(overwatch.KillSwitch(otherDirector.Implant, director.Body, pad), Is.False, "a Director shut down the Director");
            Assert.That(em.HasComponent<ForcedSleepingComponent>(director.Body) || em.HasComponent<ForcedSleepingComponent>(otherDirector.Body), Is.False);

            // The Kill switch button on the Director race: always there, no Overwatch needed (user, 2026-12-21).
            var button = em.System<Content.Server._ReclamationProject.Institute.Director.DirectorKillSwitchSystem>();
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Institute.Director.DirectorKillSwitchComponent>(director.Body),
                "the Director race has no Kill switch button");
            Assert.That(em.GetComponent<Content.Shared._ReclamationProject.Institute.Director.DirectorKillSwitchComponent>(director.Body).Action,
                Is.Not.Null, "the Kill switch button isn't on the action bar");
            var listed = button.Targets().Select(t => em.GetEntity(t.Target)).ToList();
            Assert.That(listed, Does.Contain(augmented), "the Kill switch window doesn't list the Augmented Human");
            Assert.That(listed, Does.Not.Contain(human).And.Not.Contain(instituteHuman).And.Not.Contain(director.Body).And.Not.Contain(otherDirector.Body));
            Assert.That(overwatch.KillSwitch(director.Body, augmented, pad), "the Kill switch button failed");
            Assert.That(em.HasComponent<ForcedSleepingComponent>(augmented), "the Augmented Human wasn't shut down");
            Assert.That(overwatch.KillSwitch(head.Body, synth, pad), Is.False, "a Division Head used the Kill switch button");

            // A Director-race player with no Institute job still gets an uplink (and so Overwatch).
            var wanderer = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            var wandererMind = minds.CreateMind(null);
            minds.TransferTo(wandererMind, wanderer);
            uplink.EnsureSynthUplinks();
            Assert.That(uplink.FindImplant(wanderer), Is.Not.Null, "the Director race got no uplink outside the Institute");

            // Augments: the Director race starts with 18 points and holds 6 arm augments (user, 2026-12-21).
            var cyber = em.System<Content.Server._ReclamationProject.Cyberware.CyberwareSystem>();
            Assert.That(cyber.StartingCapacity(director.Body), Is.EqualTo(18), "the Director race doesn't start with 18 augment points");
            Assert.That(cyber.HardLimit(director.Body, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Arm), Is.EqualTo(6), "the Director race doesn't hold 6 arm augments");
            Assert.That(cyber.HardLimit(augmented, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Arm), Is.EqualTo(4), "Augmented Humans got the extra arm slot");
            Assert.That(cyber.StartingCapacity(augmented), Is.EqualTo(12));
            Assert.That(Content.Shared._ReclamationProject.Cyberware.CyberBodyComponent.MaxExpanderDoses, Is.EqualTo(4));

            // Director's eyes: advanced cyber eyes + sees invisible people. Knockout drugs don't work on them (user, 2026-12-22).
            foreach (var comp in new[] { typeof(Content.Shared.Overlays.Switchable.NightVisionComponent), typeof(Content.Shared.Overlays.Switchable.ThermalVisionComponent),
                         typeof(Content.Server.Flash.Components.FlashImmunityComponent), typeof(Content.Shared._ReclamationProject.Institute.Director.SeeStealthComponent),
                         typeof(Content.Shared._ReclamationProject.Institute.Director.DrugResistanceComponent) })
                Assert.That(em.HasComponent(director.Body, comp), $"the Director race is missing {comp.Name}");
            Assert.That(em.GetComponent<Content.Shared.Movement.Components.ContentEyeComponent>(director.Body).MaxZoom.X, Is.GreaterThanOrEqualTo(1.5f), "the Director can't zoom out further");
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Institute.Director.SeeStealthComponent>(augmented), Is.False, "Augmented Humans see invisible people");

            var sleepEffect = new Content.Server.EntityEffects.Effects.StatusEffects.GenericStatusEffect
                { Key = "ForcedSleep", Component = "ForcedSleeping", Time = 10f, Refresh = false };
            var nocturine = server.ResolveDependency<IPrototypeManager>().Index<Content.Shared.Chemistry.Reagent.ReagentPrototype>("Nocturine");
            var drugged = em.SpawnEntity("MobHuman", map.GridCoords);
            var statusSys = em.System<Content.Shared.StatusEffect.StatusEffectsSystem>();
            foreach (var who in new[] { director.Body, drugged })
                sleepEffect.Effect(new Content.Shared.EntityEffects.EntityEffectReagentArgs(who, em, null, null, 1, nocturine, null, 1));
            Assert.That(statusSys.TryGetTime(director.Body, "ForcedSleep", out _), Is.False, "nocturine put the Director to sleep");
            Assert.That(statusSys.TryGetTime(drugged, "ForcedSleep", out _), "nocturine didn't put the human to sleep");

            // 80% poison resistance, for reagents too: those ignore normal resistances (user, 2026-12-22).
            var damageable = em.System<DamageableSystem>();
            var poison = new DamageSpecifier(server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Poison"), 50);
            damageable.TryChangeDamage(director.Body, poison, ignoreResistances: true);
            Assert.That(em.GetComponent<DamageableComponent>(director.Body).Damage.DamageDict["Poison"].Float(), Is.EqualTo(10f).Within(0.1f), "the Director doesn't block 80% of poison");
            Assert.That(poison.DamageDict["Poison"].Float(), Is.EqualTo(50f), "the resistance changed the caller's damage");
            damageable.SetAllDamage(director.Body, em.GetComponent<DamageableComponent>(director.Body), 0);

            // The Director race takes no radiation damage.
            var rads = new DamageSpecifier(server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Radiation"), 50);
            damageable.TryChangeDamage(director.Body, rads);
            Assert.That(em.GetComponent<DamageableComponent>(director.Body).TotalDamage.Float(), Is.EqualTo(0f), "the Director took radiation damage");
        });

        await pair.CleanReturnAsync();
    }
}
