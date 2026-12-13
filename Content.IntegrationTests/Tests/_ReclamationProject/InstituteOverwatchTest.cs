using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Chat.Systems;
using Content.Server.Radio.Components;
using Content.Server.Radio.EntitySystems;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Chat;
using Content.Shared.Mind;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Institute Overwatch: every Institute uplink gets the Overwatch button. While the window is
/// open, the viewer's log picks up what Gen 3 Synths, Coursers and Augmented Humans hear (talking, whispers, radio),
/// with who heard it and who said it. Nothing is noted while the window is closed, the Director is never listed or
/// listened through, the viewer can watch one person (or themselves) to narrow the log down, and the person being
/// watched gets nothing that tells them.
/// </summary>
[TestFixture]
public sealed class InstituteOverwatchTest
{
    [Test]
    public async Task OverwatchHearsWhatTheSynthsHear()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var session = pair.Player!;
        EntityUid synth = default, synth2 = default, director = default, talker = default, far = default, member = default, implant = default;
        IReadOnlyList<string> Log() => em.System<InstituteOverwatchSystem>().GetLog(implant);

        await server.WaitAssertion(() =>
        {
            member = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(session, member);
            implant = em.System<InstituteUplinkSystem>().GiveUplink(member, 0)!.Value;
            Assert.That(em.GetComponent<InstituteOverwatchComponent>(implant).Action, Is.Not.Null,
                "an Institute uplink has no Overwatch button");

            synth = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            synth2 = em.SpawnEntity("MobGen3Synth", map.GridCoords.Offset(new Vector2(0, 80)));
            director = em.SpawnEntity("MobGen3Synth", map.GridCoords.Offset(new Vector2(-40, 0)));
            talker = em.SpawnEntity("MobHuman", map.GridCoords); // the test map is one tile
            far = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(40, 0)));
            var meta = em.System<MetaDataSystem>();
            meta.SetEntityName(synth, "X6-88");
            meta.SetEntityName(synth2, "Z2-47");
            meta.SetEntityName(director, "Father");
            meta.SetEntityName(talker, "Bob");
            meta.SetEntityName(far, "Faraway Fred");

            // Make "Father" the Institute Director.
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind, director);
            em.EnsureComponent<InstituteMemberComponent>(mind).Job = InstituteUplinkSystem.Director;

            var radio = em.EnsureComponent<ActiveRadioComponent>(synth);
            radio.Channels.Add("CentCom");
        });
        await pair.RunTicksSync(5);

        // Window closed: nothing is noted down.
        await server.WaitAssertion(() =>
        {
            em.System<ChatSystem>().TrySendInGameICMessage(talker, "said while nobody looks", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            em.EventBus.RaiseLocalEvent(implant, new OpenInstituteOverwatchEvent { Performer = member });
            Assert.That(em.System<UserInterfaceSystem>().IsUiOpen(implant, InstituteOverwatchUiKey.Key), "the window didn't open");
            Assert.That(Log(), Is.Empty, "the log noted things while the window was closed:\n" + string.Join("\n", Log()));

            var chat = em.System<ChatSystem>();
            chat.TrySendInGameICMessage(talker, "the eagle has landed", InGameICChatType.Speak, false);
            chat.TrySendInGameICMessage(talker, "quiet words", InGameICChatType.Whisper, false);
            chat.TrySendInGameICMessage(far, "nobody can hear this", InGameICChatType.Speak, false);
            em.System<RadioSystem>().SendRadioMessage(talker, "radio words", "CentCom", talker);
            chat.TrySendInGameICMessage(director, "the director speaks", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var lines = Log();
            var all = string.Join("\n", lines);
            Assert.That(lines.Any(l => l.Contains("via X6-88") && l.Contains("eagle has landed")),
                "talking near the synth isn't in the log:\n" + all);
            Assert.That(lines.Any(l => l.Contains("whispers") && l.Contains("uiet words")),
                "a whisper next to the synth isn't in the log:\n" + all);
            Assert.That(lines.Any(l => l.Contains("CentCom") && l.Contains("adio words")),
                "radio the synth hears isn't in the log:\n" + all);
            Assert.That(all, Does.Not.Contain("can hear this"), "something said far away got in the log");
            Assert.That(all, Does.Not.Contain("director speaks"), "Overwatch listened through the Director");
            Assert.That(all, Does.Not.Contain("nobody looks"), "something said before the window opened got in the log");
        });

        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            var comp = em.GetComponent<InstituteOverwatchComponent>(implant);
            Assert.That(overwatch.SetWatching((implant, comp), director), Is.False, "the Director can be watched");
            Assert.That(overwatch.SetWatching((implant, comp), member), Is.True, "you can't watch yourself");

            // Watching Z2-47 (far away): only what Z2-47 hears, and Z2-47 gets nothing added.
            var before = em.GetComponents(synth2).Select(c => c.GetType()).ToHashSet();
            Assert.That(overwatch.SetWatching((implant, comp), synth2), Is.True, "can't watch a synth");
            var after = em.GetComponents(synth2).Select(c => c.GetType()).ToHashSet();
            Assert.That(after.Except(before), Is.Empty, "watching someone put something on them");
            Assert.That(Log(), Is.Empty, "picking someone didn't start a fresh log");

            // Fred walks over to Z2-47.
            var xform = em.System<SharedTransformSystem>();
            xform.SetMapCoordinates(far, xform.GetMapCoordinates(synth2));
            var chat = em.System<ChatSystem>();
            chat.TrySendInGameICMessage(talker, "near the first synth", InGameICChatType.Speak, false);
            chat.TrySendInGameICMessage(far, "near the second synth", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            var all = string.Join("\n", Log());
            Assert.That(all, Does.Contain("ear the second synth"), "watching Z2-47 doesn't show what they hear:\n" + all);
            Assert.That(all, Does.Not.Contain("ear the first synth"), "watching Z2-47 still shows what X6-88 hears:\n" + all);
        });

        // Closing the window throws the log away.
        await server.WaitAssertion(() =>
        {
            em.System<UserInterfaceSystem>().CloseUi(implant, InstituteOverwatchUiKey.Key);
            Assert.That(Log(), Is.Empty, "closing the window kept the log");
            Assert.That(em.GetComponent<InstituteOverwatchComponent>(implant).Watching, Is.Null, "still watching after closing");
        });

        await pair.CleanReturnAsync();
    }
}
