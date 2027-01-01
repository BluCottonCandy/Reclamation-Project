using System.Collections.Generic;
using System.Linq;
using Content.Shared._Misfits.Special;
using Content.Shared.Clothing.Loadouts.Systems;
using Content.Shared.Preferences;
using Content.Server.Medical.CPR;
using Content.Server.UndecidedLoadout.Components;
using Content.Shared.Clothing.Loadouts.Prototypes;
using Content.Shared.Customization.Systems;
using Content.Shared.Interaction.Events;
using Content.Shared.UndecidedLoadout;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class WastelanderKitTests
{
    [Test]
    public async Task SurplusRequiresTwoValidDistinctChoicesAndConsumesBox()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var kit = EntityUid.Invalid;
        await pair.Server.WaitAssertion(() =>
        {
            kit = em.SpawnEntity("ReclamationMilitarySurplusSelector", map.GridCoords);
            var component = em.GetComponent<UndecidedLoadoutBackpackComponent>(kit);
            Assert.That(component.MaxSelectedSets, Is.EqualTo(2));
            foreach (var index in new[] { -1, component.PossibleSets.Count })
                em.EventBus.RaiseLocalEvent(kit, new UndecidedLoadoutBackpackChangeSetMessage(index));
            Assert.That(component.SelectedSets, Is.Empty);
            em.EventBus.RaiseLocalEvent(kit, new UndecidedLoadoutBackpackChangeSetMessage(0));
            em.EventBus.RaiseLocalEvent(kit, new UndecidedLoadoutBackpackApproveMessage());
            Assert.That(em.HasComponent<UndecidedLoadoutBackpackComponent>(kit), Is.True);
            em.EventBus.RaiseLocalEvent(kit, new UndecidedLoadoutBackpackChangeSetMessage(1));
            em.EventBus.RaiseLocalEvent(kit, new UndecidedLoadoutBackpackChangeSetMessage(2));
            Assert.That(component.SelectedSets, Is.EqualTo(new[] { 0, 1 }));
            em.EventBus.RaiseLocalEvent(kit, new UndecidedLoadoutBackpackApproveMessage());
            Assert.That(em.HasComponent<UndecidedLoadoutBackpackComponent>(kit), Is.False);
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() => Assert.That(em.EntityExists(kit), Is.False));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SurplusAmmunitionMatchesEveryBallisticGun()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var kit = em.SpawnEntity("ReclamationMilitarySurplusSelector", map.GridCoords);
            foreach (var setId in em.GetComponent<UndecidedLoadoutBackpackComponent>(kit).PossibleSets)
            {
                var set = proto.Index(setId);
                Assert.That(set.Content, Has.Count.EqualTo(2));
                var gun = em.SpawnEntity(set.Content[0], map.GridCoords);
                var box = em.SpawnEntity(set.Content[1], map.GridCoords);
                if (em.TryGetComponent<BallisticAmmoProviderComponent>(box, out var ammo))
                {
                    var providers = new HashSet<string>();
                    void Inspect(EntityUid uid)
                    {
                        if (em.TryGetComponent<BallisticAmmoProviderComponent>(uid, out var ballistic) && ballistic.Proto is {} cartridge)
                            providers.Add(cartridge.Id);
                        if (em.TryGetComponent<RevolverAmmoProviderComponent>(uid, out var revolver) && revolver.FillPrototype is {} round)
                            providers.Add(round.Id);
                        if (!em.HasComponent<ContainerManagerComponent>(uid)) return;
                        foreach (var container in em.System<SharedContainerSystem>().GetAllContainers(uid))
                            foreach (var child in container.ContainedEntities) Inspect(child);
                    }
                    Inspect(gun);
                    Assert.That(providers, Does.Contain(ammo.Proto!.Value.Id), setId.ToString());
                }
                em.DeleteEntity(gun);
                em.DeleteEntity(box);
            }
            em.DeleteEntity(kit);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CprBookTeachesOnceAndVanishes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var book = EntityUid.Invalid;
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            book = em.SpawnEntity("ReclamationTrainingManualCPR", map.GridCoords);
            Assert.That(em.HasComponent<CPRTrainingComponent>(user), Is.False);
            em.EventBus.RaiseLocalEvent(book, new UseInHandEvent(user));
            Assert.That(em.HasComponent<CPRTrainingComponent>(user), Is.True);
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() => Assert.That(em.EntityExists(book), Is.False));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FreeLoadoutsRespectWastelanderArmorTiers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var loadout in proto.EnumeratePrototypes<LoadoutPrototype>())
                Assert.That(loadout.Cost, Is.Zero, loadout.ID);

            const string light = "N14LoadoutOuterRaiderBadlands";
            const string normal = "N14LoadoutOuterCombatArmor";
            const string mk2 = "N14LoadoutOuterCombatArmorMK2";
            const string blue = "N14LoadoutOuterCombatArmorMK2Cargo";
            const string raider = "N14LoadoutOuterRaiderCombatMK2";
            const string army = "N14LoadoutOuterDentedArmyCombatMK2";
            var profile = new HumanoidCharacterProfile().WithRoleLoadout("Wastelander",
                new[] { light, normal, mk2, blue, raider, army }.Select(id => new LoadoutPreference(id) { Selected = true }), proto);

            foreach (var charisma in new[] { 4, 5, 9, 10, 9, 4, 10 })
            {
                profile = profile.WithSpecial(new SpecialProfile { Charisma = charisma });
                var picks = profile.RoleLoadouts("Wastelander", proto).Select(p => p.LoadoutName).ToArray();
                Assert.That(picks, Does.Contain(light));
                Assert.That(picks.Contains(normal), Is.EqualTo(charisma >= 5));
                Assert.That(picks.Contains(mk2), Is.EqualTo(charisma == 10));
                Assert.That(picks.Contains(blue), Is.EqualTo(charisma == 10));
                Assert.That(picks.Contains(raider), Is.EqualTo(charisma == 10));
                Assert.That(picks.Contains(army), Is.EqualTo(charisma == 10));
                Assert.That(WastelanderArmorLoadouts.Allowed("BoSMidSerf", profile,
                    proto.Index<LoadoutPrototype>(normal), proto), Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WastelanderLasersFollowBaseIntelligence()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var tiers = new Dictionary<string, int>
            {
                ["N14WeaponLaserRifleCrude"] = 5,
                ["N14WeaponLaserRevolver"] = 5,
                ["N14WeaponLaserRifle"] = 8,
                ["N14WeaponLaserPistol"] = 8,
                ["N14WeaponLaserRifleAER12"] = 10,
            };
            var profile = new HumanoidCharacterProfile().WithRoleLoadout("Wastelander",
                tiers.Keys.Select(id => new LoadoutPreference(id) { Selected = true }), proto);
            foreach (var intelligence in new[] { 4, 5, 7, 8, 9, 10, 8, 5, 4 })
            {
                profile = profile.WithSpecial(new SpecialProfile
                {
                    Intelligence = intelligence,
                    Charisma = intelligence < 5 ? 10 : 1,
                });
                var saved = profile.RoleLoadouts("Wastelander", proto).Select(p => p.LoadoutName).ToHashSet();
                foreach (var (id, minimum) in tiers)
                {
                    var gate = proto.Index<LoadoutPrototype>(id).Requirements.OfType<CharacterFactoryWeaponRequirement>().Single();
                    Assert.That(gate.CanSelect("Wastelander", profile), Is.EqualTo(intelligence >= minimum), id);
                    Assert.That(saved.Contains(id), Is.EqualTo(intelligence >= minimum), id);
                    Assert.That(gate.CanSelect("BoSMidSerf", profile), Is.EqualTo(profile.Special.Charisma >= 7), id);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FactoryWeaponsRequireCharismaAndRelockSavedPicks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var profile = new HumanoidCharacterProfile()
                .WithSpecial(new SpecialProfile { Charisma = 7 })
                .WithRoleLoadout("Wastelander", new[]
                {
                    new LoadoutPreference("N14WeaponPistol9mm") { Selected = true },
                    new LoadoutPreference("MagazineBox9mm") { Selected = true },
                    new LoadoutPreference("N14KitchenKnife") { Selected = true },
                }, proto);

            foreach (var charisma in new[] { 7, 8, 9, 10, 6, 1, 7 })
            {
                profile = profile.WithSpecial(new SpecialProfile { Charisma = charisma });
                var picks = profile.RoleLoadouts("Wastelander", proto).Select(p => p.LoadoutName).ToArray();
                Assert.That(picks.Contains("N14WeaponPistol9mm"), Is.EqualTo(charisma >= 7));
                Assert.That(picks.Contains("MagazineBox9mm"), Is.EqualTo(charisma >= 7));
                Assert.That(picks, Does.Contain("N14KitchenKnife"));
            }

            var restricted = new[]
            {
                "Gun", "BallisticAmmoProvider", "RevolverAmmoProvider", "CartridgeAmmo", "Ammo",
                "PowerCell", "HitscanBatteryAmmoProvider", "ProjectileBatteryAmmoProvider",
            };
            foreach (var loadout in proto.EnumeratePrototypes<LoadoutPrototype>())
            {
                foreach (var item in loadout.Items)
                {
                    var entity = proto.Index<EntityPrototype>(item);
                    if (!restricted.Any(entity.Components.ContainsKey))
                        continue;

                    Assert.That(loadout.Requirements.Any(r => r is CharacterFactoryWeaponRequirement && !r.Inverted),
                        Is.True, $"{loadout.ID} must check base Charisma before granting {item}.");
                }
            }
        });
        await pair.CleanReturnAsync();
    }
}
