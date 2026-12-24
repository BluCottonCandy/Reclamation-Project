#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ReclamationProject.EnergyWeapons;
using Content.Server.Lathe;
using Content.Server.NPC.HTN;
using Content.Server.Power.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.ScribeResearch;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Lathe;
using Content.Shared.NPC.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.Verbs;
using Content.Shared.Store;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.ResourceManagement;
using Robust.Server.Containers;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using EnergyWorkbenchWindow = Content.Client._ReclamationProject.EnergyWeapons.EnergyWorkbenchWindow;
using SolderCanvas = Content.Client._ReclamationProject.EnergyWeapons.SolderCanvas;
using SpriteSystem = Robust.Client.GameObjects.SpriteSystem;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - parts for energy weapons, the soldering, and the two all-in-one desks.</summary>
public sealed class EnergyWeaponTests : InteractionTest
{
    private const string BrotherhoodDesk = "RPEnergyWorkbenchBrotherhood";
    private const string InstituteDesk = "RPEnergyWorkbenchInstitute";
    private const string ScribeId = "N14IDBrotherhoodOfSteelHolotagScribe";

    protected override string PlayerPrototype => "MobHuman";

    private IEnumerable<EntityPrototype> Guns() => ProtoMan.EnumeratePrototypes<EntityPrototype>()
        .Where(p => !p.Abstract && p.TryGetComponent<EnergyWeaponComponent>(out _, SEntMan.ComponentFactory));

    #region Data

