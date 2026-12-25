#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.Cyberware;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Implants;
using Content.Shared.Mind;
using Robust.Client.GameObjects;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using ServerLook = Content.Server._ReclamationProject.Cyberware.CyberArmLookSystem;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - players pick how their arm guns look, and it is saved (user, 2026-12-25).</summary>
public sealed class CyberArmLookTests : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task EveryLookHasAllItsPictures()
    {
        await Client.WaitAssertion(() =>
        {
            var rsi = Client.ResolveDependency<IResourceCache>().GetResource<RSIResource>(CyberArmLookPrototype.Rsi).RSI;
            var looks = ProtoMan.EnumeratePrototypes<CyberArmLookPrototype>().ToList();
            Assert.That(looks, Has.Count.EqualTo(8));
            Assert.Multiple(() =>
            {
                foreach (var look in looks)
                foreach (var laser in new[] { true, false })
                foreach (var layer in CyberArmLookPrototype.Layers)
                foreach (var left in new[] { true, false })
                {
                    var state = CyberArmLookPrototype.State(look.ID, laser, layer, left);
                    Assert.That(rsi.TryGetState(state, out var found), state);
                    Assert.That(found?.RsiDirections, Is.EqualTo(Robust.Shared.Graphics.RSI.RsiDirectionType.Dir4), state);
                }
            });
        });
    }

    [TestCase("RPAugArmLaser")]
    [TestCase("RPAugArmRifle")]
    public async Task PickALookInTheWindowAndItIsSaved(string augmentId)
    {
        EntityUid augment = default, item = default;
        await Server.WaitAssertion(() =>
        {
            var minds = SEntMan.System<SharedMindSystem>();
            var mind = minds.CreateMind(ServerSession.UserId, "Arm Tester");
            minds.TransferTo(mind, SPlayer);
            augment = SEntMan.System<SharedSubdermalImplantSystem>().AddImplant(SPlayer, augmentId)!.Value;
            SEntMan.EventBus.RaiseLocalEvent(augment, new CyberPopOutToggleEvent { Performer = SPlayer });
            item = SEntMan.GetComponent<CyberPopOutComponent>(augment).Deployed!.Value;
            Assert.That(SEntMan.GetComponent<CyberArmLookComponent>(item).Look.Id, Is.EqualTo("OpenArm"), "the look the user picked is the normal one");
            var open = new OpenCyberArmLookEvent { Performer = SPlayer };
            SEntMan.EventBus.RaiseLocalEvent(augment, open);
            Assert.That(open.Handled);
        });
        await RunTicks(15);

        CyberArmLookWindow window = default!;
        await Client.WaitAssertion(() =>
        {
            window = GetWindow<CyberArmLookWindow>();
            Assert.That(window.Looks, Has.Count.EqualTo(8));
            Assert.That(OnArm(), Is.EqualTo(3), "it isn't drawn on the arm");
        });
        await ClickControl(window.Looks.Single(b => b.Name == "PipBoy"));
        await ClickControl(window.Save);
        await RunTicks(15);

        await Server.WaitAssertion(() =>
        {
            var look = SEntMan.GetComponent<CyberArmLookComponent>(item);
            Assert.That(look.Look.Id, Is.EqualTo("PipBoy"), "Save did nothing");
            var system = SEntMan.System<ServerLook>();
            system.SetLook((item, look), SPlayer, "PipBoy", Color.Red, new Color(float.NaN, 0f, 0f));
            Assert.That(look.Light, Is.Null, "a broken colour was accepted");
            system.SetLook((item, look), SPlayer, "NoSuchLook", null, null);
            Assert.That(look.Look.Id, Is.EqualTo("PipBoy"));
        });
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(OnArm(), Is.EqualTo(3)));

        // Next round: the file is read again and a new arm gun has the look.
        await Server.WaitPost(() => SEntMan.DeleteEntity(augment));
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<ServerLook>().LoadFile();
            var next = SEntMan.System<SharedSubdermalImplantSystem>().AddImplant(SPlayer, augmentId)!.Value;
            SEntMan.EventBus.RaiseLocalEvent(next, new CyberPopOutToggleEvent { Performer = SPlayer });
            var look = SEntMan.GetComponent<CyberArmLookComponent>(SEntMan.GetComponent<CyberPopOutComponent>(next).Deployed!.Value);
            Assert.That(look.Look.Id, Is.EqualTo("PipBoy"), "it wasn't saved");
            Assert.That(look.Metal, Is.EqualTo(Color.Red));
        });
    }

    /// <summary>How many layers of the arm gun show on the player.</summary>
    private int OnArm()
    {
        var player = CEntMan.GetEntity(Player);
        var sprites = CEntMan.System<SpriteSystem>();
        return new[] { "left", "right" }.SelectMany(side => CyberArmLookPrototype.Layers.Select(layer => $"arm-look-{side}-{layer}"))
            .Count(key => sprites.LayerMapTryGet(player, key, out var index, false) && sprites.TryGetLayer(player, index, out var drawn, false) && drawn.Visible);
    }
}
