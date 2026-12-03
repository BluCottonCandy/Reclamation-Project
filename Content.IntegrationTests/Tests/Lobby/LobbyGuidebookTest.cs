using Content.Client.Gameplay;
using Content.Client.Guidebook.Controls;
using Content.Client.Lobby;
using Content.Shared.Input;
using Robust.Client.Input;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.IntegrationTests.Tests.Lobby;

[TestFixture]
public sealed class LobbyGuidebookTest
{
    [Test]
    public async Task ZeroTogglesTheGuidebookOnlyInTheLobby()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var client = pair.Client;
        var states = client.ResolveDependency<IStateManager>();
        var input = client.ResolveDependency<IInputManager>();
        var ui = client.ResolveDependency<IUserInterfaceManager>();
        await PoolManager.WaitUntil(client, () => states.CurrentState is LobbyState { Lobby: not null }, 600);

        void Press(Keyboard.Key key)
        {
            var press = new KeyEventArgs(key, false, false, false, false, false, 0);
            input.KeyDown(press);
            input.KeyUp(press);
        }

        bool IsGuidebookOpen() => ui.WindowRoot.Children.OfType<GuidebookWindow>().Any(book => book.IsOpen);

        await client.WaitAssertion(() =>
        {
            using var entry = new LineEdit();
            ui.WindowRoot.AddChild(entry);
            ui.GrabKeyboardFocus(entry);
            Press(Keyboard.Key.Num0);
            Assert.That(IsGuidebookOpen(), Is.False, "Typing a zero must leave the text field focused.");
            Assert.That(ui.KeyboardFocused, Is.SameAs(entry));
            ui.ReleaseKeyboardFocus();

            Press(Keyboard.Key.Num0);
            Assert.That(IsGuidebookOpen(), Is.True);
            Press(Keyboard.Key.Num0);
            Assert.That(IsGuidebookOpen(), Is.False);
            Press(Keyboard.Key.NumpadNum0);
            Assert.That(IsGuidebookOpen(), Is.True);
            states.RequestStateChange<GameplayState>();
        });

        await PoolManager.WaitUntil(client, () => states.CurrentState is GameplayState, 600);
        await client.WaitAssertion(() =>
        {
            Assert.That(IsGuidebookOpen(), Is.False);
            Assert.That(input.Contexts.ActiveContext.FunctionExistsHierarchy(ContentKeyFunctions.OpenLobbyGuidebook), Is.False);
            Assert.That(input.Contexts.ActiveContext.FunctionExistsHierarchy(ContentKeyFunctions.Hotbar0), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
