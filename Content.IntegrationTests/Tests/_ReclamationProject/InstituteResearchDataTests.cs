// #Reclamation Project - physical research points and the Institute's Enclave access.
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared.Interaction.Events;
using Content.Shared.Roles;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class InstituteResearchDataTests
{
    [Test]
    public async Task ResearchDataUploadsToYourUplink()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            var implant = em.System<InstituteUplinkSystem>().GiveUplink(body, 5);
            Assert.That(implant, Is.Not.Null);
            var store = em.GetComponent<StoreComponent>(implant!.Value);
            Assert.That(store.Balance[InstituteUplinkSystem.Currency].Int(), Is.EqualTo(5));

            var disk = em.SpawnEntity("RPInstituteResearchData", map.GridCoords); // 10 RP
            var ev = new UseInHandEvent(body);
            em.EventBus.RaiseLocalEvent(disk, ev);
            Assert.That(ev.Handled);
            Assert.That(store.Balance[InstituteUplinkSystem.Currency].Int(), Is.EqualTo(15), "10 RP uploaded");

            // No uplink: nothing happens to the disk.
            var stranger = em.SpawnEntity("MobHuman", map.GridCoords);
            var other = em.SpawnEntity("RPInstituteResearchData", map.GridCoords);
            em.EventBus.RaiseLocalEvent(other, new UseInHandEvent(stranger));
            Assert.That(em.EntityExists(other));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InstituteJobsHaveEnclaveAccess()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var found = 0;
            foreach (var job in protos.EnumeratePrototypes<JobPrototype>())
            {
                if (!System.Linq.Enumerable.Any(job.Access, a => a.Id == "Institute"))
                    continue;
                found++;
                foreach (var level in new[] { "Enclave", "EnclaveNCO", "EnclaveCommand", "EnclaveRoleCommander" })
                    Assert.That(job.Access, Does.Contain(new Robust.Shared.Prototypes.ProtoId<Content.Shared.Access.AccessLevelPrototype>(level)), $"{job.ID} has {level}");
            }
            Assert.That(found, Is.GreaterThan(0));
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The uplink implant gives Institute comms: the Institute channel, a K-menu button, listening on/off;
    /// taking the implant out takes it all away again.</summary>
    [Test]
    public async Task UplinkImplantGivesInstituteComms()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            var implant = em.System<InstituteUplinkSystem>().GiveUplink(body, 0)!.Value;
            var comms = em.GetComponent<InstituteCommsComponent>(implant);
            Assert.That(comms.Action, Is.Not.Null, "Institute comms button");
            Assert.That(em.GetComponent<Content.Server.Radio.Components.IntrinsicRadioTransmitterComponent>(body).Channels, Does.Contain("InstituteRadio"));
            var active = em.GetComponent<Content.Server.Radio.Components.ActiveRadioComponent>(body);
            Assert.That(active.Channels, Does.Contain("InstituteRadio"), "hears the Institute");

            em.System<InstituteCommsSystem>().SetListening((implant, comms), false);
            Assert.That(active.Channels, Does.Not.Contain("InstituteRadio"), "listening off");
            em.System<InstituteCommsSystem>().SetListening((implant, comms), true);

            var plain = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.HasComponent<Content.Server.Radio.Components.ActiveRadioComponent>(plain), Is.False, "nobody else has it");

            // Implant removed: comms gone.
            em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>().ForceRemove(body, implant);
            Assert.That(comms.Action, Is.Null);
            Assert.That(em.HasComponent<Content.Server.Radio.Components.IntrinsicRadioTransmitterComponent>(body), Is.False);
        });

        await pair.CleanReturnAsync();
    }


    /// <summary>The relay pad disguises as something ordinary and back; outsiders get no disguise options.</summary>
    [Test]
    public async Task RelayPadDisguise()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var pad = em.SpawnEntity("InstituteRelayPad", map.GridCoords);
            var meta = em.GetComponent<MetaDataComponent>(pad);
            Assert.That(meta.EntityDescription, Is.EqualTo("You have no idea what this could be."));

            var disguise = em.GetComponent<Content.Shared._ReclamationProject.Institute.Relay.InstituteRelayPadDisguiseComponent>(pad);
            var sys = em.System<Content.Server._ReclamationProject.Institute.Relay.InstituteRelayPadDisguiseSystem>();
            sys.SetDisguise((pad, disguise), "CrateGenericSteel");
            Assert.That(meta.EntityName, Is.EqualTo("crate"));
            sys.SetDisguise((pad, disguise), null);
            Assert.That(meta.EntityName, Is.EqualTo("strange pad"));

            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            var verbs = em.System<Content.Shared.Verbs.SharedVerbSystem>().GetLocalVerbs(pad, outsider, typeof(Content.Shared.Verbs.Verb));
            Assert.That(System.Linq.Enumerable.Any(verbs, v => v.Category?.Text == "Disguise"), Is.False, "outsiders can't disguise it");
        });

        await pair.CleanReturnAsync();
    }

}
