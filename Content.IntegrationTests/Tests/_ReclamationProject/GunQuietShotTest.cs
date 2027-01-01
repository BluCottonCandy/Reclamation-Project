// #Reclamation Project - every AK build has its own shot, and a suppressor plays a real suppressed one.
#nullable enable
using System.Linq;
using Content.IntegrationTests.Pair;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class GunQuietShotTest
{
    [Test]
    public async Task EveryGunHasItsOwnQuietShot()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var ents = pair.Server.EntMan;
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            void Case(string gunId, string? barrel, string? chamber, string suppressor, string? loud, string quiet)
            {
                var gun = ents.SpawnEntity(gunId, map.GridCoords);
                foreach (var part in new[] { barrel, chamber }.Where(p => p != null))
                    ents.System<GunPlatformSystem>().FitAt((gun, ents.GetComponent<GunPlatformComponent>(gun)), protos.Index<BallisticPartPrototype>(part!), false, FitGrade.Fitted);
                var name = $"{gunId} {chamber}";
                if (loud != null)
                    Assert.That(Sound(gun).Collection?.Id, Is.EqualTo(loud), name);
                Assert.That(ents.System<ItemSlotsSystem>().TryInsert(gun, GunAttachmentsSystem.MuzzleSlotId, ents.SpawnEntity(suppressor, map.GridCoords), null), Is.True, $"{name} takes {suppressor}");
                ents.System<SharedGunSystem>().RefreshModifiers(gun);
                var sound = Sound(gun);
                Assert.That(sound.Collection?.Id, Is.EqualTo(quiet), name);
                Assert.That(sound.Params.Volume, Is.EqualTo(0f), $"{name} is turned down on top of being quiet");
                Assert.That(sound.Params.MaxDistance, Is.EqualTo(GunQuietShotSystem.Reach), name);
                ents.DeleteEntity(gun);
            }

            SoundCollectionSpecifier Sound(EntityUid gun)
                => (SoundCollectionSpecifier) ents.GetComponent<GunComponent>(gun).SoundGunshotModified!;

            const string can = "ReclamationGunSealedSuppressor";
            Case("RPWeaponRifleAK", null, null, can, "RPAkGunshot", "RPSuppressedRifleGunshot");
            Case("RPWeaponRifleAK", "AKVityazBarrel", "AKVityazChamber", can, "RPVityazGunshot", "RPSuppressedPistolGunshot");
            Case("RPWeaponRifleAK", "AKSaigaBarrel", "AKSaigaChamber", can, "RPSaigaGunshot", "RPSuppressedShotgunGunshot");
            Case("RPWeaponRifleAK", "AKDragunovBarrel", "AKDragunovChamber", can, "RPDragunovGunshot", "RPSuppressedBigGunshot");
            Case("RPWeaponRifleAK", "AKFiftyBarrel", "AKFiftyChamber", can, "RPFiftyGunshot", "RPSuppressedBigGunshot");
            Case("RPWeaponRifleSVD", null, null, can, "RPDragunovGunshot", "RPSuppressedBigGunshot");
            Case("N14WeaponRifle556R91", null, null, can, null, "RPSuppressedRifleGunshot");
            Case("N14WeaponPistol10mm", null, null, "ReclamationGunSuppressor", null, "RPSuppressedPistolGunshot");
        });
        await pair.CleanReturnAsync();
    }
}
