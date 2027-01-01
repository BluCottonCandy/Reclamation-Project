using System.Collections.Generic;
using System.Numerics;
using Content.Server._ReclamationProject.Institute.Human;
using Content.Server._ReclamationProject.Institute.Relay;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Radio.Components;
using Content.Shared._ReclamationProject.Institute.Human;
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>Institute Humans have a relay in their head and ask for it and for the radio (user, 2026-12-23).</summary>
[TestFixture]
public sealed class InstituteHumanAccessTest
{
    [Test]
    public async Task RadioAndRelayNeedApproval()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid human = default, mind = default, staff = default, wastelander = default, director = default, directorImplant = default, pad = default;

        bool Radio(EntityUid uid) => em.TryGetComponent<IntrinsicRadioTransmitterComponent>(uid, out var t) && t.Channels.Contains("InstituteRadio")
                                     && em.TryGetComponent<ActiveRadioComponent>(uid, out var a) && a.Channels.Contains("InstituteRadio");
        bool Relay(EntityUid uid) => em.HasComponent<InstitutePadTravelerComponent>(uid);

        await server.WaitAssertion(() =>
        {
            var minds = em.System<SharedMindSystem>();
            var uplinks = em.System<InstituteUplinkSystem>();
            var away = new EntityCoordinates(map.Grid, new Vector2(0.2f, 0.2f));
            pad = em.SpawnEntity("InstituteRelayPad", new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f)));
            em.System<SharedTransformSystem>().AnchorEntity(pad);

            human = em.SpawnEntity("MobInstituteHuman", away);
            mind = minds.CreateMind(null).Owner;
            minds.TransferTo(mind, human);
            // Undercover in another faction's job: the relay must not fry them.
            em.System<NpcFactionSystem>().RemoveFaction(human, "Institute");

            staff = em.SpawnEntity("MobInstituteHuman", away);
            uplinks.GiveUplink(staff, 0);
            wastelander = em.SpawnEntity("MobHuman", away);

            director = em.SpawnEntity("MobInstituteDirector", away);
            directorImplant = uplinks.GiveUplink(director, 0)!.Value;
            minds.TransferTo(minds.CreateMind(null).Owner, director);
        });
        await pair.RunSeconds(2.5f);

        await server.WaitAssertion(() =>
        {
            var relays = em.System<InstituteRelaySystem>();
            var humans = em.System<InstituteHumanSystem>();
            var overwatch = em.System<InstituteOverwatchSystem>();
            var dir = (directorImplant, em.GetComponent<InstituteOverwatchComponent>(directorImplant));
            var comp = em.GetComponent<InstituteHumanComponent>(human);

            Assert.That(em.System<MobStateSystem>().IsAlive(human), "the relay fried an Institute Human");
            Assert.That(relays.HasRelayOrgan(human), "no relay in the head");
            Assert.That(Radio(human), Is.False, "radio without asking");
            Assert.That(Relay(human), Is.False, "relay without asking");
            Assert.That(comp.AskRadio, Is.Not.Null, "no button to ask for the radio");
            Assert.That(comp.AskRelay, Is.Not.Null, "no button to ask for the relay");
            Assert.That(Radio(staff), "an Institute job lost its radio");
            Assert.That(em.GetComponent<InstituteHumanComponent>(staff).AskRadio, Is.Null, "asks for a radio they already have");

            Assert.That(humans.Ask(human, InstituteAccessKind.Radio, "  "), Is.False, "asked without a reason");
            Assert.That(humans.Ask(wastelander, InstituteAccessKind.Radio, "let me in"), Is.False, "a normal human asked");
            Assert.That(humans.Ask(human, InstituteAccessKind.Radio, "I have news"), "can't ask for the radio");
            Assert.That(humans.Ask(human, InstituteAccessKind.Radio, "again"), Is.False, "asked twice");
            Assert.That(humans.Ask(human, InstituteAccessKind.Relay, "I need to report"), "can't ask for the relay");
            Assert.That(humans.Requests(), Has.Count.EqualTo(2));

            // Somebody with Overwatch who isn't a Director or Head can't answer.
            var staffImplant = em.System<InstituteUplinkSystem>().GiveUplink(staff, 0)!.Value;
            Assert.That(overwatch.DecideAccess((staffImplant, em.GetComponent<InstituteOverwatchComponent>(staffImplant)), mind, true, InstituteAccessKind.Radio), Is.False);

            Assert.That(overwatch.DecideAccess(dir, mind, true, InstituteAccessKind.Radio), "the Director can't approve");
            Assert.That(Radio(human), "approved, but no radio");
            Assert.That(Relay(human), Is.False, "the radio also unlocked the relay");
            Assert.That(comp.AskRadio, Is.Null, "still has the ask button");
            Assert.That(overwatch.DecideAccess(dir, mind, true, InstituteAccessKind.Relay), "the Director can't approve the relay");
            Assert.That(Relay(human), "approved, but no relay");
        });
        await pair.RunSeconds(2.5f);

        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            var dir = (directorImplant, em.GetComponent<InstituteOverwatchComponent>(directorImplant));
            Assert.That(Radio(human) && Relay(human), "the approval didn't last");
            Assert.That(overwatch.DecideAccess(dir, mind, false, InstituteAccessKind.Radio), "can't take the radio back");
            Assert.That(overwatch.DecideAccess(dir, mind, false, InstituteAccessKind.Relay), "can't take the relay back");
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            var xform = em.System<SharedTransformSystem>();
            Assert.That(Radio(human), Is.False, "revoked, but still has the radio");
            Assert.That(Relay(human), Is.False, "revoked, but still relays");
            Assert.That(em.GetComponent<InstituteHumanComponent>(human).AskRadio, Is.Not.Null, "can't ask again");

            // The Director brings them in without any approval. Nobody else can, and it only works on Institute Humans.
            Assert.That(overwatch.Bring(staff, human, pad), Is.False, "somebody else brought them in");
            Assert.That(overwatch.Bring(director, wastelander, pad), Is.False, "brought in a normal human");
            xform.SetCoordinates(human, new EntityCoordinates(map.Grid, new Vector2(8f, 8f)));
            Assert.That(overwatch.Bring(director, human, pad), "the Director can't bring them in");
            Assert.That((xform.GetMapCoordinates(human).Position - xform.GetMapCoordinates(pad).Position).Length(), Is.LessThan(0.6f), "not on the pad");
            Assert.That(em.HasComponent<Content.Shared.Bed.Sleep.SleepingComponent>(human), Is.False, "put to sleep");
        });
        await pair.CleanReturnAsync();
    }
}
