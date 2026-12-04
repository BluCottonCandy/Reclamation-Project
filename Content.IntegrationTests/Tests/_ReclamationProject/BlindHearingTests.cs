using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server._ReclamationProject.Blindness;
using Content.Server.Chat.Systems;
using Content.Server.Traits;
using Content.Shared._ReclamationProject.Blindness;
using Content.Shared.Chat;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Traits;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class BlindHearingTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task SensitiveHearingRequiresBlindnessAndWorksInEitherTraitOrder(bool perkFirst)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var traits = em.System<TraitSystem>();
            var profile = HumanoidCharacterProfile.DefaultWithSpecies();
            var person = em.SpawnEntity("MobHuman", map.GridCoords);
            const string perk = "ReclamationSensitiveHearing";
            const string blindness = "N14Blindness";
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            Assert.That(prototypes.Index<TraitPrototype>(blindness).Points, Is.EqualTo(10));
            Assert.That(prototypes.Index<TraitPrototype>(perk).Points, Is.EqualTo(-7));
            traits.ApplyTraits(person, "Wastelander", profile.WithTraitPreference(perk, true), new(), false);
            Assert.That(em.HasComponent<SensitiveHearingComponent>(person), Is.False);

            profile = profile.WithTraitPreference(perkFirst ? perk : blindness, true)
                .WithTraitPreference(perkFirst ? blindness : perk, true);
            traits.ApplyTraits(person, "Wastelander", profile, new(), false);
            Assert.That(em.HasComponent<SensitiveHearingComponent>(person), Is.True);
            var focus = em.GetComponent<BlindConcentrationComponent>(person);
            Assert.That(focus.Action, Is.Null);
            Assert.That(focus.DoAfter, Is.Null);
            Assert.That(focus.Concentrating, Is.True);
            Assert.That(focus.Progress(pair.Server.ResolveDependency<IGameTiming>().CurTime), Is.EqualTo(1f));
            Assert.That(focus.MaximumRadiusMultiplier, Is.EqualTo(4f));
            em.EventBus.RaiseLocalEvent(person, new ToggleEyesActionEvent { Performer = person });
            Assert.That(focus.MaximumRadiusMultiplier, Is.EqualTo(8f));
            em.RemoveComponent<SensitiveHearingComponent>(person);
            Assert.That(focus.MaximumRadiusMultiplier, Is.EqualTo(6f));
            em.DeleteEntity(person);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LoudVoicesResetFocusAndGearWhileOnlyThePerkRefocusesOnTheMove()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var clock = pair.Server.ResolveDependency<IGameTiming>();
        EntityUid manual = default, sensitive = default, speaker = default;
        await pair.Server.WaitAssertion(() =>
        {
            manual = em.SpawnEntity("TestBlindListener", map.GridCoords);
            sensitive = em.SpawnEntity("TestBlindListener", map.GridCoords);
            em.AddComponent<SensitiveHearingComponent>(sensitive);
            speaker = em.SpawnEntity("MobHuman", map.GridCoords);
            var cane = em.SpawnEntity("WhiteCane", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(manual, cane), Is.True);
            var fold = em.SpawnEntity("ClothingEyesBlindfold", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(sensitive, fold, "eyes", force: true), Is.True);
            var action = new BlindConcentrateActionEvent { Performer = manual };
            em.EventBus.RaiseLocalEvent(manual, action);
            Assert.That(action.Handled, Is.True);

            var chat = em.System<ChatSystem>();
            var move = em.System<SharedTransformSystem>();
            void Say(string words, InGameICChatType mode = InGameICChatType.Speak) =>
                chat.TrySendInGameICMessage(speaker, words, mode, ChatTransmitRange.Normal);
            var focus = em.GetComponent<BlindConcentrationComponent>(manual);
            move.SetCoordinates(speaker, map.GridCoords.Offset(new Vector2(7.1f, 0)));
            Say("Too far!!");
            move.SetCoordinates(speaker, map.GridCoords.Offset(new Vector2(3.1f, 0)));
            chat.TryEmoteWithChat(speaker, "Scream");
            Say("Ordinary!");
            Say("Punctuation!! in the middle.");
            Say("Quiet!!", InGameICChatType.Whisper);
            Assert.That(focus.Concentrating, Is.True);
            var awareness = em.System<BlindAwarenessSystem>();
            move.SetCoordinates(speaker, map.GridCoords.Offset(new Vector2(7, 0)));
            Say("At the boundary!!");
            Assert.That(focus.Concentrating, Is.False);
            Assert.That(focus.DoAfter, Is.Null);
            Assert.That(awareness.GetRadiusMultiplier(manual, clock.CurTime), Is.EqualTo(1f));
            Assert.That(awareness.GetRadiusMultiplier(sensitive, clock.CurTime), Is.EqualTo(1f));
            Assert.That(em.System<BlindConcentrationSystem>().HasExtendedHearing(sensitive), Is.False);
        });

        await pair.RunTicksSync(clock.TickRate * 4);
        await pair.Server.WaitAssertion(() =>
        {
            var awareness = em.System<BlindAwarenessSystem>();
            Assert.That(awareness.GetRadiusMultiplier(manual, clock.CurTime), Is.EqualTo(2f).Within(.1f));
            Assert.That(awareness.GetRadiusMultiplier(sensitive, clock.CurTime), Is.EqualTo(2.5f).Within(.1f));
            em.System<SharedTransformSystem>().SetCoordinates(sensitive, map.GridCoords.Offset(new Vector2(1, 0)));
            Assert.That(em.GetComponent<BlindConcentrationComponent>(sensitive).Concentrating, Is.True);
        });
        await pair.RunTicksSync(clock.TickRate * 4 + 2);
        await pair.Server.WaitAssertion(() =>
        {
            var hearing = em.System<BlindConcentrationSystem>();
            var awareness = em.System<BlindAwarenessSystem>();
            Assert.That(awareness.GetRadiusMultiplier(manual, clock.CurTime), Is.EqualTo(3f));
            Assert.That(hearing.HasExtendedHearing(manual), Is.False);
            Assert.That(awareness.GetRadiusMultiplier(sensitive, clock.CurTime), Is.EqualTo(4f));
            Assert.That(hearing.HasExtendedHearing(sensitive), Is.True);
            em.EventBus.RaiseLocalEvent(manual, new BlindConcentrateActionEvent { Performer = manual });
            Assert.That(hearing.HasExtendedHearing(manual), Is.True);
            em.System<SharedTransformSystem>().SetCoordinates(speaker, map.GridCoords.Offset(new Vector2(3, 0)));
            em.System<ChatSystem>().TryEmoteWithChat(speaker, "Scream");
            Assert.That(hearing.HasExtendedHearing(manual), Is.False);
            Assert.That(awareness.GetRadiusMultiplier(sensitive, clock.CurTime), Is.EqualTo(1f));
        });
        await pair.RunTicksSync(clock.TickRate * 2);
        await pair.Server.WaitAssertion(() =>
        {
            var focus = em.GetComponent<BlindConcentrationComponent>(sensitive);
            Assert.That(focus.Progress(clock.CurTime), Is.EqualTo(.25f).Within(.03f));
            em.System<ChatSystem>().TryEmoteWithChat(sensitive, "Scream");
            Assert.That(focus.Progress(clock.CurTime), Is.Zero);
            em.DeleteEntity(manual);
            em.DeleteEntity(sensitive);
            em.DeleteEntity(speaker);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FocusedRangesDeliverClearWhispersAndSpeechToTheListeningClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid listener = default, speaker = default;
        await pair.Server.WaitPost(() =>
        {
            for (var x = 0; x <= 16; x++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, 0)), map.Tile.Tile);
            listener = em.SpawnEntity("TestBlindListener", map.GridCoords);
            speaker = em.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(session, listener);
        });
        await pair.RunTicksSync(12);
        await pair.Server.WaitAssertion(() =>
        {
            void Speak(float distance, InGameICChatType mode, string text)
            {
                em.System<SharedTransformSystem>().SetCoordinates(speaker, map.GridCoords.Offset(new Vector2(distance, 0)));
                em.System<ChatSystem>().TrySendInGameICMessage(speaker, text, mode, ChatTransmitRange.Normal);
            }

            Speak(7, InGameICChatType.Whisper, "Unfocused whisper.");
            Speak(14, InGameICChatType.Speak, "Unfocused speech.");
            em.EventBus.RaiseLocalEvent(listener, new BlindConcentrateActionEvent { Performer = listener });
            Speak(7, InGameICChatType.Whisper, "Clear whisper.");
            Speak(7.1f, InGameICChatType.Whisper, "Beyond whisper.");
            Speak(14, InGameICChatType.Speak, "Clear speech.");
            Speak(14.1f, InGameICChatType.Speak, "Beyond speech.");
        });
        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var history = pair.Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
            var messages = history.Where(entry => entry.Msg.Channel is ChatChannel.Whisper or ChatChannel.Local)
                .Select(entry => entry.Msg.Message).ToList();
            Assert.That(messages, Does.Contain("Clear whisper."));
            Assert.That(messages, Does.Contain("Clear speech."));
            Assert.That(messages, Does.Not.Contain("Unfocused whisper."));
            Assert.That(messages, Does.Not.Contain("Unfocused speech."));
            Assert.That(messages, Does.Not.Contain("Beyond whisper."));
            Assert.That(messages, Does.Not.Contain("Beyond speech."));
        });

        NetEntity netListener = default;
        await pair.Server.WaitAssertion(() =>
        {
            netListener = em.GetNetEntity(listener);
            em.AddComponent<SensitiveHearingComponent>(listener);
            var fold = em.SpawnEntity("ClothingEyesBlindfold", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(listener, fold, "eyes", force: true), Is.True);
            em.System<ChatSystem>().TryEmoteWithChat(listener, "Scream");
        });
        var clock = pair.Server.ResolveDependency<IGameTiming>();
        float ClientRadius()
        {
            var client = pair.Client.ResolveDependency<IEntityManager>();
            var now = pair.Client.ResolveDependency<IGameTiming>().CurTime;
            return client.System<BlindAwarenessSystem>().GetRadiusMultiplier(client.GetEntity(netListener), now);
        }
        await pair.RunTicksSync(6);
        await pair.Client.WaitAssertion(() => Assert.That(ClientRadius(), Is.InRange(1f, 1.3f)));
        await pair.Server.WaitPost(() => em.System<SharedTransformSystem>().SetCoordinates(listener,
            map.GridCoords.Offset(new Vector2(1, 0))));
        await pair.RunTicksSync(clock.TickRate * 4);
        await pair.Client.WaitAssertion(() => Assert.That(ClientRadius(), Is.InRange(2.3f, 2.8f)));
        await pair.RunTicksSync(clock.TickRate * 4 + 6);
        await pair.Client.WaitAssertion(() => Assert.That(ClientRadius(), Is.EqualTo(4f)));
        await pair.Server.WaitPost(() =>
        {
            pair.Server.PlayerMan.SetAttachedEntity(session, null);
            em.DeleteEntity(listener);
            em.DeleteEntity(speaker);
        });
        await pair.CleanReturnAsync();
    }
}