    [Test]
    public async Task ShownNumbersMatchTheRealGuns()
    {
        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<ContainerSystem>();
            Assert.That(Guns().Count(), Is.GreaterThanOrEqualTo(38));
            Assert.Multiple(() =>
            {
                foreach (var proto in Guns())
                {
                    var gun = SEntMan.SpawnEntity(proto.ID, MapData.GridCoords);
                    var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
                    var cell = gun; // recharger guns are their own cell
                    if (!SEntMan.HasComponent<BatteryComponent>(gun))
                    {
                        if (!containers.TryGetContainer(gun, "gun_magazine", out var slot) || slot.ContainedEntities.Count == 0)
                        {
                            Assert.Fail($"{proto.ID} has no cell in it");
                            continue;
                        }
                        cell = slot.ContainedEntities[0];
                    }

                    Assert.That(SEntMan.GetComponent<BatteryComponent>(cell).MaxCharge, Is.EqualTo(comp.CellCharge), $"{proto.ID} cell");
                    var cost = SEntMan.TryGetComponent<HitscanBatteryAmmoProviderComponent>(cell, out var beam)
                        ? beam.FireCost
                        : SEntMan.GetComponent<ProjectileBatteryAmmoProviderComponent>(cell).FireCost;
                    Assert.That(cost, Is.EqualTo(comp.ShotCost).Within(0.01f), $"{proto.ID} shot cost");
                    var damage = Damage(Fire(gun, 2f));
                    Assert.That(comp.Stuns ? _stun : damage, Is.EqualTo(comp.Damage).Within(0.6f), $"{proto.ID} damage");
                }
            });
        });
    }

    [Test]
    public async Task EveryPartIsWhole()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            var parts = ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().ToList();
            Assert.That(parts, Has.Count.EqualTo(30));
            var desk = ProtoMan.Index<EntityPrototype>(BrotherhoodDesk);
            Assert.That(desk.TryGetComponent<LatheComponent>(out var lathe, factory));
            Assert.That(ProtoMan.Index<EntityPrototype>("RPInstituteAugmentFabricator").TryGetComponent<LatheComponent>(out var fab, factory));

            Assert.Multiple(() =>
            {
                foreach (var part in parts)
                {
                    Check(part, part.Item, false);
                    Assert.That(lathe!.StaticRecipes.Select(r => r.Id), Does.Contain(part.Item.Id), "the desk can't make it");
                    Assert.That(Loc.GetString(part.Name) != part.Name.Id, part.ID);

                    var (good, bad) = EnergyWeaponMath.Describe(part, false);
                    Assert.That(good, Is.Not.Empty, $"{part.ID} is good for nothing");
                    Assert.That(bad, Is.Not.Empty, $"{part.ID} has no downside");
                    Assert.That(good.Concat(bad).Any(t => t.Contains("energy-part")), Is.False, $"{part.ID} is missing text");

                    if (part.InstituteItem is not { } better)
                        continue;
                    Check(part, better, true);
                    Assert.That(fab!.StaticRecipes.Select(r => r.Id), Does.Contain(better.Id), "the augment fab can't make it");
                    foreach (var stat in part.Stats.Keys.Concat(part.InstituteStats.Keys).Distinct())
                    {
                        var normal = EnergyWeaponMath.Value(part, stat, false);
                        var institute = EnergyWeaponMath.Value(part, stat, true);
                        Assert.That(EnergyWeaponMath.MoreIsWorse(stat) ? institute <= normal : institute >= normal,
                            $"the Institute {part.ID} is worse at {stat}");
                    }
                }
            });

            void Check(EnergyPartPrototype part, EntProtoId item, bool institute)
            {
                Assert.That(ProtoMan.Index(item).TryGetComponent<EnergyPartComponent>(out var comp, factory), item.Id);
                Assert.That(comp!.Part.Id, Is.EqualTo(part.ID));
                Assert.That(comp.Institute, Is.EqualTo(institute), item.Id);
                Assert.That(ProtoMan.HasIndex<LatheRecipePrototype>(item), item.Id);
            }
        });
    }

    /// <summary>The admin test boxes hold one of every part (user, 2026-12-24).</summary>
    [TestCase("RPBoxEnergyPartsTest", false)]
    [TestCase("RPBoxEnergyPartsTestInstitute", true)]
    public async Task TestBoxesHoldEveryPart(string id, bool institute)
    {
        await Server.WaitAssertion(() =>
        {
            var box = SEntMan.SpawnEntity(id, SEntMan.GetCoordinates(TargetCoords));
            var inside = SEntMan.GetComponent<Content.Shared.Storage.StorageComponent>(box).Container.ContainedEntities
                .Select(e => SEntMan.GetComponent<MetaDataComponent>(e).EntityPrototype!.ID);
            var wanted = ProtoMan.EnumeratePrototypes<EnergyPartPrototype>()
                .Select(p => institute ? p.InstituteItem?.Id : p.Item.Id).Where(i => i != null);
            Assert.That(inside, Is.EquivalentTo(wanted));
            SEntMan.DeleteEntity(box);
        });
    }

    /// <summary>A beam is drawn in the colour it lights the room with. The Tesla beam was blue (user, 2026-12-24).</summary>
    [Test]
    public async Task BeamsAreTheColourOfTheirLight()
    {
        await Client.WaitAssertion(() =>
        {
            var files = Client.ResolveDependency<Robust.Shared.ContentPack.IResourceManager>();
            var beams = Client.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<EnergyPartPrototype>().Where(p => p.Beam != null).Select(p => p.Beam!.Value.Id)
                .Concat(new[] { "RPPlasmaJetBeam", "RPPlasmaJetBeamTriple", "N14MFLaserViolet", "N14PulseViolet" }).Distinct().ToList();
            Assert.That(beams, Does.Contain("RPLensTeslaBeam"));
            Assert.Multiple(() =>
            {
                foreach (var id in beams)
                {
                    var beam = Client.ResolveDependency<IPrototypeManager>().Index<HitscanPrototype>(id);
                    foreach (var flash in new[] { beam.MuzzleFlash, beam.TravelFlash, beam.ImpactFlash })
                    {
                        var rsi = (Robust.Shared.Utility.SpriteSpecifier.Rsi) flash!;
                        var path = SpriteSpecifierSerializer.TextureRoot / rsi.RsiPath / $"{rsi.RsiState}.png";
                        using var stream = files.ContentFileRead(path);
                        using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(stream);
                        var sum = Vector3.Zero;
                        for (var y = 0; y < image.Height; y++)
                        for (var x = 0; x < image.Width; x++)
                        {
                            var pixel = image[x, y];
                            var tint = beam.TintColor ?? Color.White;
                            var colour = new Vector3(pixel.R * tint.R, pixel.G * tint.G, pixel.B * tint.B);
                            var strength = MathF.Max(colour.X, MathF.Max(colour.Y, colour.Z)) - MathF.Min(colour.X, MathF.Min(colour.Y, colour.Z));
                            sum += colour * strength * pixel.A;
                        }

                        sum /= MathF.Max(sum.X, MathF.Max(sum.Y, sum.Z));
                        var drawn = Color.ToHsv(new Color(sum.X, sum.Y, sum.Z)).X * 360f;
                        var light = Color.ToHsv(beam.LightColor!.Value).X * 360f;
                        var apart = MathF.Abs(drawn - light);
                        Assert.That(MathF.Min(apart, 360f - apart), Is.LessThan(32f), $"{id} {rsi.RsiState}: drawn {drawn:0}, light {light:0}");
                    }
                }
            });
        });
    }

    /// <summary>Every part that fits a gun has a picture for it, and putting one in changes the sprite.</summary>
    [Test]
    public async Task EveryPartShowsOnEveryGun()
    {
        var guns = new List<NetEntity>();
        await Server.WaitPost(() =>
        {
            foreach (var proto in Guns())
                guns.Add(SEntMan.GetNetEntity(SEntMan.SpawnEntity(proto.ID, MapData.GridCoords)));
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceCache>();
            Assert.Multiple(() =>
            {
                foreach (var gun in guns.Select(CEntMan.GetEntity))
                {
                    var comp = CEntMan.GetComponent<EnergyWeaponComponent>(gun);
                    var name = CEntMan.GetComponent<MetaDataComponent>(gun).EntityPrototype?.ID;
                    var sprite = resources.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / comp.PartsSprite).RSI;
                    foreach (var part in ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().Where(p => EnergyWeaponMath.FitsGun(p.Slot, comp)))
                    {
                        Assert.That(sprite.TryGetState(part.ID, out _), $"{name}: no picture for {part.ID}");
                        if (part.Slot == EnergyPartSlot.Muzzle)
                            Assert.That(sprite.TryGetState(part.ID + "-tip", out _), $"{name}: no glow for {part.ID}");
                    }
                }
            });
        });

        await Server.WaitPost(() =>
        {
            foreach (var gun in guns.Select(SEntMan.GetEntity))
            {
                var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
                Put(gun, comp.Plasma ? "HighSpeedElectrode" : comp.Bolts ? "RapidCycleDiode" : "LancerPrism");
                Put(gun, "CutDownBarrel");
            }
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var sprites = CEntMan.System<SpriteSystem>();
            Assert.Multiple(() =>
            {
                foreach (var gun in guns.Select(CEntMan.GetEntity))
                {
                    var comp = CEntMan.GetComponent<EnergyWeaponComponent>(gun);
                    var name = CEntMan.GetComponent<MetaDataComponent>(gun).EntityPrototype?.ID;
                    // Only a lens or nozzle gives the muzzle its glow.
                    var keys = comp.Bolts
                        ? new[] { "energy-part-Emitter", "energy-part-Muzzle" }
                        : new[] { comp.Plasma ? "energy-part-Nozzle" : "energy-part-Lens", "energy-part-Muzzle", "energy-part-Muzzle-tip" };
                    foreach (var key in keys)
                        Assert.That(sprites.LayerMapTryGet(gun, key, out _, false), $"{name} doesn't show {key}");
                }
            });
        });
    }

    #endregion

    #region What parts do

    /// <summary>The admin guns: they run on their own battery, and some have several kinds of shot or only stun.</summary>
    [Test]
    [TestCase("WeaponEnergyMagnum")]
    [TestCase("WeaponEnergyShotgun")]
    [TestCase("WeaponTemperatureGun")]
    [TestCase("WeaponLaserCannonXenoborg")]
    [TestCase("WeaponXrayCannon")]
    [TestCase("WeaponAdvancedLaser")]
    [TestCase("WeaponAntiqueLaser")]
    [TestCase("WeaponMakeshiftLaser")]
    [TestCase("WeaponLaserCarbine")]
    [TestCase("WeaponGunLaserCarbineAutomatic")]
    [TestCase("WeaponDisabler")]
    [TestCase("WeaponDisablerSMG")]
    public async Task AdminGunsTakePartsInEveryMode(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnEntity(id, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            var battery = SEntMan.System<Content.Server.Power.EntitySystems.BatterySystem>();
            var modes = SEntMan.TryGetComponent<BatteryWeaponFireModesComponent>(gun, out var fire) ? fire.FireModes.Count : 1;
            float Cost() => SEntMan.TryGetComponent<ProjectileBatteryAmmoProviderComponent>(gun, out var bolts)
                ? bolts.FireCost
                : SEntMan.GetComponent<HitscanBatteryAmmoProviderComponent>(gun).FireCost;

            Assert.Multiple(() =>
            {
                for (var mode = 0; mode < modes; mode++)
                {
                    battery.SetCharge(gun, comp.CellCharge);
                    var (cost, damage) = (Cost(), Damage(Fire(gun, 2f)));
                    var stun = _stun;
                    Assert.That(damage, Is.GreaterThan(0f), $"mode {mode} does nothing");

                    foreach (var part in ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().Where(p => EnergyWeaponMath.FitsGun(p.Slot, comp)).ToList())
                    {
                        battery.SetCharge(gun, comp.CellCharge);
                        Put(gun, part.ID);
                        var factor = EnergyWeaponMath.Multiplier(comp, EnergyStat.Damage, ProtoMan);
                        Assert.That(Damage(Fire(gun, 2f)), Is.EqualTo(damage * factor).Within(0.6f), $"mode {mode}, {part.ID} damage");
                        Assert.That(_stun, Is.EqualTo(stun * factor).Within(0.1f), $"mode {mode}, {part.ID} stun");
                        Assert.That(Cost(), Is.EqualTo(cost * EnergyWeaponMath.CostMultiplier(comp, ProtoMan)).Within(0.01f), $"mode {mode}, {part.ID} cost");
                        SEntMan.System<EnergyWeaponSystem>().SetPart((gun, comp), part.Slot, null);
                        Assert.That(Cost(), Is.EqualTo(cost).Within(0.01f), $"mode {mode}, {part.ID} left its cost behind");
                    }

                    // Switching with a part in keeps the part working, and taking it out after that is clean too.
                    Put(gun, "BoostedCapacitor");
                    SEntMan.EventBus.RaiseLocalEvent(gun, new ActivateInWorldEvent(SPlayer, gun, true));
                    var next = fire?.FireModes[fire.CurrentFireMode].FireCost ?? cost;
                    Assert.That(Cost(), Is.EqualTo(next * EnergyWeaponMath.CostMultiplier(comp, ProtoMan)).Within(0.01f), $"after mode {mode} the part stopped counting");
                    SEntMan.System<EnergyWeaponSystem>().SetPart((gun, comp), EnergyPartSlot.Capacitor, null);
                    Assert.That(Cost(), Is.EqualTo(next).Within(0.01f), $"after mode {mode} the cost is wrong");
                }
            });
        });
    }

    [Test]
    [TestCase("N14WeaponLaserRifle")]
    [TestCase("N14WeaponLaserRifleWattz3000")] // adds its own damage and uses twice the power
    [TestCase("N14WeaponLaserRifleRecharger")] // is its own cell
    public async Task PartsChangeDamageShotsAndSpeed(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<ContainerSystem>();
            var gun = SEntMan.SpawnEntity(id, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            var own = SEntMan.HasComponent<HitscanBatteryAmmoProviderComponent>(gun);
            var cellUid = own ? gun : containers.GetContainer(gun, "gun_magazine").ContainedEntities[0];
            var cell = SEntMan.GetComponent<HitscanBatteryAmmoProviderComponent>(cellUid);
            var rate = SEntMan.GetComponent<GunComponent>(gun).FireRateModified;
            var shots = (int) (comp.CellCharge / comp.ShotCost);
            var battery = SEntMan.System<Content.Server.Power.EntitySystems.BatterySystem>();

            foreach (var part in ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().Where(p => EnergyWeaponMath.FitsGun(p.Slot, false)).ToList())
            {
                battery.SetCharge(cellUid, comp.CellCharge); // some hold fewer shots than there are parts
                Put(gun, part.ID);
                var now = EnergyWeaponMath.Stats(comp, 1f, ProtoMan);
                Assert.That(Damage(Fire(gun, 2f)), Is.EqualTo(now.Damage).Within(0.6f), $"{part.ID} damage");
                Assert.That(cell.FireCost, Is.EqualTo(comp.ShotCost * EnergyWeaponMath.CostMultiplier(comp, ProtoMan)).Within(0.01f), $"{part.ID} cost");
                Assert.That(SEntMan.GetComponent<GunComponent>(gun).FireRateModified, Is.EqualTo(rate * now.FireRate).Within(0.01f), $"{part.ID} fire rate");
                SEntMan.System<EnergyWeaponSystem>().SetPart((gun, comp), part.Slot, null);
                Assert.That(cell.FireCost, Is.EqualTo(comp.ShotCost).Within(0.01f), $"{part.ID} left its cost behind");
                Assert.That(cell.Capacity, Is.EqualTo(shots), $"{part.ID} left its shots behind");
            }

            if (own)
                return;

            // The cost follows the gun, not the cell: out is normal, back in is right again.
            var normal = SEntMan.GetComponent<MetaDataComponent>(cellUid).EntityPrototype!.TryGetComponent<HitscanBatteryAmmoProviderComponent>(out var stock, SEntMan.ComponentFactory) ? stock.FireCost : 0f;
            Put(gun, "BoostedCapacitor");
            var slot = containers.GetContainer(gun, "gun_magazine");
            Assert.That(containers.Remove(cellUid, slot));
            Assert.That(cell.FireCost, Is.EqualTo(normal).Within(0.01f), "the loose cell kept the gun's cost");
            Assert.That(containers.Insert(cellUid, slot));
            Assert.That(cell.FireCost, Is.EqualTo(comp.ShotCost * EnergyWeaponMath.CostMultiplier(comp, ProtoMan)).Within(0.01f), "wrong cost after swapping the cell");
        });
    }

    [Test]
    public async Task LensesDoWhatTheySay()
    {
        await Server.WaitAssertion(() =>
        {
            // One behind the other: the Lancer goes through the first.
            Assert.That(Second("N14WeaponLaserRifle", null, 3.5f, 0f), Is.Zero);
            Assert.That(Second("N14WeaponLaserRifle", "LancerPrism", 3.5f, 0f), Is.EqualTo(24f * 0.6f).Within(0.6f), "the beam didn't go through");
            // Next to each other: the Tesla jumps.
            Assert.That(Second("N14WeaponLaserRifle", null, 2f, 1.2f), Is.Zero);
            Assert.That(Second("N14WeaponLaserRifle", "TeslaCoilArray", 2f, 1.2f), Is.GreaterThan(5f), "the arc didn't jump");

            // The Agitator hurts more with every hit in a row.
            var gun = SEntMan.SpawnEntity("N14WeaponLaserRifle", MapData.GridCoords);
            Put(gun, "PhotonAgitator");
            var target = Victim(2f);
            var before = 0f;
            var hits = new List<float>();
            for (var i = 0; i < 4; i++)
            {
                Shoot(gun, target);
                var total = Damage(target);
                hits.Add(total - before);
                before = total;
            }

            Assert.That(hits, Is.Ordered.Ascending);
            Assert.That(hits[3], Is.EqualTo(hits[0] * 1.24f).Within(0.7f));
            SEntMan.DeleteEntity(target);
        });
    }

    [Test]
    public async Task GunsOverheatAndCoolDown()
    {
        EntityUid gun = default;
        await Server.WaitAssertion(() =>
        {
            gun = SEntMan.SpawnEntity("N14WeaponLaserRifle", MapData.GridCoords);
            Assert.That(CanFire(), "a plain gun won't fire");
            Put(gun, "LancerPrism");
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            for (var i = 0; i < 300 && comp.Lock == EnergyLock.None; i++)
                Shot();
            Assert.That(comp.Lock, Is.EqualTo(EnergyLock.Overheated));
            Assert.That(CanFire(), Is.False, "it fires while overheated");
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(CanFire(), "it never cools down");
            // The governor stops before it overheats.
            Put(gun, "ThermalGovernor");
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            for (var i = 0; i < 300 && comp.Lock == EnergyLock.None; i++)
                Shot();
            Assert.That(comp.Lock, Is.EqualTo(EnergyLock.Cooling));
        });

        bool CanFire()
        {
            var ev = new AttemptShootEvent(SPlayer, null);
            SEntMan.EventBus.RaiseLocalEvent(gun, ref ev);
            return !ev.Cancelled;
        }

        void Shot()
        {
            var ev = new GunShotEvent(SPlayer, new List<(EntityUid? Uid, IShootable Shootable)> { (null, null!) });
            SEntMan.EventBus.RaiseLocalEvent(gun, ref ev);
        }
    }

    #endregion

    #region Soldering

    [Test]
    public void BoardsAreFairAndChecked()
    {
        var random = new RobustRandom();
        for (var i = 0; i < 60; i++)
        {
            random.SetSeed(i);
            var board = SolderBoard.Make(2 + i % 4, 1 + i % 10, random);
            Assert.That(board.Wires, Has.Count.EqualTo(2 + i % 4));
            Assert.That(board.Blocked, Has.Count.EqualTo(SolderBoard.Blockers));
            Assert.That(board.MinSolder, Is.LessThan(board.MaxSolder));
        }

        var plain = new SolderBoard { Wires = new() { new Vector2i(0, 2), new Vector2i(20, 22) }, Blocked = new() { 11 }, Spool = 4, Intelligence = 5 };
        var good = new List<List<int>> { new() { 0, 1, 2 }, new() { 20, 21, 22 } };
        Assert.That(plain.ValidRoutes(good));
        Assert.That(plain.ValidRoutes(new() { new() { 2, 1, 0 }, new() { 20, 21, 22 } }), "it can't be drawn backwards");
        Assert.That(plain.ValidRoutes(new() { good[0] }), Is.False, "a wire is missing");
        Assert.That(plain.ValidRoutes(new() { new() { 0, 2 }, good[1] }), Is.False, "it jumps a hole");
        Assert.That(plain.ValidRoutes(new() { good[0], good[0] }), Is.False, "wires share holes");
        Assert.That(plain.ValidRoutes(new() { new() { 0, 10, 11, 12, 2 }, good[1] }), Is.False, "it goes through a part");
        Assert.That(plain.ValidRoutes(new() { new() { 0, 1, 2 }, new() { 20, 30, 31, 32, 22 } }), Is.False, "too much wire");

        Assert.That(plain.Judge(75f, false), Is.EqualTo(SolderJoint.Good));
        Assert.That(plain.Judge(75f, true), Is.EqualTo(SolderJoint.Cold));
        Assert.That(plain.Judge(30f, false), Is.EqualTo(SolderJoint.Thin));
        Assert.That(plain.Judge(130f, false), Is.EqualTo(SolderJoint.Blob));
        Assert.That(SolderBoard.Grade(SolderBoard.Score(new[] { SolderJoint.Good, SolderJoint.Good }, 0, 90f)), Is.EqualTo(SolderGrade.Clean));
        Assert.That(SolderBoard.Grade(SolderBoard.Score(new[] { SolderJoint.Cold, SolderJoint.Thin }, 2, 50f)), Is.EqualTo(SolderGrade.Messy));
    }

    [Test]
    public async Task SolderingAPartInAndTakingItOut()
    {
        var (desk, gun) = await OpenDesk(ScribeId);
        var part = "";
        await Server.WaitAssertion(() =>
        {
            part = ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().Where(p => p.Joints > 0 && EnergyWeaponMath.FitsGun(p.Slot, false))
                .MinBy(p => p.Joints)!.ID;
            Store(desk, ProtoMan.Index<EnergyPartPrototype>(part).Item);
        });
        await RunTicks(5);

        SolderBoard board = default!;
        List<List<int>> routes = default!;
        for (var tries = 0; tries < 30 && routes == null; tries++)
        {
            await Server.WaitPost(() => Send(desk, new EnergyFitPartMessage(part, false)));
            await RunTicks(5);
            await Client.WaitAssertion(() =>
            {
                var canvas = Canvas();
                Assert.That(canvas.Board, Is.Not.Null, "the soldering didn't start");
                board = canvas.Board!;
            });
            routes = Solve(board)!;
        }

        Assert.That(routes, Is.Not.Null, "no board could be wired");
        var joints = board.Wires.Count * 2;
        var solder = Enumerable.Repeat(75f, joints).ToList();
        var cold = Enumerable.Repeat(false, joints).ToList();
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            Send(desk, new EnergySolderFinishMessage(routes, solder, cold, 95f));
            Assert.That(comp.Parts, Is.Empty, "nobody solders that fast");
        });
        await RunSeconds(joints * 0.6f + 1f);
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            Send(desk, new EnergySolderFinishMessage(routes, solder.Take(1).ToList(), cold, 95f));
            Send(desk, new EnergySolderFinishMessage(routes, solder, cold, 10f));
            Assert.That(comp.Parts, Is.Empty, "a bad board was accepted");
            Send(desk, new EnergySolderFinishMessage(routes, solder, cold, 95f));
            var fitted = comp.Parts.Values.Single();
            Assert.That(fitted.Part.Id, Is.EqualTo(part));
            Assert.That(fitted.Grade, Is.EqualTo(SolderGrade.Clean));
            Assert.That(Stored(desk), Is.Empty, "the part is still in the desk too");

            Send(desk, new EnergyRemovePartMessage(ProtoMan.Index<EnergyPartPrototype>(part).Slot));
            Assert.That(comp.Parts, Is.Empty);
            Assert.That(Stored(desk), Has.Count.EqualTo(1), "the part got lost");

            // Three burns ruin the part and leave the gun alone.
            Send(desk, new EnergyFitPartMessage(part, false));
            for (var i = 0; i < SolderBoard.MaxBurns; i++)
                Send(desk, new EnergySolderBurnMessage());
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Stored(desk), Is.Empty, "the ruined part is still there");
            Assert.That(SEntMan.EntityExists(gun));
        });
    }

    /// <summary>Soldering and tuning are easier for the Director, at either desk, and only for them (user, 2026-12-24).</summary>
    [Test]
    public async Task TheDirectorGetsEasierBoards([Values(BrotherhoodDesk, InstituteDesk)] string id, [Values] bool director)
    {
        var (desk, _) = await OpenDesk(ScribeId, id);
        await Server.WaitAssertion(() =>
        {
            if (director)
            {
                SEntMan.EnsureComponent<SeeStealthComponent>(SPlayer);
                SEntMan.System<SharedHumanoidAppearanceSystem>().SetSpecies(SPlayer, DirectorRace.Species);
                Assert.That(DirectorRace.Is(SPlayer, SEntMan));
            }

            var comp = SEntMan.GetComponent<EnergyWorkbenchComponent>(desk);
            var real = SEntMan.SpawnEntity("MobInstituteDirector", MapData.GridCoords);
            SEntMan.System<NpcFactionSystem>().ClearFactions(real);
            Assert.That(SEntMan.System<EnergyWorkbenchSystem>().MayFit((desk, comp), real), $"the Director can't use {id}");
            if (!director)
                SEntMan.System<NpcFactionSystem>().AddFaction(SPlayer, "Wastelander");
            Store(desk, ProtoMan.Index<EnergyPartPrototype>("MicrofusionRegulator").Item);
        });
        await RunTicks(5);
        await Server.WaitPost(() => Send(desk, new EnergyFitPartMessage("MicrofusionRegulator", false)));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var board = Canvas().Board!;
            Assert.That(board.Easy, Is.EqualTo(director));
            Assert.That(board.Blocked, Has.Count.EqualTo(director ? SolderBoard.EasyBlockers : SolderBoard.Blockers));
        });
    }

    [Test]
    public void EasyBoardsAreEasier()
    {
        var random = new RobustRandom();
        random.SetSeed(1);
        var hard = SolderBoard.Make(3, 5, random);
        random.SetSeed(1);
        var easy = SolderBoard.Make(3, 5, random, true);
        Assert.That(easy.Spool, Is.EqualTo(hard.Spool + SolderBoard.EasySpareWire));
        Assert.That(easy.MinSolder, Is.LessThan(hard.MinSolder));
        Assert.That(easy.MaxSolder, Is.GreaterThan(hard.MaxSolder));
        Assert.That(easy.BurnLimit, Is.EqualTo(hard.BurnLimit * 2f).Within(0.01f));
        Assert.That(easy.Drift, Is.LessThan(hard.Drift));
        var (target, dials) = (new Vector3(50, 50, 50), new Vector3(60, 60, 60));
        Assert.That(easy.Match(target, dials), Is.GreaterThan(hard.Match(target, dials)));
    }

    /// <summary>Wires the shortest way in every order. Good enough for most boards.</summary>
    private static List<List<int>>? Solve(SolderBoard board)
    {
        foreach (var order in Orders(Enumerable.Range(0, board.Wires.Count).ToList()))
        {
            var ends = board.Wires.SelectMany(w => new[] { w.X, w.Y }).ToHashSet();
            var used = board.Blocked.ToHashSet();
            var routes = new List<int>[board.Wires.Count];
            foreach (var wire in order)
            {
                var (from, to) = (board.Wires[wire].X, board.Wires[wire].Y);
                var came = new Dictionary<int, int> { [from] = -1 };
                var queue = new Queue<int>(new[] { from });
                while (queue.TryDequeue(out var hole) && hole != to)
                {
                    foreach (var next in Enumerable.Range(0, SolderBoard.Holes))
                    {
                        if (SolderBoard.Adjacent(hole, next) && !used.Contains(next) && (next == to || !ends.Contains(next)) && came.TryAdd(next, hole))
                            queue.Enqueue(next);
                    }
                }

                if (!came.ContainsKey(to))
                    break;
                var route = new List<int>();
                for (var at = to; at >= 0; at = came[at])
                    route.Add(at);
                used.UnionWith(route);
                routes[wire] = route;
            }

            if (routes.All(r => r != null) && board.ValidRoutes(routes.ToList()))
                return routes.ToList();
        }

        return null;

        static IEnumerable<List<int>> Orders(List<int> items) => items.Count <= 1
            ? new[] { items }
            : items.SelectMany(i => Orders(items.Where(o => o != i).ToList()).Select(rest => rest.Prepend(i).ToList()));
    }

    #endregion

    #region The desks

    [Test]
    public async Task WindowShowsTheGunAndParts()
    {
        var (desk, _) = await OpenDesk(ScribeId);
        await Server.WaitPost(() => Store(desk, "RPEnergyPartHeatSink"));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<EnergyWorkbenchWindow>();
            Assert.That(window.IsOpen);
        });
        await Server.WaitAssertion(() => Send(desk, new EnergyFitPartMessage("HeatSink", false)));
        await RunTicks(5);
        await Server.WaitAssertion(() => Assert.That(Stored(desk), Is.Empty, "a heat sink needs no soldering"));
    }

    [Test]
    public async Task WhoCanUseTheDesks()
    {
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<EnergyWorkbenchSystem>();
            var special = SEntMan.System<SharedSpecialSystem>();
            foreach (var id in new[] { BrotherhoodDesk, InstituteDesk })
            {
                var uid = SEntMan.SpawnEntity(id, MapData.GridCoords);
                var desk = (uid, SEntMan.GetComponent<EnergyWorkbenchComponent>(uid));
                var person = SEntMan.SpawnEntity("MobHuman", MapData.GridCoords);
                SEntMan.EnsureComponent<SpecialComponent>(person);
                special.TrySetBase(person, SpecialStat.Intelligence, 5);
                var factions = SEntMan.System<NpcFactionSystem>();
                factions.ClearFactions(person);
                factions.AddFaction(person, "Wastelander");
                Assert.That(system.MayFit(desk, person), "a wastelander can't use it");
                factions.ClearFactions(person);
                factions.AddFaction(person, "Raider");
                special.TrySetBase(person, SpecialStat.Intelligence, 9);
                Assert.That(system.MayFit(desk, person), Is.False, "9 Intelligence is enough");
                special.TrySetBase(person, SpecialStat.Intelligence, 10);
                Assert.That(system.MayFit(desk, person), "10 Intelligence isn't enough");

                var member = SEntMan.SpawnEntity("MobHuman", MapData.GridCoords);
                Equip(member, id == BrotherhoodDesk ? ScribeId : "InstituteDivisionHeadIDCard");
                Assert.That(system.MayFit(desk, member), $"their own people can't use {id}");
                SEntMan.DeleteEntity(uid);
            }
        });
    }

    /// <summary>Taking a gun apart puts its parts in the desk's drawer, and you can take them out again (user, 2026-12-24).</summary>
    [Test]
    public async Task ScrappedGunsLeavePartsInTheDrawer()
    {
        var (desk, gun) = await OpenDesk(ScribeId);
        await Server.WaitPost(() => Store(desk, "RPEnergyPartHeatSink"));
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Send(desk, new EnergyFitPartMessage("HeatSink", false));
            Assert.That(Stored(desk), Is.Empty);
            Send(desk, new EnergyScrapGunMessage());
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(gun), Is.False);
            Assert.That(Stored(desk), Has.Count.EqualTo(2), "the fitted part and one more");

            Send(desk, new EnergyTakePartMessage("HeatSink", false));
            Assert.That(Stored(desk), Has.Count.EqualTo(1));
            var held = SEntMan.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().EnumerateHeld(SPlayer);
            Assert.That(held.Any(h => SEntMan.TryGetComponent<EnergyPartComponent>(h, out var p) && p.Part == "HeatSink"), "not in the hand");

            Send(desk, new EnergyTakeAllPartsMessage());
            Assert.That(Stored(desk), Is.Empty);
            Assert.That(SEntMan.EntityQuery<EnergyPartComponent>().Count(), Is.EqualTo(2), "a part got lost");
        });
        await Client.WaitAssertion(() => Assert.That(GetWindow<EnergyWorkbenchWindow>().IsOpen));
    }

    /// <summary>Clicking the desk with a box of parts puts them all in the drawer.</summary>
    [Test]
    public async Task ABoxOfPartsTipsIntoTheDrawer()
    {
        var (desk, _) = await OpenDesk(ScribeId);
        await Server.WaitAssertion(() =>
        {
            var box = SEntMan.SpawnEntity("RPBoxEnergyPartsTest", MapData.GridCoords);
            var ev = new InteractUsingEvent(SPlayer, box, desk, SEntMan.GetComponent<TransformComponent>(desk).Coordinates);
            SEntMan.EventBus.RaiseLocalEvent(desk, ev);
            Assert.That(ev.Handled);
            Assert.That(Stored(desk), Has.Count.EqualTo(30));
        });
        await RunTicks(5);
        await Press("energy-workbench-drawer");
        await Press("energy-workbench-take");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Stored(desk), Has.Count.EqualTo(29), "Take did nothing");
            Assert.That(SEntMan.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().EnumerateHeld(SPlayer).Any(SEntMan.HasComponent<EnergyPartComponent>));
        });
        await Press("energy-workbench-take-all");
        await Server.WaitAssertion(() => Assert.That(Stored(desk), Is.Empty, "Take everything out did nothing"));
        await Client.WaitAssertion(() => Assert.That(FindButton(GetWindow<EnergyWorkbenchWindow>(), Loc.GetString("energy-workbench-take-all")), Is.Null,
            "the empty drawer still has buttons"));

        async Task Press(string text)
        {
            Robust.Client.UserInterface.Controls.Button? button = null;
            await Client.WaitAssertion(() =>
            {
                button = FindButton(GetWindow<EnergyWorkbenchWindow>(), Loc.GetString(text));
                Assert.That(button, Is.Not.Null, $"no {text} button");
            });
            await ClickControl(button!);
            await RunTicks(10);
        }

        static Robust.Client.UserInterface.Controls.Button? FindButton(Robust.Client.UserInterface.Control control, string text)
        {
            if (control is Robust.Client.UserInterface.Controls.Button button && HasText(button, text))
                return button;
            return control.Children.Select(c => FindButton(c, text)).FirstOrDefault(b => b != null);
        }

        static bool HasText(Robust.Client.UserInterface.Control control, string text) =>
            control is Robust.Client.UserInterface.Controls.Label label && label.Text == text || control.Children.Any(c => HasText(c, text));
    }

    /// <summary>The guns from Wizard's Den are for admins to spawn (user, 2026-12-24).</summary>
    [Test]
    public async Task NobodyCanMakeOrBuyTheAdminGuns()
    {
        await Server.WaitAssertion(() =>
        {
            var guns = new[] { "WeaponTemperatureGun", "WeaponEnergyMagnum", "WeaponLaserCannonXenoborg" };
            foreach (var gun in guns)
                Assert.That(ProtoMan.HasIndex<EntityPrototype>(gun), $"{gun} can't be spawned");
            Assert.That(ProtoMan.EnumeratePrototypes<LatheRecipePrototype>().Where(r => guns.Contains(r.Result?.Id)).Select(r => r.ID), Is.Empty);
            Assert.That(ProtoMan.EnumeratePrototypes<ListingPrototype>().Where(l => guns.Contains(l.ProductEntity?.Id)).Select(l => l.ID), Is.Empty);
        });
    }

    [TestCase(BrotherhoodDesk, ScribeId)]
    [TestCase(InstituteDesk, "InstituteDivisionHeadIDCard")]
    public async Task DeskPacksUp(string id, string card)
    {
        var at = MapData.GridCoords;
        EntityUid kit = default;
        await Server.WaitPost(() =>
        {
            Equip(SPlayer, card);
            kit = SEntMan.SpawnEntity(id + "Kit", SEntMan.GetCoordinates(TargetCoords));
            SEntMan.EventBus.RaiseLocalEvent(kit, new InteractHandEvent(SPlayer, kit));
        });
        await RunSeconds(6);
        EntityUid desk = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(kit), Is.False, "the kit didn't unpack");
            desk = Find(id);
            Store(desk, "RPEnergyPartHeatSink");
            Fold();
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(desk), "it folded with parts inside");
            SEntMan.DeleteEntity(Stored(desk).Single());
            Fold();
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(desk), Is.False, "it won't fold");
            Assert.That(Find(id + "Kit"), Is.Not.EqualTo(EntityUid.Invalid));
        });

        void Fold() => SEntMan.System<SharedVerbSystem>().GetLocalVerbs(desk, SPlayer, typeof(AlternativeVerb))
            .Single(v => v.Text == Loc.GetString("bos-scribe-fold-module")).Act!();

        EntityUid Find(string proto)
        {
            var query = SEntMan.EntityQueryEnumerator<FieldDeploymentComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == proto)
                    return uid;
            }

            return EntityUid.Invalid;
        }
    }

    #endregion

    #region Helpers

    private async Task<(EntityUid Desk, EntityUid Gun)> OpenDesk(string card, string id = BrotherhoodDesk)
    {
        await SpawnTarget(id);
        EntityUid desk = default, gun = default;
        await Server.WaitAssertion(() =>
        {
            Equip(SPlayer, card);
            desk = SEntMan.GetEntity(Target!.Value);
            gun = SEntMan.SpawnEntity("N14WeaponLaserRifle", MapData.GridCoords);
            Assert.That(SEntMan.System<ContainerSystem>().Insert(gun,
                SEntMan.System<ContainerSystem>().GetContainer(desk, EnergyWorkbenchComponent.GunSlotId)), "the gun doesn't go in");
            Assert.That(SEntMan.System<UserInterfaceSystem>().TryOpenUi(desk, EnergyWorkbenchUiKey.Key, SPlayer));
        });
        await RunTicks(10);
        return (desk, gun);
    }

    private SolderCanvas Canvas()
    {
        var window = GetWindow<EnergyWorkbenchWindow>();
        return Find(window)!;

        static SolderCanvas? Find(Robust.Client.UserInterface.Control control) =>
            control as SolderCanvas ?? control.Children.Select(Find).FirstOrDefault(c => c != null);
    }

    private void Send(EntityUid desk, BoundUserInterfaceMessage message)
    {
        message.Actor = SPlayer;
        message.UiKey = EnergyWorkbenchUiKey.Key;
        SEntMan.EventBus.RaiseLocalEvent(desk, (object) message);
    }

    private void Store(EntityUid desk, string item)
    {
        var containers = SEntMan.System<ContainerSystem>();
        Assert.That(containers.Insert(SEntMan.SpawnEntity(item, MapData.GridCoords), containers.GetContainer(desk, EnergyWorkbenchComponent.PartsContainerId)));
    }

    private IReadOnlyList<EntityUid> Stored(EntityUid desk) =>
        SEntMan.System<ContainerSystem>().GetContainer(desk, EnergyWorkbenchComponent.PartsContainerId).ContainedEntities;

    private void Equip(EntityUid who, string card)
    {
        var item = SEntMan.SpawnEntity(card, SEntMan.GetComponent<TransformComponent>(who).Coordinates);
        Assert.That(SEntMan.System<InventorySystem>().TryEquip(who, item, "id", force: true), card);
    }

    private void Put(EntityUid gun, string part) => SEntMan.System<EnergyWeaponSystem>().SetPart(
        (gun, SEntMan.GetComponent<EnergyWeaponComponent>(gun)), ProtoMan.Index<EnergyPartPrototype>(part).Slot, new FittedEnergyPart { Part = part });

    /// <summary>Somebody with no armour, in front of the player.</summary>
    private EntityUid Victim(float distance, float side = 0f)
    {
        var target = SEntMan.SpawnEntity("MobHuman", SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(distance, side)));
        SEntMan.RemoveComponent<HTNComponent>(target);
        return target;
    }

    private float Damage(EntityUid target) => SEntMan.GetComponent<DamageableComponent>(target).TotalDamage.Float();

    private EntityUid Fire(EntityUid gun, float distance)
    {
        var target = Victim(distance);
        Shoot(gun, target);
        SEntMan.QueueDeleteEntity(target);
        SEntMan.System<SharedTransformSystem>().SetCoordinates(target, new EntityCoordinates(MapData.MapUid, new Vector2(500, 500)));
        return target;
    }

    private float Second(string gunId, string? part, float distance, float side)
    {
        var gun = SEntMan.SpawnEntity(gunId, MapData.GridCoords);
        if (part != null)
            Put(gun, part);
        var (first, second) = (Victim(2f), Victim(distance, side));
        Shoot(gun, first);
        var damage = Damage(second);
        foreach (var uid in new[] { gun, first, second })
            SEntMan.DeleteEntity(uid);
        return damage;
    }

    /// <summary>How much the last shot stuns.</summary>
    private float _stun;

    /// <summary>One shot straight at the target. Bolts land at once.</summary>
    private void Shoot(EntityUid gun, EntityUid target)
    {
        var origin = SEntMan.GetCoordinates(PlayerCoords);
        var comp = SEntMan.GetComponent<GunComponent>(gun);
        var bolts = SEntMan.EntityQuery<ProjectileComponent>().Select(p => p.Owner).ToHashSet();
        var ammo = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), origin, SPlayer);
        SEntMan.EventBus.RaiseLocalEvent(gun, ammo);
        Assert.That(ammo.Ammo, Has.Count.EqualTo(1), "it has no shots");
        _stun = 0f;
#pragma warning disable RA0002
        comp.MinAngleModified = Angle.Zero;
        comp.MaxAngleModified = Angle.Zero;
        comp.CurrentAngle = Angle.Zero;
#pragma warning restore RA0002
        SEntMan.System<GunSystem>().Shoot(gun, comp, ammo.Ammo, origin, SEntMan.GetComponent<TransformComponent>(target).Coordinates, out _, SPlayer);
        foreach (var bolt in SEntMan.EntityQuery<ProjectileComponent>().Where(p => !bolts.Contains(p.Owner)).ToList())
        {
            SEntMan.System<DamageableSystem>().TryChangeDamage(target, bolt.Damage);
            _stun += SEntMan.TryGetComponent<StaminaDamageOnCollideComponent>(bolt.Owner, out var stun) ? stun.Damage : 0f;
            SEntMan.DeleteEntity(bolt.Owner);
        }
    }

    #endregion
}
