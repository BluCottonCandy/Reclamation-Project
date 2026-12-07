using System.Linq;
using Content.Server._ReclamationProject.Magic;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Actions;
using Content.Shared.Mind;
using Robust.Server.Player;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - a real connected player casts Astral Projection, then presses "Return to body"
/// on their own client, and ends up back in their body.
/// </summary>
[TestFixture]
public sealed class MagicAstralReturnTest
{
    [Test]
    public async Task ReturnButtonBringsPlayerBack()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, DummyTicker = false });
        var server = pair.Server;
        var client = pair.Client;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var session = server.ResolveDependency<IPlayerManager>().Sessions.Single();

        EntityUid body = default;
        EntityUid form = default;
        await server.WaitAssertion(() =>
        {
            body = session.AttachedEntity!.Value;
            sEntMan.EnsureComponent<MagicCasterComponent>(body).MagicMana = 500;
            sEntMan.EventBus.RaiseEvent(EventSource.Local, new MagicAstralProjectionEvent { Performer = body });
            form = sEntMan.GetComponent<MagicAstralBodyComponent>(body).Form!.Value;
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
            Assert.That(session.AttachedEntity, Is.EqualTo(form), "the player now controls the spirit"));

        // On the client: the spirit has the Return button, and the player presses it.
        await client.WaitAssertion(() =>
        {
            var cEntMan = client.ResolveDependency<IEntityManager>();
            var cForm = client.Session!.AttachedEntity!.Value;
            var cActions = client.System<Content.Client.Actions.ActionsSystem>();
            var ret = cActions.GetActions(cForm)
                .Where(a => a.Comp is InstantActionComponent { Event: MagicAstralReturnEvent })
                .ToList();
            Assert.That(ret, Has.Count.EqualTo(1), "the spirit has a Return to body button on the client");
            cActions.TriggerAction(ret[0].Id, ret[0].Comp);
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(session.AttachedEntity, Is.EqualTo(body), "pressing Return puts the player back in their body");
            Assert.That(sEntMan.HasComponent<MagicAstralBodyComponent>(body), Is.False);
            Assert.That(sEntMan.Deleted(form) || sEntMan.IsQueuedForDeletion(form), "the spirit is gone");
        });

        // Second way home: right-click your own body and pick "Return to body".
        await server.WaitAssertion(() =>
        {
            sEntMan.EventBus.RaiseEvent(EventSource.Local, new MagicAstralProjectionEvent { Performer = body });
            form = sEntMan.GetComponent<MagicAstralBodyComponent>(body).Form!.Value;
        });
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            Assert.That(session.AttachedEntity, Is.EqualTo(form));
            var verbs = server.System<Content.Shared.Verbs.SharedVerbSystem>()
                .GetLocalVerbs(body, form, typeof(Content.Shared.Verbs.Verb));
            var ret = verbs.FirstOrDefault(v => v.Text == "Return to body");
            Assert.That(ret, Is.Not.Null, "the body offers Return to body to its own spirit");
            ret!.Act!.Invoke();
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
            Assert.That(session.AttachedEntity, Is.EqualTo(body), "the right-click puts the player back"));

        await pair.CleanReturnAsync();
    }
}
