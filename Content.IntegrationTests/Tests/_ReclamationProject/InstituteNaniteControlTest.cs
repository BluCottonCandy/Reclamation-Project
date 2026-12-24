// #Reclamation Project - nanite control tests.
#nullable enable
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared._ReclamationProject.Institute.Nanites;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Damage;
using Content.Shared.Mind;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>The Director and Division Heads switch healing nanites off and on, only for people below them (user, 2026-12-23).</summary>
[TestFixture]
public sealed class InstituteNaniteControlTest
{
    [Test]
    public async Task OnlyPeopleBelowYou()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var uplink = em.System<InstituteUplinkSystem>();
            EntityUid Staff(string mob, string job)
            {
                var body = em.SpawnEntity(mob, map.GridCoords);
                em.EnsureComponent<Content.Shared.NPC.Components.NpcFactionMemberComponent>(body);
                em.System<Content.Shared.NPC.Systems.NpcFactionSystem>().AddFaction(body, "Institute");
                var minds = em.System<SharedMindSystem>();
                var mind = minds.CreateMind(null);
                minds.TransferTo(mind, body);
                em.EnsureComponent<InstituteMemberComponent>(mind).Job = job;
                return body;
            }
            bool On(EntityUid uid) => em.GetComponent<NaniteRepairComponent>(uid).Enabled;

            var director = Staff("MobInstituteDirector", InstituteUplinkSystem.Director);
            var undercover = Staff("MobInstituteDirector", "Wastelander"); // the Director race in another job
            var secretary = Staff("MobAugmentedHuman", InstituteUplinkSystem.Secretary);
            var adjudicator = Staff("MobAugmentedHuman", InstituteUplinkSystem.Adjudicator);
            var head = Staff("MobAugmentedHuman", InstituteUplinkSystem.DivisionHead);
            var otherHead = Staff("MobAugmentedHuman", InstituteUplinkSystem.DivisionHead);
            var elite = Staff("MobCourser", InstituteUplinkSystem.X9);
            var synth = Staff("MobGen3Synth", "Wastelander");
            var all = new[] { director, undercover, secretary, adjudicator, head, otherHead, elite, synth };

            // Who may switch off whom.
            foreach (var viewer in all)
            foreach (var target in all)
            {
                var allowed = viewer != target &&
                              (viewer == director || viewer == undercover ? target != director && target != undercover
                                  : (viewer == head || viewer == otherHead) && (target == elite || target == synth));
                Assert.That(uplink.SetNanites(viewer, target, false), Is.EqualTo(allowed), $"{em.ToPrettyString(viewer)} -> {em.ToPrettyString(target)}");
                Assert.That(On(target), Is.EqualTo(!allowed));
                if (allowed)
                    Assert.That(uplink.SetNanites(viewer, target, true), "couldn't switch them back on");
            }

            // A Head can't undo the Director, the Director can undo a Head, and nobody can do their own.
            Assert.That(uplink.SetNanites(director, elite, false));
            Assert.That(uplink.SetNanites(head, elite, true), Is.False, "a Head undid the Director");
            Assert.That(uplink.SetNanites(elite, elite, true), Is.False, "switched their own back on");
            Assert.That(uplink.SetNanites(undercover, elite, true), "another Director couldn't switch them on");
            Assert.That(uplink.SetNanites(head, elite, false) && uplink.SetNanites(otherHead, elite, true), "another Head couldn't switch them on");
            Assert.That(uplink.SetNanites(head, synth, false) && uplink.SetNanites(director, synth, true), "the Director couldn't undo a Head");

            // The list only has people you can switch, so a Head never sees a Director in it.
            Assert.That(uplink.NaniteSubjects(head), Does.Contain(elite).And.Contain(synth).And.Not.Contain(director).And.Not.Contain(undercover).And.Not.Contain(secretary));
            Assert.That(uplink.NaniteSubjects(director), Does.Contain(head).And.Contain(secretary).And.Not.Contain(undercover));
            Assert.That(uplink.NaniteSubjects(secretary), Is.Empty);
            foreach (var uid in all)
                em.DeleteEntity(uid);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SwitchedOffMeansNoHealing()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var system = em.System<Content.Server._ReclamationProject.Institute.Nanites.NaniteRepairSystem>();
        EntityUid synth = default;
        float Damage() => em.GetComponent<DamageableComponent>(synth).TotalDamage.Float();
        float hurt = 0;
        await server.WaitPost(() =>
        {
            synth = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            var nanites = em.GetComponent<NaniteRepairComponent>(synth);
            nanites.Delay = TimeSpan.Zero;
            nanites.HealPerSecond = 2;
            system.SetEnabled((synth, nanites), false, 4);
            em.System<DamageableSystem>().TryChangeDamage(synth, new DamageSpecifier { DamageDict = { ["Heat"] = 60 } }, ignoreResistances: true);
            hurt = Damage();
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(hurt, Is.GreaterThan(30));
            Assert.That(Damage(), Is.EqualTo(hurt).Within(1f), "healed while switched off");
            system.SetEnabled((synth, em.GetComponent<NaniteRepairComponent>(synth)), true, 4);
        });
        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(Damage(), Is.LessThan(hurt - 2), "didn't start healing again");
            Assert.That(Damage(), Is.GreaterThan(hurt - 14), "healed for the time they were off");
        });
        await pair.CleanReturnAsync();
    }
}
