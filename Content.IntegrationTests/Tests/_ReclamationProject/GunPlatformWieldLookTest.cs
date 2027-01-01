// #Reclamation Project - the player's own game shows and sounds a rebuilt gun right before the server has answered.
#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

public sealed class GunPlatformWieldLookTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ThePlayersOwnGameNeverLosesTheGun()
    {
        // The test person comes with one hand, and a rifle takes two.
        await Server.WaitPost(() => SEntMan.System<SharedHandsSystem>().AddHand(ToServer(Player), "spare", HandLocation.Left));
        await Try("RPWeaponRifleSVD", "RPDragunovGunshot");
        await Try("RPWeaponRifleAK", "RPSuppressedRifleGunshot", "AKVSSBarrel", "AKVSSChamber");
        await Try("RPWeaponRifleAK", "RPFiftyGunshot", "AKFiftyBarrel", "AKFiftyChamber");
    }

    private async Task Try(string proto, string shot, params string[] parts)
    {
        var gun = await PlaceInHands(proto);
        await Server.WaitPost(() =>
        {
            var uid = ToServer(gun);
            foreach (var part in parts)
                SEntMan.System<GunPlatformSystem>().FitAt((uid, SEntMan.GetComponent<GunPlatformComponent>(uid)), ProtoMan.Index<BallisticPartPrototype>(part), false, FitGrade.Fitted);
        });
        await RunTicks(20);
        await Client.WaitAssertion(() =>
        {
            var uid = ToClient(gun);
            var wieldable = CEntMan.GetComponent<WieldableComponent>(uid);
            CEntMan.System<WieldableSystem>().TryWield(uid, wieldable, ToClient(Player));
            Assert.That(wieldable.Wielded, Is.True, $"{proto}: not wielded");
            var look = CEntMan.GetComponent<GunPlatformComponent>(uid).Look;
            Assert.That(look, Is.Not.Empty);
            Assert.That(CEntMan.GetComponent<ItemComponent>(uid).HeldPrefix, Is.EqualTo($"{look}-wielded"), $"{proto}: the wrong picture is asked for");
            Assert.That(CEntMan.GetComponent<SpriteComponent>(ToClient(Player)).AllLayers.OfType<SpriteComponent.Layer>()
                .Any(l => l.Visible && (l.State.ToString() ?? "").Contains("-wielded-inhand-")), $"{proto}: no gun is drawn");
            Assert.That((CEntMan.GetComponent<GunComponent>(uid).SoundGunshotModified as SoundCollectionSpecifier)?.Collection?.Id, Is.EqualTo(shot), $"{proto}: the wrong shot is heard");
        });
    }
}
