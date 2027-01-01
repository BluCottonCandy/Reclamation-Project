#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared.Weapons.Ranged;
using Content.IntegrationTests.Pair;
using Content.Shared._Misfits.CCVar;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>The bench-fitted parts, tested by pulling the trigger on a gun that has them on.</summary>
[TestFixture]
public sealed class GunAttachmentPartsFiringTest
{
    private const string Ak = "RPWeaponRifleAK";

    private sealed class Range
    {
        public TestPair Pair = default!;
        public IEntityManager Ents = default!;
        public EntityCoordinates Here;
        public EntityUid User;
        public EntityUid Gun;
        public bool Prediction;

        public GunComponent Comp => Ents.GetComponent<GunComponent>(Gun);
        public GunAttachmentsComponent Parts => Ents.GetComponent<GunAttachmentsComponent>(Gun);
        public T Sys<T>() where T : IEntitySystem => Ents.System<T>();

        public EntityUid Fit(string slot, string part)
        {
            var item = Ents.SpawnEntity(part, Here);
            Assert.That(Sys<ItemSlotsSystem>().TryInsert(Gun, slot, item, null), Is.True, $"{part} would not go on");
            return item;
        }

        public int Ammo()
        {
            var ev = new GetAmmoCountEvent();
            Ents.EventBus.RaiseLocalEvent(Gun, ref ev);
            return ev.Count;
        }

        /// <summary>One pull of the trigger. True if a round left the gun.</summary>
        public bool Shoot(Vector2 aim)
        {
            var before = Ammo();
            Assert.That(before, Is.GreaterThan(0), "the test gun has run dry");
            Sys<SharedGunSystem>().AttemptShoot(User, Gun, Comp, Here.Offset(aim));
            return Ammo() < before;
        }

        /// <summary>The damage of everything in the air of one kind: one round, or all the pellets of a shell.</summary>
        public float Hurt(string prototype) => Ents.EntityQuery<ProjectileComponent, MetaDataComponent>(true)
            .Where(e => e.Item2.EntityPrototype?.ID.StartsWith(prototype) == true).Sum(e => e.Item1.Damage.GetTotal().Float());

        public int Count(string prototype) => Ents.EntityQuery<ProjectileComponent, MetaDataComponent>(true)
            .Count(e => e.Item2.EntityPrototype?.ID == prototype);
    }

    private static async Task<Range> Setup(string gun = Ak)
    {
        var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var range = new Range { Pair = pair, Ents = pair.Server.ResolveDependency<IEntityManager>(), Here = map.GridCoords };
        await pair.Server.WaitAssertion(() =>
        {
            var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
            range.Prediction = cfg.GetCVar(PerformanceCVars.GunPrediction);
            cfg.SetCVar(PerformanceCVars.GunPrediction, false);
            range.User = range.Ents.SpawnEntity("MobHuman", map.GridCoords);
            range.Gun = range.Ents.SpawnEntity(gun, map.GridCoords);
            Assert.That(range.Sys<SharedHandsSystem>().TryPickupAnyHand(range.User, range.Gun), Is.True);
            // Guns start with the bolt open, and somebody has to rack them.
            if (range.Ents.TryGetComponent<ChamberMagazineAmmoProviderComponent>(range.Gun, out var chamber))
                range.Sys<SharedGunSystem>().SetBoltClosed(range.Gun, chamber, true);
            // And a rifle only fires from both hands.
            if (range.Ents.HasComponent<GunRequiresWieldComponent>(range.Gun))
                Assert.That(range.Sys<WieldableSystem>().TryWield(range.Gun,
                    range.Ents.GetComponent<WieldableComponent>(range.Gun), range.User), Is.True);
        });
        // Picking a gun up delays its first shot.
        await pair.RunTicksSync(90);
        return range;
    }

