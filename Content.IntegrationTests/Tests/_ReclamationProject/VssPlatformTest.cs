// #Reclamation Project - the VSS build of the AK, and the ready-made builds.
#nullable enable
using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._Misfits.Scope;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class VssPlatformTest
{
    private const string Vss = "RPWeaponRifleAKVSS";

    /// <summary>Two hands for everybody, however strong; one with muscle augments, the Director's own included. Every gun.</summary>
    [Test]
    public async Task MuscleAugmentsFireAnyGunWithOneHand()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.EntMan;
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        // Heavy guns take a moment to bring up after picking them up, in one hand or two, so those are fired after a wait.
        var heavy = new System.Collections.Generic.List<(string Id, EntityUid Gun, EntityUid User, bool Can)>();
        await pair.Server.WaitAssertion(() =>
        {
            bool Fires(EntityUid user, bool bothHands = false, string gun = Vss)
            {
                var uid = em.SpawnEntity(gun, map.GridCoords);
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, uid, checkActionBlocker: false), Is.True, gun);
                if (bothHands)
                    Assert.That(em.System<WieldableSystem>().TryWield(uid, em.GetComponent<WieldableComponent>(uid), user), Is.True);
                var ev = new ShotAttemptedEvent { User = user, Used = (uid, em.GetComponent<GunComponent>(uid)) };
                em.EventBus.RaiseLocalEvent(uid, ref ev);
                em.DeleteEntity(uid);
                return !ev.Cancelled;
            }

            EntityUid Person(int strength, string? augment = null)
            {
                var mob = em.SpawnEntity("MobHuman", map.GridCoords);
                Assert.That(em.System<SharedSpecialSystem>().TrySetBase(mob, SpecialStat.Strength, strength, em.EnsureComponent<SpecialComponent>(mob)), Is.True);
                if (augment != null)
                    em.System<SharedSubdermalImplantSystem>().AddImplant(mob, augment);
                return mob;
            }

            var director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(director, "RPAugDirectorMuscles");
            var (weak, strong, boosted, advanced) = (Person(5), Person(10), Person(5, "RPAugMuscleBooster"), Person(5, "RPAugMuscleBoosterAdv"));
            var guns = protos.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.Components.ContainsKey("GunRequiresWield") && p.Components.ContainsKey("Wieldable") && p.Components.ContainsKey("Gun") && p.Components.ContainsKey("Item"))
                .Select(p => p.ID).ToList();
            Assert.That(guns, Has.Count.GreaterThan(50));
            Assert.Multiple(() =>
            {
                Assert.That(Fires(weak, true), Is.True, "two hands are not enough");
                Assert.That(Fires(Person(5, "RPAugCyberHeart")), Is.False, "any augment helps");
                Assert.That(Fires(Person(5, "RPAugDirectorMuscles")), Is.True, "the Director's augment does not help somebody else");
                Assert.That(Fires(advanced), Is.True, "an advanced muscle booster does not help");
                Assert.That(Fires(director), Is.True, "the Director's augment does not help");
                foreach (var gun in guns)
                {
                    if (protos.Index<EntityPrototype>(gun).Components.ContainsKey("WieldDelay"))
                    {
                        foreach (var can in new[] { false, true })
                        {
                            var (uid, user) = (em.SpawnEntity(gun, map.GridCoords), can ? Person(5, "RPAugMuscleBooster") : Person(10));
                            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, uid, checkActionBlocker: false), Is.True, gun);
                            heavy.Add((gun, uid, user, can));
                        }
                        continue;
                    }
                    Assert.That(Fires(strong, gun: gun), Is.False, $"{gun} needs no augment");
                    Assert.That(Fires(boosted, gun: gun), Is.True, $"{gun} will not fire with one hand");
                }
            });
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(heavy, Is.Not.Empty);
            Assert.Multiple(() =>
            {
                foreach (var (id, gun, user, can) in heavy)
                {
                    var ev = new ShotAttemptedEvent { User = user, Used = (gun, em.GetComponent<GunComponent>(gun)) };
                    em.EventBus.RaiseLocalEvent(gun, ref ev);
                    Assert.That(!ev.Cancelled, Is.EqualTo(can), $"{id}, with an augment: {can}");
                }
            });
            foreach (var (_, gun, user, _) in heavy)
            {
                em.DeleteEntity(gun);
                em.DeleteEntity(user);
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>It is the one AK: its parts make the VSS, its stocks the other two, and it goes back to an AKMS.</summary>
    [Test]
    public async Task TheAkBecomesAVssAndGoesBack()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var em = pair.Server.EntMan;
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        EntityUid gun = default;
        var platforms = em.System<GunPlatformSystem>();
        var slots = em.System<ItemSlotsSystem>();
        Assert.That(protos.HasIndex<EntityPrototype>("RPWeaponRifleVSS"), Is.False, "the VSS is a gun of its own again");
        string Name() => em.GetComponent<MetaDataComponent>(gun).EntityName;
        void Fit(string id) => Assert.That(platforms.FitAt((gun, em.GetComponent<GunPlatformComponent>(gun)), protos.Index<BallisticPartPrototype>(id), false, FitGrade.Fitted), Is.True, id);

        await pair.Server.WaitAssertion(() =>
        {
            gun = em.SpawnEntity("RPWeaponRifleAK", map.GridCoords);
            Assert.That(slots.TryInsert(gun, GunAttachmentsSystem.MuzzleSlotId, em.SpawnEntity("ReclamationGunMuzzleBrake", map.GridCoords), null), Is.True);
        });
        await Pack("ak");
        await pair.Server.WaitAssertion(() =>
        {
            Fit("AKVSSBarrel");
            Fit("AKVSSChamber");
            Assert.That(Name(), Is.EqualTo("VSS"));
            Assert.That(slots.GetItemOrNull(gun, GunAttachmentsSystem.MuzzleSlotId), Is.Null, "there is a brake on the silencer");
            Assert.That(slots.TryInsert(gun, GunAttachmentsSystem.MuzzleSlotId, em.SpawnEntity("ReclamationGunMuzzleBrake", map.GridCoords), null), Is.False);
            foreach (var (stock, name) in new[] { ("RPGunStockAKVal", "AS VAL"), ("RPGunStockAKVssm", "VSSM"), ("RPBallisticPartAKWoodStock", "VSS") })
            {
                Assert.That(slots.TryInsert(gun, GunAttachmentsSystem.StockSlotId, em.SpawnEntity(stock, map.GridCoords), null), Is.True, stock);
                Assert.That(Name(), Is.EqualTo(name));
                Assert.That(slots.TryEject(gun, GunAttachmentsSystem.StockSlotId, null, out _), Is.True);
            }
            // The same scopes and handguard as the other AKs.
            Assert.That(em.HasComponent<ScopeComponent>(gun), Is.False);
            Fit("SVDScopePSO1");
            Fit("AKRailHandguard");
            Assert.That(em.HasComponent<ScopeComponent>(gun), Is.True);
        });
        await Pack("vss");
        await pair.Server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<GunPlatformComponent>(gun);
            platforms.SetPart((gun, comp), BallisticPartSlot.Barrel, null);
            platforms.SetPart((gun, comp), BallisticPartSlot.Chamber, null);
            Assert.That(Name(), Is.EqualTo("AKMS"));
            Assert.That(slots.TryInsert(gun, GunAttachmentsSystem.MuzzleSlotId, em.SpawnEntity("ReclamationGunMuzzleBrake", map.GridCoords), null), Is.True);
        });
        await Pack("ak");
        await pair.CleanReturnAsync();

        // The player's game swaps the whole set of pictures, and every layer that shows has one in it.
        async Task Pack(string pack)
        {
            await pair.RunTicksSync(20);
            await pair.Client.WaitAssertion(() => Shown(pair, gun, pack));
        }
    }

    private static void Shown(Pair.TestPair pair, EntityUid gun, string pack)
    {
        var client = pair.Client.EntMan;
        client.System<Content.Client._ReclamationProject.GunAttachments.GunAttachmentVisualSystem>().FrameUpdate(.2f);
        var uid = client.GetEntity(pair.Server.EntMan.GetNetEntity(gun));
        var sprite = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(uid);
        Assert.That(sprite.BaseRSI!.Path.ToString(), Does.EndWith($"/{pack}.rsi"));
        Assert.That(client.GetComponent<Content.Shared.Item.ItemComponent>(uid).RsiPath, Does.EndWith($"/{pack}_held.rsi"));
        Assert.That(client.GetComponent<Content.Shared.Clothing.Components.ClothingComponent>(uid).Sprite, Does.EndWith($"/{pack}_equipped.rsi"));
        Assert.That(client.GetComponent<GunAttachmentsComponent>(uid).HeldScale, Is.EqualTo(pack == "vss" ? .72f : .55f));
        foreach (var layer in sprite.AllLayers.OfType<Robust.Client.GameObjects.SpriteComponent.Layer>().Where(layer => layer.Visible))
            Assert.That(layer.ActualRsi!.TryGetState(layer.State, out _), Is.True, $"no picture called {layer.State}");
    }

    /// <summary>
    /// The ready-made builds: the plain gun with nothing extra on it, loaded with its own round, looking the same in the spawn
    /// menu as in the game, and it fires.
    /// </summary>
    [Test]
    public async Task TheReadyMadeBuildsAreWhole()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var em = pair.Server.EntMan;
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        var builds = protos.EnumeratePrototypes<EntityPrototype>().Where(p => p.Parents?.Contains("RPWeaponRifleAK") == true).ToList();
        var looks = protos.Index<EntityPrototype>("RPWeaponRifleAK").TryGetComponent<GunPlatformComponent>(out var ak, em.ComponentFactory) ? ak.Looks : null;
        var guns = new System.Collections.Generic.Dictionary<string, EntityUid>();
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.CfgMan.SetCVar(Content.Shared._Misfits.CCVar.PerformanceCVars.GunPrediction, false);
            foreach (var build in builds)
            {
                var gun = guns[build.ID] = em.SpawnEntity(build.ID, map.GridCoords);
                var user = em.SpawnEntity("MobHuman", map.GridCoords);
                Assert.That(em.GetComponent<MetaDataComponent>(gun).EntityName, Is.EqualTo(build.Name), build.ID);
                foreach (var slot in new[] { GunAttachmentsSystem.MuzzleSlotId, GunAttachmentsSystem.HoloSlotId })
                    Assert.That(em.System<ItemSlotsSystem>().GetItemOrNull(gun, slot), Is.Null, $"{build.ID} has something extra on it");
                Assert.That(em.GetComponent<GunPlatformComponent>(gun).Fitted.ContainsKey(BallisticPartSlot.Optic), Is.False);
                Assert.That(em.HasComponent<ScopeComponent>(gun), Is.False, $"{build.ID} has a scope");
                Assert.That(em.System<ItemSlotsSystem>().GetItemOrNull(gun, "gun_magazine"), Is.Not.Null, $"{build.ID} has no magazine");
                Assert.That(em.System<ItemSlotsSystem>().GetItemOrNull(gun, "gun_chamber"), Is.Not.Null, $"{build.ID} has nothing in the chamber");
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, gun), Is.True);
                em.System<SharedGunSystem>().SetBoltClosed(gun, em.GetComponent<ChamberMagazineAmmoProviderComponent>(gun), true);
                Assert.That(em.System<WieldableSystem>().TryWield(gun, em.GetComponent<WieldableComponent>(gun), user), Is.True);
            }
            // Every look the AK can have is there ready-made.
            var made = guns.Values.Select(gun => em.GetComponent<GunPlatformComponent>(gun).Look).ToHashSet();
            Assert.That(looks!.Select(look => look.State).Where(state => !made.Contains(state)).Distinct(), Is.Empty);
        });
        await pair.RunTicksSync(90);
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var (id, gun) in guns)
            {
                int Rounds()
                {
                    var ev = new GetAmmoCountEvent();
                    em.EventBus.RaiseLocalEvent(gun, ref ev);
                    return ev.Count;
                }
                var before = Rounds();
                em.System<SharedGunSystem>().AttemptShoot(em.GetComponent<TransformComponent>(gun).ParentUid, gun, em.GetComponent<GunComponent>(gun), map.GridCoords.Offset(new Vector2(6, 0)));
                Assert.That(Rounds(), Is.LessThan(before), $"{id} does not fire");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Every magazine goes in, and it fires its own quiet round at 35 a shot.</summary>
    [TestCase("RPMagazine939", 10, 35f)]
    [TestCase("RPMagazine939Long", 20, 35f)]
    [TestCase("RPMagazine939Extended", 30, 35f)]
    [TestCase("RPMagazine939AP", 10, 32f)]
    public async Task ItFiresItsOwnRound(string magazine, int rounds, float damage)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var em = pair.Server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid user = default, gun = default;
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.CfgMan.SetCVar(Content.Shared._Misfits.CCVar.PerformanceCVars.GunPrediction, false);
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            gun = em.SpawnEntity(Vss, map.GridCoords);
            var slots = em.System<ItemSlotsSystem>();
            foreach (var slot in new[] { "gun_magazine", "gun_chamber" })
            {
                if (slots.TryEject(gun, slot, null, out var old))
                    em.DeleteEntity(old);
            }
            var item = em.SpawnEntity(magazine, map.GridCoords);
            Assert.That(em.System<TapedMagazineSystem>().Rounds(item), Is.EqualTo(rounds));
            Assert.That(slots.TryInsert(gun, "gun_magazine", item, null), Is.True);
            Assert.That(slots.TryInsert(gun, "gun_magazine", em.SpawnEntity("Magazine762Rifle", map.GridCoords), null), Is.False, "it takes AK magazines");
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, gun), Is.True);
            var chamber = em.GetComponent<ChamberMagazineAmmoProviderComponent>(gun);
            em.System<SharedGunSystem>().SetBoltClosed(gun, chamber, false);
            em.System<SharedGunSystem>().SetBoltClosed(gun, chamber, true);
            Assert.That(em.System<WieldableSystem>().TryWield(gun, em.GetComponent<WieldableComponent>(gun), user), Is.True);
        });
        await pair.RunTicksSync(90);
        await pair.Server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<GunComponent>(gun);
            Assert.That((comp.SoundGunshotModified as SoundCollectionSpecifier)?.Collection?.Id, Is.EqualTo("RPSuppressedRifleGunshot"));
            em.System<SharedGunSystem>().AttemptShoot(user, gun, comp, map.GridCoords.Offset(new Vector2(6, 0)));
            var shot = em.EntityQuery<ProjectileComponent, MetaDataComponent>(true).Single(e => e.Item2.EntityPrototype?.ID.StartsWith("RPBullet939") == true);
            Assert.That(shot.Item1.Damage.GetTotal().Float(), Is.EqualTo(damage).Within(0.1f));
        });
        await pair.CleanReturnAsync();
    }
}
