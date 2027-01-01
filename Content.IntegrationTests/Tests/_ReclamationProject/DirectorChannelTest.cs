using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Chat.Systems;
using Content.Server.Radio.Components;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Chat;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the Director's private radio channel (user, 2026-12-24): only people the Director invited hear
/// it, nobody standing next to them does, and Overwatch doesn't either.
/// </summary>
[TestFixture]
public sealed class DirectorChannelTest
{
    [Test]
    public async Task OnlyInvitedPeopleHearIt()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var system = em.System<DirectorChannelSystem>();
        EntityUid director = default, guest = default, stranger = default, far = default, synth = default, second = default, implant = default;

        EntityUid Body(string mob, string name, Vector2 offset)
        {
            var uid = em.SpawnEntity(mob, map.GridCoords.Offset(offset));
            em.System<MetaDataSystem>().SetEntityName(uid, name);
            var minds = em.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(null), uid);
            return uid;
        }

        Entity<DirectorChannelComponent> Ent(EntityUid uid) => (uid, em.GetComponent<DirectorChannelComponent>(uid));
        EntityUid? Channel(EntityUid uid) => em.TryGetComponent<DirectorChannelComponent>(uid, out var c) ? c.Channel : null;
        void Chat(EntityUid uid, string text) =>
            em.System<ChatSystem>().TrySendInGameICMessage(uid, text, InGameICChatType.Speak, false);
        Task Listen(EntityUid uid) => server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, uid, true));

        // What the connected player's chat window got.
        async Task<string> Heard()
        {
            await pair.RunTicksSync(10);
            var text = string.Empty;
            await pair.Client.WaitPost(() => text = string.Join("\n", pair.Client.ResolveDependency<IUserInterfaceManager>()
                .GetUIController<ChatUIController>().History.Select(h => h.Item2.WrappedMessage)));
            return text;
        }

        await server.WaitAssertion(() =>
        {
            director = Body("MobInstituteDirector", "Joshua Whitman", Vector2.Zero);
            guest = Body("MobHuman", "Guest", Vector2.Zero);
            stranger = Body("MobHuman", "Stranger", Vector2.Zero);
            far = Body("MobHuman", "Faraway Fred", new Vector2(40, 0));
            synth = Body("MobGen3Synth", "X6-88", new Vector2(0, 40)); // Institute, far away
            second = Body("MobInstituteDirector", "Ada Vale", new Vector2(-40, 0));

            // Hears every channel there is, like a sentient deathclaw.
            em.EnsureComponent<ActiveRadioComponent>(stranger).ReceiveAllChannels = true;
            em.EnsureComponent<IntrinsicRadioReceiverComponent>(stranger);

            implant = em.System<InstituteUplinkSystem>().GiveUplink(second, 0)!.Value;
            em.EventBus.RaiseLocalEvent(implant, new OpenInstituteOverwatchEvent { Performer = second });

            Assert.That(Channel(director), Is.EqualTo(director), "the Director has no channel");
            Assert.That(Ent(director).Comp.Action, Is.Not.Null, "the Director has no button");
            Assert.That(em.HasComponent<DirectorChannelComponent>(guest), Is.False);

            // Who can be asked: the Institute anywhere, others only up close.
            var names = system.Invitable(Ent(director)).Select(p => p.Entity).ToList();
            Assert.That(names, Does.Contain(em.GetNetEntity(synth)).And.Contain(em.GetNetEntity(guest)));
            Assert.That(names, Does.Not.Contain(em.GetNetEntity(far)), "someone far away can be handed an earpiece");
            Assert.That(system.Invite(Ent(director), far), Is.False);
            Assert.That(system.Invite(Ent(director), director), Is.False);

            // Not on it until they say yes. Saying no leaves nothing behind.
            Assert.That(system.Invite(Ent(director), guest));
            Assert.That(Channel(guest), Is.Null, "an invite alone put them on the channel");
            Assert.That(system.Say(Ent(guest), "too early"), Is.False);
            Assert.That(system.Invite(Ent(guest), stranger), Is.False, "a guest can invite people");
            system.Answer(Ent(guest), false);
            Assert.That(em.HasComponent<DirectorChannelComponent>(guest), Is.False, "saying no left something behind");

            Assert.That(system.Invite(Ent(director), guest));
            Assert.That(system.Answer(Ent(guest), true));
            Assert.That(Channel(guest), Is.EqualTo(director));
            Assert.That(system.Invite(Ent(guest), stranger), Is.False, "a guest can invite people");
            Assert.That(system.Invite(Ent(director), synth));
            Assert.That(system.Answer(Ent(synth), true));
        });

        await pair.RunTicksSync(10); // names settle

        // Names: the Institute knows its own. A real name without an ID never leaks, either way.
        await server.WaitAssertion(() =>
        {
            Assert.That(system.NameFor(synth, director), Is.EqualTo("Joshua Whitman"));
            Assert.That(system.NameFor(director, synth), Is.EqualTo("X6-88"));
            Assert.That(system.NameFor(guest, director), Is.Not.EqualTo("Joshua Whitman"));
            Assert.That(system.NameFor(director, guest), Is.Not.EqualTo("Guest"));
        });

        // The guest hears the Director, by chat and by window.
        await Listen(guest);
        await server.WaitPost(() =>
        {
            Chat(director, ":d the pigeon flies");
            system.Say(Ent(director), "at midnight");
        });
        var heard = await Heard();
        Assert.That(heard, Does.Contain("pigeon flies").And.Contain("midnight").IgnoreCase, "an invited person doesn't hear the Director");
        Assert.That(heard, Does.Contain("Private"));

        // The person next to them hears nothing, even with a radio that gets every channel, but does hear a normal whisper.
        await Listen(stranger);
        await server.WaitPost(() =>
        {
            Chat(director, ":d the falcon sleeps");
            Chat(guest, ":d understood falcon");
            system.Say(Ent(director), "burn the falcon letter");
            em.System<ChatSystem>().TrySendInGameICMessage(guest, "nice weather", InGameICChatType.Whisper, false);
        });
        heard = await Heard();
        Assert.That(heard, Does.Contain("ice weather"), "the check itself doesn't work");
        Assert.That(heard, Does.Not.Contain("falcon"), "someone who wasn't invited heard it");

        await server.WaitAssertion(() =>
        {
            Assert.That(string.Join("\n", em.System<InstituteOverwatchSystem>().GetLog(implant)), Does.Not.Contain("falcon"), "Overwatch listened in");

            // Another Director has their own channel, and can come over and go back.
            Assert.That(Channel(second), Is.EqualTo(second));
            Assert.That(system.Remove(Ent(second), guest), Is.False, "a Director can take people off someone else's channel");
            Assert.That(system.Invite(Ent(director), second));
            Assert.That(system.Answer(Ent(second), true));
            Assert.That(Channel(second), Is.EqualTo(director));
            Assert.That(system.Leave(Ent(second)));
            Assert.That(Channel(second), Is.EqualTo(second), "a Director lost their own channel");
        });

        // Taken off the channel: nothing left, and nothing heard.
        await server.WaitAssertion(() =>
        {
            Assert.That(system.Remove(Ent(director), guest));
            Assert.That(em.HasComponent<DirectorChannelComponent>(guest), Is.False);
            Assert.That(em.HasComponent<ActiveRadioComponent>(guest), Is.False, "removing them left a radio in their head");
            Assert.That(em.HasComponent<IntrinsicRadioReceiverComponent>(guest), Is.False);
            Assert.That(Channel(synth), Is.EqualTo(director), "someone else was taken off too");
        });
        await Listen(guest);
        await server.WaitPost(() => system.Say(Ent(director), "the walrus is gone"));
        Assert.That(await Heard(), Does.Not.Contain("walrus"), "a removed person still hears it");

        await server.WaitAssertion(() =>
        {
            // Can't talk while out cold, dead people can't be asked.
            Assert.That(system.Leave(Ent(synth)));
            Assert.That(em.HasComponent<DirectorChannelComponent>(synth), Is.False);
            em.System<MobStateSystem>().ChangeMobState(stranger, MobState.Dead);
            Assert.That(system.Invite(Ent(director), stranger), Is.False);

            // Without the Director the channel is gone.
            Assert.That(system.Invite(Ent(director), guest));
            Assert.That(system.Answer(Ent(guest), true));
            Assert.That(system.Invite(Ent(director), synth));
            em.DeleteEntity(director);
            Assert.That(em.HasComponent<DirectorChannelComponent>(guest), Is.False, "the channel outlived its Director");
            Assert.That(em.HasComponent<DirectorChannelComponent>(synth), Is.False, "the invite outlived its Director");
        });

        await pair.CleanReturnAsync();
    }
}