    private static async Task Finish(Range range)
    {
        await range.Pair.Server.WaitPost(() => range.Pair.Server.ResolveDependency<IConfigurationManager>()
            .SetCVar(PerformanceCVars.GunPrediction, range.Prediction));
        await range.Pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheTargetSightKnowsItsOwn()
    {
        // It is laser gun hardware, so that is what it is tested on.
        var r = await Setup("N14WeaponLaserRifle");
        EntityUid other = default;
        var aim = new Vector2(8, 0);

        await r.Pair.Server.WaitAssertion(() =>
        {
            r.Fit(GunAttachmentsSystem.HoloSlotId, "ReclamationGunIffSight");
            Assert.That(r.Shoot(aim), Is.False, "an outsider could shoot it");
            r.Sys<NpcFactionSystem>().AddFaction(r.User, "Institute");
            Assert.That(r.Shoot(aim), Is.True, "Institute staff could not shoot it");
            other = r.Ents.SpawnEntity("MobHuman", r.Here.Offset(new Vector2(4, 0)));
        });
        await r.Pair.RunTicksSync(30);
        await r.Pair.Server.WaitAssertion(() =>
        {
            Assert.That(r.Shoot(aim), Is.True, "it protected a stranger");
            r.Sys<NpcFactionSystem>().AddFaction(other, "Institute");
        });
        await r.Pair.RunTicksSync(30);
        await r.Pair.Server.WaitAssertion(() =>
        {
            r.Sys<SharedTransformSystem>().SetCoordinates(other, r.Here.Offset(new Vector2(4, 0)));
            Assert.That(r.Shoot(aim), Is.False, "it fired through one of its own");
            Assert.That(r.Shoot(new Vector2(4, 0)), Is.False, "it fired straight at one of its own");
            Assert.That(r.Shoot(new Vector2(-8, 0)), Is.True, "it would not fire the other way");
        });
        await r.Pair.RunTicksSync(30);
        await r.Pair.Server.WaitAssertion(() =>
        {
            r.Sys<SharedTransformSystem>().SetCoordinates(other, r.Here.Offset(new Vector2(4, 0)));
            r.Sys<MobStateSystem>().ChangeMobState(other, MobState.Dead);
            Assert.That(r.Shoot(aim), Is.True, "a body on the floor blocked the shot");
        });
        await Finish(r);
    }

    [Test]
    public async Task TheSuppressorFoulsAndTheBenchCleansIt()
    {
        var r = await Setup();
        EntityUid can = default;
        float clean = 0;
        await r.Pair.Server.WaitAssertion(() =>
        {
            can = r.Fit(GunAttachmentsSystem.MuzzleSlotId, "ReclamationGunSealedSuppressor");
            clean = r.Comp.ProjectileSpeedModified;
            r.Ents.GetComponent<GunFoulingSuppressorComponent>(can).RoundsFired = 59;
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.True);
            Assert.That(r.Comp.ProjectileSpeedModified, Is.LessThan(clean * 0.8f), "the sixtieth round did not foul it");

            var slots = r.Sys<ItemSlotsSystem>();
            Assert.That(slots.TryEject(r.Gun, GunAttachmentsSystem.MuzzleSlotId, null, out _), Is.True);
            var bench = r.Ents.SpawnEntity("RPGunsmithBench", r.Here.Offset(new Vector2(0, 1)));
            // The Institute can use any gunsmith bench or not; what is being tested is the cleaning.
            r.Ents.GetComponent<Content.Shared._ReclamationProject.GunPlatforms.GunsmithBenchComponent>(bench).SmartEnough = 0;
            r.Ents.EventBus.RaiseLocalEvent(bench, new InteractUsingEvent(r.User, can, bench, r.Here));
            Assert.That(r.Ents.GetComponent<GunFoulingSuppressorComponent>(can).RoundsFired, Is.Zero, "the bench did not strip it");
            Assert.That(slots.TryInsert(r.Gun, GunAttachmentsSystem.MuzzleSlotId, can, null), Is.True);
            Assert.That(r.Comp.ProjectileSpeedModified, Is.EqualTo(clean).Within(1e-3f));
        });
        await Finish(r);
    }

    [TestCase("ReclamationGunUnderLauncher", "40mmGrenadeFrag", "GrenadeProjectile", 1, 1)]
    [TestCase("ReclamationGunUnderLauncher", "GrenadeFrag", "BulletGrenadeFrag", 1, 1)]
    [TestCase("ReclamationGunMasterkey", "N14ShellShotgun12", "PelletShotgun12", 3, 6)]
    [TestCase("ReclamationGunMasterkey", "ShellShotgun", "PelletShotgun", 3, 2)]
    public async Task UnderbarrelWeaponsReallyShoot(string part, string round, string projectile, int capacity, int least)
    {
        var r = await Setup();
        EntityUid target = default;
        await r.Pair.Server.WaitAssertion(() =>
        {
            var under = r.Fit(GunAttachmentsSystem.UnderSlotId, part);
            Assert.That(r.Parts.UnderbarrelAction, Is.Not.Null, "fitting it while holding the gun gave no button");

            // Load it on the gun, the way a player would: click the gun with a round.
            for (var i = 0; i < capacity; i++)
                Load(r, round);
            Assert.That(Loaded(r, under), Is.EqualTo(capacity));
            var extra = Load(r, round);
            Assert.That(Loaded(r, under), Is.EqualTo(capacity), "it took more than it holds");
            r.Ents.DeleteEntity(extra);

            target = r.Ents.SpawnEntity("MobHuman", r.Here.Offset(new Vector2(3, 0)));
        });
        await r.Pair.RunTicksSync(5);
        await r.Pair.Server.WaitAssertion(() =>
        {
            var rifle = r.Ammo();
            Fire(r, new Vector2(3, 0));
            var flying = r.Ents.EntityQuery<ProjectileComponent, MetaDataComponent, PhysicsComponent>(true)
                .Where(e => e.Item2.EntityPrototype?.ID.StartsWith(projectile) == true).ToList();
            Assert.That(flying, Has.Count.GreaterThanOrEqualTo(least), "nothing real came out of the tube");
            Assert.That(flying.All(e => e.Item3.LinearVelocity.X > 5f), Is.True, "it is not flying at the target");
            Assert.That(Loaded(r, r.Parts.UnderSlot.Item!.Value), Is.EqualTo(capacity - 1), "it did not use one round");
            Assert.That(r.Ammo(), Is.EqualTo(rifle), "it used the rifle's own ammunition");
            Fire(r, new Vector2(3, 0));
            Assert.That(Loaded(r, r.Parts.UnderSlot.Item!.Value), Is.EqualTo(capacity - 1), "it ignored its cooldown");
        });
        await r.Pair.RunTicksSync(60);
        await r.Pair.Server.WaitAssertion(() =>
        {
            if (r.Ents.Deleted(target))
                return; // Blown to pieces counts as a hit.
            Assert.That(r.Ents.GetComponent<DamageableComponent>(target).TotalDamage.Float(), Is.GreaterThan(0f),
                "the target took no damage");
        });
        await Finish(r);
    }

    [Test]
    public async Task UnderbarrelRefusesSpentAndWrongRoundsAndCanBeEmptied()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            var under = r.Fit(GunAttachmentsSystem.UnderSlotId, "ReclamationGunMasterkey");
            Load(r, "40mmGrenadeFrag");
            Assert.That(Loaded(r, under), Is.Zero, "the shotgun took a grenade");
            var spent = r.Ents.SpawnEntity("N14ShellShotgun12", r.Here);
            r.Ents.GetComponent<CartridgeAmmoComponent>(spent).Spent = true;
            r.Ents.EventBus.RaiseLocalEvent(r.Gun, new InteractUsingEvent(r.User, spent, r.Gun, r.Here));
            Assert.That(Loaded(r, under), Is.Zero, "it took an empty shell");

            Load(r, "N14ShellShotgun12");
            Load(r, "N14ShellShotgun12");
            Assert.That(r.Sys<ItemSlotsSystem>().TryEject(r.Gun, GunAttachmentsSystem.UnderSlotId, null, out _), Is.True);
            Assert.That(r.Ents.EntityExists(r.Parts.UnderSlot.Item), Is.False);
            r.Ents.EventBus.RaiseLocalEvent(under, new UseInHandEvent(r.User));
            Assert.That(Loaded(r, under), Is.Zero, "it would not give its shells back");
        });
        await Finish(r);
    }

    [Test]
    public async Task TheLightBoltIsFasterAndAJamStopsTheGun()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            var bare = r.Comp.FireRateModified;
            r.Fit(GunAttachmentsSystem.BoltSlotId, "ReclamationGunLightBolt");
            Assert.That(r.Comp.FireRateModified, Is.EqualTo(bare / 0.72f).Within(1e-3f));
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.True);
            Assert.That(r.Parts.BoltHeat > 0f || r.Parts.BoltJammedUntil > TimeSpan.Zero, Is.True, "firing did not heat the bolt");
            r.Parts.BoltJammedUntil = r.Pair.Server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromSeconds(1);
        });
        await r.Pair.RunTicksSync(15);
        await r.Pair.Server.WaitAssertion(() => Assert.That(r.Shoot(new Vector2(6, 0)), Is.False, "it fired while jammed"));
        await r.Pair.RunTicksSync(60);
        await r.Pair.Server.WaitAssertion(() => Assert.That(r.Shoot(new Vector2(6, 0)), Is.True, "the jam never cleared"));
        await Finish(r);
    }

    /// <summary>The AK hits harder than the server's 7.62 on its own, and only the AK: the round itself is not touched.</summary>
    [Test]
    [TestCase(Ak, 30f)]
    [TestCase("N14WeaponRifle762SKS", 24f)]
    public async Task ThePlainRifleDoesItsDamage(string gun, float damage)
    {
        var r = await Setup(gun);
        await r.Pair.Server.WaitAssertion(() =>
        {
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.True);
            Assert.That(r.Hurt("N14Bullet762"), Is.EqualTo(damage).Within(0.1f));
        });
        await Finish(r);
    }

    /// <summary>Barrel and chamber together make an SVD; one without the other will not fire.</summary>
    [Test]
    public async Task ABarrelAndAChamberMakeAnSvd()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            var platforms = r.Sys<Content.Server._ReclamationProject.GunPlatforms.GunPlatformSystem>();
            var protos = r.Pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
            var slots = r.Sys<ItemSlotsSystem>();
            var comp = r.Ents.GetComponent<Content.Shared._ReclamationProject.GunPlatforms.GunPlatformComponent>(r.Gun);
            bool Put(string part) => platforms.FitAt((r.Gun, comp),
                protos.Index<Content.Shared._ReclamationProject.GunPlatforms.BallisticPartPrototype>(part), false,
                Content.Shared._ReclamationProject.GunPlatforms.FitGrade.Fitted);
            bool Load(string magazine) => slots.TryInsert(r.Gun, "gun_magazine", r.Ents.SpawnEntity(magazine, r.Here), null);

            Assert.That(Put("AKDragunovBarrel"), Is.True);
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.False, "it fired 7.62 down a .308 barrel");
            Assert.That(Put("AKDragunovChamber"), Is.True);

            Assert.That(slots.GetItemOrNull(r.Gun, "gun_magazine"), Is.Null, "the AK magazine stayed in it");
            Assert.That(slots.GetItemOrNull(r.Gun, "gun_chamber"), Is.Null, "the AK round stayed in it");
            Assert.That(r.Comp.AvailableModes, Is.EqualTo(SelectiveFire.SemiAuto));
            Assert.That(r.Comp.SelectedMode, Is.EqualTo(SelectiveFire.SemiAuto));
            Assert.That(Load("Magazine762Rifle"), Is.False, "it still takes AK magazines");
            Assert.That(Load("Magazine308RifleSniper"), Is.True, "it will not take its own magazine");
            Assert.That(r.Ammo(), Is.EqualTo(10));

            // Rack it, the way a player would after a fresh magazine.
            var guns = r.Sys<SharedGunSystem>();
            var chamber = r.Ents.GetComponent<ChamberMagazineAmmoProviderComponent>(r.Gun);
            guns.SetBoltClosed(r.Gun, chamber, false, r.User);
            guns.SetBoltClosed(r.Gun, chamber, true, r.User);
        });
        await r.Pair.RunTicksSync(60);
        await r.Pair.Server.WaitAssertion(() =>
        {
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.True, "the finished SVD will not fire");

            // And back to an AK again.
            var platforms = r.Sys<Content.Server._ReclamationProject.GunPlatforms.GunPlatformSystem>();
            var comp = r.Ents.GetComponent<Content.Shared._ReclamationProject.GunPlatforms.GunPlatformComponent>(r.Gun);
            platforms.TakeOff((r.Gun, comp), Content.Shared._ReclamationProject.GunPlatforms.BallisticPartSlot.Barrel, r.User);
            platforms.TakeOff((r.Gun, comp), Content.Shared._ReclamationProject.GunPlatforms.BallisticPartSlot.Chamber, r.User);
            Assert.That(r.Comp.AvailableModes, Is.EqualTo(SelectiveFire.SemiAuto | SelectiveFire.FullAuto));
            Assert.That(r.Sys<ItemSlotsSystem>().TryInsert(r.Gun, "gun_magazine",
                r.Ents.SpawnEntity("Magazine762Rifle", r.Here), null), Is.True, "it will not go back to AK magazines");
        });
        await Finish(r);
    }

    /// <summary>The other calibres: each takes its own magazine, refuses the AK's, and shoots its own round.</summary>
    [Test]
    [TestCase("AKVityazBarrel", "AKVityazChamber", "N14MagazineSMG9mm", 31, 8.5f, "N14Bullet9mm", 13f)]
    [TestCase("AKSaigaBarrel", "AKSaigaChamber", "RPMagazineSaiga", 8, 2.2f, "PelletShotgun12", 40f)]
    [TestCase("AKMarksmanBarrel", "AKDragunovChamber", "Magazine308Rifle", 21, 3f, "N14Bullet308", 38f)]
    [TestCase("AKFiftyBarrel", "AKFiftyChamber", "RPMagazineFifty", 10, 1.3f, "RPBullet50", 50f)]
    public async Task TheOtherCalibresShoot(string barrel, string chamberPart, string magazine, int rounds, float rate, string bullet, float damage)
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            var platforms = r.Sys<Content.Server._ReclamationProject.GunPlatforms.GunPlatformSystem>();
            var protos = r.Pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
            var slots = r.Sys<ItemSlotsSystem>();
            var comp = r.Ents.GetComponent<Content.Shared._ReclamationProject.GunPlatforms.GunPlatformComponent>(r.Gun);
            bool Put(string part) => platforms.FitAt((r.Gun, comp),
                protos.Index<Content.Shared._ReclamationProject.GunPlatforms.BallisticPartPrototype>(part), false,
                Content.Shared._ReclamationProject.GunPlatforms.FitGrade.Fitted);

            Assert.That(Put(barrel), Is.True);
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.False, "it fired with only the barrel on");
            Assert.That(Put(chamberPart), Is.True);
            Assert.That(slots.TryInsert(r.Gun, "gun_magazine", r.Ents.SpawnEntity("Magazine762Rifle", r.Here), null), Is.False);
            Assert.That(slots.TryInsert(r.Gun, "gun_magazine", r.Ents.SpawnEntity(magazine, r.Here), null), Is.True);
            Assert.That(r.Ammo(), Is.EqualTo(rounds));
            Assert.That(r.Comp.FireRateModified, Is.EqualTo(rate).Within(.05f));
            var guns = r.Sys<SharedGunSystem>();
            var chamber = r.Ents.GetComponent<ChamberMagazineAmmoProviderComponent>(r.Gun);
            guns.SetBoltClosed(r.Gun, chamber, false, r.User);
            guns.SetBoltClosed(r.Gun, chamber, true, r.User);
        });
        await r.Pair.RunTicksSync(60);
        await r.Pair.Server.WaitAssertion(() =>
        {
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.True, "it will not fire");
            Assert.That(r.Ents.EntityQuery<ProjectileComponent, MetaDataComponent>(true)
                .Any(e => e.Item2.EntityPrototype?.ID.StartsWith(bullet) == true), Is.True, $"no {bullet} came out");
            Assert.That(r.Hurt(bullet), Is.EqualTo(damage).Within(0.1f), "damage a shot");
        });
        await Finish(r);
    }

    /// <summary>Every mix of parts and bolts, all fitted as well as they can be: never over 40% faster than the plain gun.</summary>
    [Test]
    [TestCase(Ak, "ak")]
    [TestCase("RPWeaponRifleSVD", "svd")]
    public async Task NothingShootsMoreThanFortyPercentFaster(string gun, string platform)
    {
        var r = await Setup(gun);
        await r.Pair.Server.WaitAssertion(() =>
        {
            var comp = r.Ents.GetComponent<Content.Shared._ReclamationProject.GunPlatforms.GunPlatformComponent>(r.Gun);
            var parts = r.Pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>()
                .EnumeratePrototypes<Content.Shared._ReclamationProject.GunPlatforms.BallisticPartPrototype>()
                .Where(p => p.Platforms.Contains(platform) && p.Stats.ContainsKey(Content.Shared._ReclamationProject.GunPlatforms.BallisticStat.FireRate))
                .GroupBy(p => p.Slot).ToList();
            var builds = new List<List<Content.Shared._ReclamationProject.GunPlatforms.BallisticPartPrototype>> { new() };
            foreach (var slot in parts)
                builds = builds.SelectMany(b => slot.Select(p => b.Append(p).ToList()).Append(b)).ToList();
            Assert.That(builds, Has.Count.GreaterThan(20));

            var slots = r.Sys<ItemSlotsSystem>();
            var limited = 0;
            foreach (var bolt in new[] { null, "ReclamationGunLightBolt", "ReclamationGunSquadBolt" })
            {
                if (slots.GetItemOrNull(r.Gun, GunAttachmentsSystem.BoltSlotId) is { } old)
                    r.Ents.DeleteEntity(old);
                if (bolt != null && slots.TryInsert(r.Gun, GunAttachmentsSystem.BoltSlotId, r.Ents.SpawnEntity(bolt, r.Here), null) is false)
                    continue;
                foreach (var build in builds)
                foreach (var match in new[] { false, true })
                {
                    comp.Fitted = build.ToDictionary(p => p.Slot, p => new Content.Shared._ReclamationProject.GunPlatforms.FittedBallisticPart
                        { Part = p.ID, Match = match, Grade = Content.Shared._ReclamationProject.GunPlatforms.FitGrade.Tuned });
                    r.Sys<SharedGunSystem>().RefreshModifiers(r.Gun);
                    var own = build.Where(p => p.Slot == Content.Shared._ReclamationProject.GunPlatforms.BallisticPartSlot.Chamber)
                        .Select(p => p.Stats[Content.Shared._ReclamationProject.GunPlatforms.BallisticStat.FireRate]).DefaultIfEmpty(1f).Single();
                    var most = comp.StockFireRate * own * 1.4f;
                    Assert.That(r.Comp.FireRateModified, Is.LessThanOrEqualTo(most + 1e-3f), $"{bolt} + {string.Join(" + ", build.Select(p => p.ID))}");
                    if (r.Comp.FireRateModified > most - 1e-3f)
                        limited++;
                }
            }
            Assert.That(limited, Is.GreaterThan(0), "nothing ever reached the limit");
        });
        await Finish(r);
    }

    /// <summary>The squad bolt is six to seven rounds a second on the heavy barrel, and nothing without it.</summary>
    [Test]
    public async Task TheSquadBoltNeedsTheHeavyBarrel()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            var platforms = r.Sys<Content.Server._ReclamationProject.GunPlatforms.GunPlatformSystem>();
            var protos = r.Pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
            var comp = r.Ents.GetComponent<Content.Shared._ReclamationProject.GunPlatforms.GunPlatformComponent>(r.Gun);
            void Put(string part) => Assert.That(platforms.FitAt((r.Gun, comp),
                protos.Index<Content.Shared._ReclamationProject.GunPlatforms.BallisticPartPrototype>(part), false,
                Content.Shared._ReclamationProject.GunPlatforms.FitGrade.Fitted), Is.True);
            var bare = r.Comp.FireRateModified;
            r.Fit(GunAttachmentsSystem.BoltSlotId, "ReclamationGunSquadBolt");
            Assert.That(r.Comp.FireRateModified, Is.EqualTo(bare).Within(1e-3f), "it sped up a thin barrel");
            Put("AKHeavyBarrel");
            Assert.That(r.Comp.FireRateModified, Is.InRange(6f, 6.5f));
            Put("AKBeltFeed");
            Put("AKPolishedBolt");
            Assert.That(r.Comp.FireRateModified, Is.EqualTo(7f).Within(1e-3f), "it went over the limit");
        });
        await Finish(r);
    }

    /// <summary>Armour-piercing is better on armour, hollow-point rips bare skin and stops on armour.</summary>
    [Test]
    public async Task SpecialRoundsCareAboutArmour()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            float Hit(string bullet, bool armoured)
            {
                var target = r.Ents.SpawnEntity("MobHuman", r.Here.Offset(new Vector2(3, 0)));
                if (armoured)
                    Assert.That(r.Sys<Content.Shared.Inventory.InventorySystem>().TryEquip(target,
                        r.Ents.SpawnEntity("ClothingOuterArmorBasic", r.Here), "outerClothing", silent: true, force: true), Is.True);
                var round = r.Ents.SpawnEntity(bullet, r.Here);
                var projectile = r.Ents.GetComponent<ProjectileComponent>(round);
                var ev = new ProjectileHitEvent(projectile.Damage, target, r.User);
                r.Ents.EventBus.RaiseLocalEvent(round, ref ev);
                r.Sys<DamageableSystem>().TryChangeDamage(target, ev.Damage, origin: r.User, damageSource: round);
                var total = r.Ents.GetComponent<DamageableComponent>(target).TotalDamage.Float();
                r.Ents.DeleteEntity(target);
                if (r.Ents.EntityExists(round))
                    r.Ents.DeleteEntity(round);
                return total;
            }

            foreach (var (plain, special) in new[] { ("N14Bullet762", "RPBullet762"), ("N14Bullet9mm", "RPBullet9mm"), ("N14Bullet308", "RPBullet308") })
            {
                Assert.That(Hit(plain, true), Is.LessThan(Hit(plain, false)), "the test vest does nothing");
                Assert.That(Hit(special + "HP", false), Is.GreaterThan(Hit(plain, false)), $"{special}HP bare");
                Assert.That(Hit(special + "HP", true), Is.LessThan(Hit(plain, true)), $"{special}HP on armour");
                Assert.That(Hit(special + "AP", false), Is.LessThan(Hit(plain, false)), $"{special}AP bare");
                Assert.That(Hit(special + "AP", true), Is.GreaterThan(Hit(plain, true)), $"{special}AP on armour");
                Assert.That(Hit(special + "AP", true), Is.LessThan(Hit(special + "AP", false)), $"armour does nothing to {special}AP");
            }
        });
        await Finish(r);
    }

    /// <summary>
    /// Armour-piercing is a better round against armour, not one that skips it: every suit takes the same share off it as
    /// off the normal round.
    /// </summary>
    [Test]
    public async Task ArmourStopsEveryRoundAndApBeatsPlates()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            float Hit(string bullet, string? suit)
            {
                var target = r.Ents.SpawnEntity("MobHuman", r.Here.Offset(new Vector2(3, 0)));
                if (suit != null)
                    Assert.That(r.Sys<Content.Shared.Inventory.InventorySystem>().TryEquip(target,
                        r.Ents.SpawnEntity(suit, r.Here), "outerClothing", silent: true, force: true), Is.True, suit);
                var round = r.Ents.SpawnEntity(bullet, r.Here);
                var ev = new ProjectileHitEvent(new DamageSpecifier(r.Ents.GetComponent<ProjectileComponent>(round).Damage), target, r.User);
                r.Ents.EventBus.RaiseLocalEvent(round, ref ev);
                var before = r.Ents.GetComponent<DamageableComponent>(target).TotalDamage.Float();
                Assert.That(before, Is.Zero, $"{bullet} did damage before the armour was asked");
                r.Sys<DamageableSystem>().TryChangeDamage(target, ev.Damage, origin: r.User, damageSource: round);
                var total = r.Ents.GetComponent<DamageableComponent>(target).TotalDamage.Float();
                r.Ents.DeleteEntity(target);
                r.Ents.DeleteEntity(round);
                return total;
            }

            Assert.Multiple(() =>
            {
                foreach (var suit in new[] { null, "N14ClothingOuterLeatherArmor", "N14ClothingOuterMetalArmor", "N14ClothingOuterCombatArmor",
                             "N14ClothingOuterCombatArmorMK3", "N14ClothingOuterPowerArmorT45", "N14ClothingOuterPowerArmorT60", "N14ClothingOuterPowerArmorT51" })
                foreach (var (plain, ap) in new[] { ("N14Bullet762", "RPBullet762AP"), ("N14Bullet9mm", "RPBullet9mmAP"), ("N14Bullet308", "RPBullet308AP"), ("RPBullet50", "RPBullet50AP"), ("PelletShotgun12", "RPPellet12Flechette") })
                {
                    var normal = Hit(plain, suit);
                    var special = Hit(ap, suit);
                    if (suit == null)
                        Assert.That(special, Is.LessThan(normal), $"{ap} on bare skin");
                    else
                    {
                        Assert.That(special, Is.LessThan(Hit(plain, null)), $"{ap} skips {suit}");
                        if (suit.Contains("PowerArmor"))
                        {
                            // The plates still hold, so most of it stops there, but far more of an AP round gets by.
                            var least = ap == "RPPellet12Flechette" ? 1.8f : 2.8f;
                            Assert.That(special / normal, Is.GreaterThan(least), $"{ap} hardly beats a normal round on {suit}");
                            Assert.That(special, Is.LessThan(Hit(plain, "N14ClothingOuterCombatArmor")), $"{ap} does not care about {suit}");
                            continue;
                        }
                        // What is left of each hit, less the bonus the round gets for hitting armour.
                        var bonus = ap == "RPPellet12Flechette" ? 1.4f : 1.25f;
                        Assert.That(special / (Hit(ap, null) * bonus), Is.EqualTo(normal / Hit(plain, null)).Within(0.02f), $"{ap} on {suit}");
                    }
                }
            });
        });
        await Finish(r);
    }

    /// <summary>Overpressure hits about a fifth harder, armour or not, and each shot throws the gun further off.</summary>
    [Test]
    public async Task OverpressureHitsHarderAndKicks()
    {
        var r = await Setup();
        var slots = r.Sys<ItemSlotsSystem>();
        await r.Pair.Server.WaitAssertion(() =>
        {
            float Hit(string bullet, string? suit)
            {
                var target = r.Ents.SpawnEntity("MobHuman", r.Here.Offset(new Vector2(3, 0)));
                if (suit != null)
                    Assert.That(r.Sys<Content.Shared.Inventory.InventorySystem>().TryEquip(target,
                        r.Ents.SpawnEntity(suit, r.Here), "outerClothing", silent: true, force: true), Is.True, suit);
                var round = r.Ents.SpawnEntity(bullet, r.Here);
                var ev = new ProjectileHitEvent(new DamageSpecifier(r.Ents.GetComponent<ProjectileComponent>(round).Damage), target, r.User);
                r.Ents.EventBus.RaiseLocalEvent(round, ref ev);
                r.Sys<DamageableSystem>().TryChangeDamage(target, ev.Damage, origin: r.User, damageSource: round);
                var total = r.Ents.GetComponent<DamageableComponent>(target).TotalDamage.Float();
                r.Ents.DeleteEntity(target);
                r.Ents.DeleteEntity(round);
                return total;
            }

            foreach (var (plain, hot) in new[] { ("N14Bullet762", "RPBullet762OP"), ("N14Bullet9mm", "RPBullet9mmOP"), ("N14Bullet308", "RPBullet308OP"), ("PelletShotgun12", "RPPellet12OP"), ("RPBullet50", "RPBullet50OP") })
            foreach (var suit in new[] { null, "N14ClothingOuterCombatArmor", "N14ClothingOuterPowerArmorT60" })
                Assert.That(Hit(hot, suit) / Hit(plain, suit), Is.InRange(1.15f, 1.27f), $"{hot} on {suit ?? "bare skin"}");

            Assert.That(slots.TryEject(r.Gun, "gun_magazine", null, out _), Is.True);
            Assert.That(slots.TryInsert(r.Gun, "gun_magazine", r.Ents.SpawnEntity("RPMagazine762RifleOP", r.Here), null), Is.True, "the AK refused it");
            var guns = r.Sys<SharedGunSystem>();
            var chamber = r.Ents.GetComponent<ChamberMagazineAmmoProviderComponent>(r.Gun);
            guns.SetBoltClosed(r.Gun, chamber, false, r.User);
            guns.SetBoltClosed(r.Gun, chamber, true, r.User);
        });
        await r.Pair.RunTicksSync(60);
        await r.Pair.Server.WaitAssertion(() =>
        {
            Assert.That(r.Shoot(new Vector2(6, 0)), Is.True, "it will not fire");
            Assert.That(r.Ents.EntityQuery<ProjectileComponent, MetaDataComponent>(true)
                .Any(e => e.Item2.EntityPrototype?.ID == "RPBullet762OP"), Is.True, "no overpressure bullet came out");
            // A normal first shot leaves the gun at its tightest.
            Assert.That(r.Comp.CurrentAngle.Theta, Is.GreaterThan(r.Comp.MinAngleModified.Theta), "it did not kick");
            Assert.That(r.Comp.CurrentAngle.Theta, Is.LessThanOrEqualTo(r.Comp.MaxAngleModified.Theta), "it kicked past the gun's limit");
        });
        await Finish(r);
    }

    /// <summary>One whole magazine with the trigger held down must never jam a cold bolt.</summary>
    [Test]
    public async Task AFullMagazineNeverJamsTheLightBolt()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            r.Fit(GunAttachmentsSystem.BoltSlotId, "ReclamationGunLightBolt");
            for (var i = 0; i < 31; i++)
            {
                // Every round at the same moment, which is hotter than any real burst.
                var ev = new GunShotEvent(r.User, new List<(EntityUid?, IShootable)> { (null, new CartridgeAmmoComponent()) });
                r.Ents.EventBus.RaiseLocalEvent(r.Gun, ref ev);
                Assert.That(r.Parts.BoltJammedUntil, Is.EqualTo(TimeSpan.Zero), $"it jammed on round {i + 1}");
            }
            Assert.That(r.Parts.BoltHeat, Is.GreaterThan(0.6f), "thirty rounds did not warm it up");
        });
        await Finish(r);
    }

    [Test]
    public async Task PartsOnlyGoWhereTheyMakeSense()
    {
        var r = await Setup();
        await r.Pair.Server.WaitAssertion(() =>
        {
            var slots = r.Sys<ItemSlotsSystem>();
            bool Fits(EntityUid gun, string slot, string part)
            {
                var item = r.Ents.SpawnEntity(part, r.Here);
                var fits = slots.TryInsert(gun, slot, item, null);
                r.Ents.DeleteEntity(item);
                return fits;
            }

            var laser = r.Ents.SpawnEntity("N14WeaponLaserRifle", r.Here);
            Assert.That(Fits(laser, GunAttachmentsSystem.BoltSlotId, "ReclamationGunLightBolt"), Is.False, "a laser has no bolt");
            Assert.That(Fits(laser, GunAttachmentsSystem.MuzzleSlotId, "ReclamationGunSealedSuppressor"), Is.False, "a laser took a suppressor");
            Assert.That(Fits(laser, GunAttachmentsSystem.HoloSlotId, "ReclamationGunIffSight"), Is.True, "a laser refused the Institute sight");
            Assert.That(Fits(r.Gun, GunAttachmentsSystem.HoloSlotId, "ReclamationGunIffSight"), Is.False, "the Institute sight went on an AK");
            Assert.That(Fits(r.Gun, GunAttachmentsSystem.StockSlotId, "ReclamationGunFoldingStock"), Is.True, "the AK refused its own folding stock");

            var sniper = r.Ents.SpawnEntity("N14WeaponSniperHunting", r.Here);
            Assert.That(Fits(sniper, GunAttachmentsSystem.HoloSlotId, "ReclamationGunSniperScope"), Is.True, "a sniper rifle refused a scope");
            Assert.That(Fits(sniper, GunAttachmentsSystem.HoloSlotId, "ReclamationGunRedDot"), Is.False);

            r.Fit(GunAttachmentsSystem.GripSlotId, "ReclamationGunGrip");
            Assert.That(Fits(r.Gun, GunAttachmentsSystem.UnderSlotId, "ReclamationGunUnderLauncher"), Is.False, "two things share one rail");
            Assert.That(r.Ents.HasComponent<GunAttachmentsComponent>(r.Ents.SpawnEntity("ReclamationGunMasterkey", r.Here)), Is.False,
                "an underbarrel part should not take parts of its own");
        });
        await Finish(r);
    }

    private static EntityUid Load(Range r, string round)
    {
        var item = r.Ents.SpawnEntity(round, r.Here);
        r.Ents.EventBus.RaiseLocalEvent(r.Gun, new InteractUsingEvent(r.User, item, r.Gun, r.Here));
        return item;
    }

    private static int Loaded(Range r, EntityUid under)
        => r.Sys<SharedContainerSystem>().TryGetContainer(under, GunUnderbarrelComponent.RoundsContainer, out var rounds)
            ? rounds.ContainedEntities.Count : 0;

    private static void Fire(Range r, Vector2 aim)
    {
        var ev = new FireUnderbarrelActionEvent { Performer = r.User, Target = r.Here.Offset(aim) };
        r.Ents.EventBus.RaiseLocalEvent(r.Gun, (object) ev);
    }
}
