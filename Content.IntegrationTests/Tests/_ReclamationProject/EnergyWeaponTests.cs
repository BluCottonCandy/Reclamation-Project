#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ReclamationProject.EnergyWeapons;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server.DeltaV.Weapons.Ranged.Components;
using Content.Server.Lathe;
using Content.Server.NPC.HTN;
using Content.Server.Power.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.ScribeResearch;
using Content.Shared._ReclamationProject.Weapons.Ranged;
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
using EnergyHeatStatus = Content.Client._ReclamationProject.EnergyWeapons.EnergyHeatStatus;
using EnergyWorkbenchWindow = Content.Client._ReclamationProject.EnergyWeapons.EnergyWorkbenchWindow;
using SolderCanvas = Content.Client._ReclamationProject.EnergyWeapons.SolderCanvas;
using SpriteSystem = Robust.Client.GameObjects.SpriteSystem;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - parts for energy weapons, the soldering, and the two all-in-one desks.</summary>
public sealed class EnergyWeaponTests : InteractionTest
{
    private const string BrotherhoodDesk = "RPEnergyWorkbenchBrotherhood";
    private const string InstituteDesk = "RPEnergyWorkbenchInstitute";
    private const string MinutemenDesk = "RPEnergyWorkbenchMinutemen";
    private const string ScribeId = "N14IDBrotherhoodOfSteelHolotagScribe";

    protected override string PlayerPrototype => "MobHuman";

    private IEnumerable<EntityPrototype> Guns() => ProtoMan.EnumeratePrototypes<EntityPrototype>()
        .Where(p => !p.Abstract && p.TryGetComponent<EnergyWeaponComponent>(out _, SEntMan.ComponentFactory));

    /// <summary>What a shot uses. A tesla cell has a beam as well, but that one is switched off.</summary>
    private float ShotCost(EntityUid cell) => SEntMan.TryGetComponent<ProjectileBatteryAmmoProviderComponent>(cell, out var bolts)
        ? bolts.FireCost
        : SEntMan.GetComponent<HitscanBatteryAmmoProviderComponent>(cell).FireCost;

    #region Data

    [Test]
    public async Task ShownNumbersMatchTheRealGuns()
    {
        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<ContainerSystem>();
            Assert.That(Guns().Count(), Is.GreaterThanOrEqualTo(75));
            Assert.Multiple(() =>
            {
                foreach (var proto in Guns())
                {
                    var gun = SEntMan.SpawnEntity(proto.ID, MapData.GridCoords);
                    var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
                    if (comp.Dual)
                        continue; // its numbers come from the cell, see the arm laser tests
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
                    Assert.That(ShotCost(cell), Is.EqualTo(comp.ShotCost).Within(0.01f), $"{proto.ID} shot cost");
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
                // Institute parts look like any other attachment, never "???" (user, 2026-12-26).
                Assert.That(ProtoMan.Index(item).Components.ContainsKey("InstituteTech"), Is.False, item.Id);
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
                if (comp.Dual)
                    PutSide(gun, "HighSpeedElectrode", true);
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
    [TestCase("WeaponEnergyGun")]
    [TestCase("WeaponEnergyGunMini")]
    [TestCase("WeaponEnergyGunMultiphase")]
    [TestCase("WeaponEnergyGunPistol")]
    [TestCase("WeaponEnergyRevolver")]
    [TestCase("WeaponLaserCannon")]
    [TestCase("WeaponLaserGun")]
    [TestCase("WeaponPulseCarbine")]
    [TestCase("WeaponPulsePistol")]
    [TestCase("WeaponPulseRifle")]
    [TestCase("WeaponTaser")]
    [TestCase("WeaponTeslaGun")]
    [TestCase("WeaponParticleDecelerator")]
    [TestCase("WeaponPistolCHIMP")]
    [TestCase("CommonwealthZetanBlaster")]
    public async Task AdminGunsTakePartsInEveryMode(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnEntity(id, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            var battery = SEntMan.System<Content.Server.Power.EntitySystems.BatterySystem>();
            var costs = SEntMan.TryGetComponent<BatteryWeaponFireModesComponent>(gun, out var fire) ? fire.FireModes.Select(m => m.FireCost).ToList()
                : SEntMan.TryGetComponent<EnergyGunComponent>(gun, out var energy) ? energy.FireModes.Select(m => m.FireCost).ToList()
                : new List<float>();
            var modes = Math.Max(1, costs.Count);
            float Cost() => ShotCost(gun);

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
                    var next = costs.Count < 2 ? cost : costs[(mode + 1) % modes];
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

    /// <summary>A nozzle shapes the plasma. How hard the gun hits stays the gun's own.</summary>
    [Test]
    public async Task EveryPartWorksInEveryPlasmaGun()
    {
        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<ContainerSystem>();
            var battery = SEntMan.System<Content.Server.Power.EntitySystems.BatterySystem>();
            Assert.Multiple(() =>
            {
                foreach (var proto in Guns())
                {
                    var gun = SEntMan.SpawnEntity(proto.ID, MapData.GridCoords);
                    var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
                    if (!comp.Plasma)
                        continue;

                    var cell = containers.GetContainer(gun, "gun_magazine").ContainedEntities[0];
                    foreach (var part in ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().Where(p => EnergyWeaponMath.FitsGun(p, comp)).ToList())
                    {
                        battery.SetCharge(cell, comp.CellCharge);
                        Put(gun, part.ID);
                        // Three beams side by side only all hit up close.
                        var wide = comp.Pellets > 1 && part.TripleInstantBolt != null;
                        Assert.That(Damage(Fire(gun, wide ? 0.8f : 2f)), Is.EqualTo(EnergyWeaponMath.Stats(comp, 1f, ProtoMan).Damage).Within(0.6f), $"{proto.ID} {part.ID}");
                        Assert.That(ShotCost(cell), Is.EqualTo(comp.ShotCost * EnergyWeaponMath.CostMultiplier(comp, ProtoMan)).Within(0.01f), $"{proto.ID} {part.ID} cost");
                        SEntMan.System<EnergyWeaponSystem>().SetPart((gun, comp), part.Slot, null);
                    }
                }
            });
        });
    }

    /// <summary>Parts change the whole cranked shot, not only the part of it before cranking.</summary>
    [Test]
    [TestCase("MinutemenWeaponLaserMusket")]
    [TestCase("MinutemenWeaponHeavyLaserMusket")]
    [TestCase("MinutemenWeaponLaserShotgun")]
    public async Task PartsCountForCrankedShots(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnEntity(id, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            var crank = SEntMan.GetComponent<CrankChargeComponent>(gun);
            var cell = SEntMan.System<ContainerSystem>().GetContainer(gun, "gun_magazine").ContainedEntities[0];
            float Cranked()
            {
                SEntMan.System<Content.Server.Power.EntitySystems.BatterySystem>().SetCharge(cell, comp.CellCharge);
                crank.Charges = 1; // more would drop them, and then the last beams go over them
                return Damage(Fire(gun, 0.8f));
            }

            var normal = Cranked();
            Assert.That(normal, Is.GreaterThan(comp.Damage + 9f), "cranking did nothing");
            foreach (var part in ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().Where(p => EnergyWeaponMath.FitsGun(p, comp)).ToList())
            {
                Put(gun, part.ID);
                Assert.That(Cranked(), Is.EqualTo(normal * EnergyWeaponMath.Multiplier(comp, EnergyStat.Damage, ProtoMan)).Within(0.8f), part.ID);
                SEntMan.System<EnergyWeaponSystem>().SetPart((gun, comp), part.Slot, null);
            }
        });
    }

    [Test]
    [TestCase("N14WeaponTeslaCannon")]
    [TestCase("N14Cryolator")]
    [TestCase("N14CrystalizingCryolator")]
    public async Task PartsWorkInOddGuns(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnEntity(id, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            var cell = SEntMan.System<ContainerSystem>().GetContainer(gun, "gun_magazine").ContainedEntities[0];
            var off = SEntMan.TryGetComponent<HitscanBatteryAmmoProviderComponent>(cell, out var beam) ? beam.FireCost : 0f;
            Put(gun, "BoostedCapacitor");
            Assert.That(ShotCost(cell), Is.EqualTo(comp.ShotCost * EnergyWeaponMath.CostMultiplier(comp, ProtoMan)).Within(0.01f));
            Assert.That(beam?.FireCost ?? 0f, Is.EqualTo(off), "the switched off beam came on");
            Assert.That(Damage(Fire(gun, 2f)), Is.EqualTo(comp.Damage * EnergyWeaponMath.Multiplier(comp, EnergyStat.Damage, ProtoMan)).Within(0.6f));
        });
    }

    #endregion

    #region The arm laser

    private const string ArmLaser = "RPAugItemArmLaser";

    private void PutSide(EntityUid arm, string part, bool plasma) => SEntMan.System<EnergyWeaponSystem>().SetPart(
        (arm, SEntMan.GetComponent<EnergyWeaponComponent>(arm)), ProtoMan.Index<EnergyPartPrototype>(part).Slot, new FittedEnergyPart { Part = part }, plasma);

    private EntityUid Load(EntityUid arm, string? cell)
    {
        var containers = SEntMan.System<ContainerSystem>();
        var slot = containers.GetContainer(arm, "gun_magazine");
        foreach (var old in slot.ContainedEntities.ToList())
        {
            containers.Remove(old, slot);
            SEntMan.DeleteEntity(old);
        }

        if (cell == null)
            return arm;
        var fresh = SEntMan.SpawnEntity(cell, MapData.GridCoords);
        Assert.That(containers.Insert(fresh, slot), $"it doesn't take {cell}");
        return fresh;
    }

    /// <summary>Two of every place: laser parts work with laser cells, plasma parts with plasma cells (user, 2026-12-25).</summary>
    [Test]
    [TestCase("N14MicrofusionCell", false)]
    [TestCase("N14PlasmaCartridge", true)]
    [TestCase("N14PlasmaCartridgeMultiplas", true)]
    [TestCase("N14PlasmaShell", true)]
    [TestCase("N14CryoCell", false)]
    [TestCase("N14TeslaElectronChargePack", false)]
    public async Task ArmLaserPartsWorkWithTheirOwnCells(string cellId, bool plasma)
    {
        await Server.WaitAssertion(() =>
        {
            var arm = SEntMan.SpawnEntity(ArmLaser, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(arm);
            var weapons = SEntMan.System<EnergyWeaponSystem>();
            var dial = SEntMan.System<CyberLaserSystem>();
            var battery = SEntMan.System<Content.Server.Power.EntitySystems.BatterySystem>();
            var cell = Load(arm, cellId);
            Assert.That(comp.Plasma, Is.EqualTo(plasma), "it uses the wrong side");
            var (cost, damage) = (ShotCost(cell), Damage(Fire(arm, 0.8f)));
            Assert.That(damage, Is.GreaterThan(5f));

            Assert.Multiple(() =>
            {
                foreach (var side in new[] { false, true })
                foreach (var part in ProtoMan.EnumeratePrototypes<EnergyPartPrototype>()
                             .Where(p => EnergyWeaponMath.FitsGun(p.Slot, side) && EnergyWeaponMath.FitsArm(p)).ToList())
                {
                    battery.SetCharge(cell, 99999f);
                    PutSide(arm, part.ID, side);
                    // The other side's parts do nothing with this cell.
                    var (hurt, power) = side == plasma
                        ? (EnergyWeaponMath.Multiplier(comp, EnergyStat.Damage, ProtoMan), EnergyWeaponMath.CostMultiplier(comp, ProtoMan))
                        : (1f, 1f);
                    Assert.That(Damage(Fire(arm, 0.8f)), Is.EqualTo(damage * hurt).Within(0.8f), $"{part.ID} damage, plasma side: {side}");
                    Assert.That(ShotCost(cell), Is.EqualTo(cost * power).Within(0.01f), $"{part.ID} cost, plasma side: {side}");
                    dial.SetPower((arm, SEntMan.GetComponent<CyberLaserComponent>(arm)), CyberLaserPower.High);
                    Assert.That(ShotCost(cell), Is.EqualTo(cost * power * 2f).Within(0.01f), $"{part.ID} and the power dial");
                    dial.SetPower((arm, SEntMan.GetComponent<CyberLaserComponent>(arm)), CyberLaserPower.Normal);
                    weapons.SetPart((arm, comp), part.Slot, null, side);
                    Assert.That(ShotCost(cell), Is.EqualTo(cost).Within(0.01f), $"{part.ID} left its cost behind");
                }
            });
        });
    }

    [Test]
    public async Task ArmLaserKeepsTwelvePartsAndSwapsSides()
    {
        await Server.WaitAssertion(() =>
        {
            var arm = SEntMan.SpawnEntity(ArmLaser, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(arm);
            foreach (var side in new[] { false, true })
            {
                var fitting = ProtoMan.EnumeratePrototypes<EnergyPartPrototype>()
                    .Where(p => EnergyWeaponMath.FitsGun(p.Slot, side) && EnergyWeaponMath.FitsArm(p)).GroupBy(p => p.Slot).ToList();
                Assert.That(fitting, Has.Count.EqualTo(6));
                foreach (var slot in fitting)
                    PutSide(arm, slot.OrderBy(p => p.ID).First().ID, side);
            }

            Assert.That(comp.Parts, Has.Count.EqualTo(6));
            Assert.That(comp.OtherParts, Has.Count.EqualTo(6));
            Assert.That(comp.Parts, Contains.Key(EnergyPartSlot.Lens));
            var cell = Load(arm, "N14PlasmaCartridge");
            Assert.That(comp.Parts, Contains.Key(EnergyPartSlot.Nozzle), "plasma goes through the plasma parts");
            Assert.That(comp.OtherParts, Contains.Key(EnergyPartSlot.Lens));
            var normal = SEntMan.SpawnEntity("N14PlasmaCartridge", MapData.GridCoords);
            var containers = SEntMan.System<ContainerSystem>();
            containers.Remove(cell, containers.GetContainer(arm, "gun_magazine"));
            Assert.That(ShotCost(cell), Is.EqualTo(ShotCost(normal)).Within(0.01f), "the loose cell kept the arm's cost");
            Assert.That(comp.Parts, Contains.Key(EnergyPartSlot.Lens), "with no cell it's a laser again");
        });
    }

    /// <summary>Without parts it never overheats. With them the power dial matters, and too hot burns your arm.</summary>
    [Test]
    public async Task ArmLaserOverheats()
    {
        await Server.WaitAssertion(() =>
        {
            var arm = SEntMan.SpawnEntity(ArmLaser, MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(arm);
            var laser = SEntMan.GetComponent<CyberLaserComponent>(arm);
            var user = SEntMan.SpawnEntity("MobHuman", MapData.GridCoords);
            Load(arm, "N14MicrofusionCell");
            for (var i = 0; i < 100; i++)
                Shot();
            Assert.That(comp.Lock, Is.EqualTo(EnergyLock.None));
            Assert.That(Damage(user), Is.Zero);

            PutSide(arm, "HeatSink", false);
            SEntMan.System<CyberLaserSystem>().SetPower((arm, laser), CyberLaserPower.High);
            for (var i = 0; i < 300 && comp.Lock == EnergyLock.None; i++)
                Shot();
            Assert.That(comp.Lock, Is.EqualTo(EnergyLock.Overheated));
            Assert.That(Damage(user), Is.GreaterThan(3f), "it didn't burn");

            void Shot()
            {
                var ev = new GunShotEvent(user, new List<(EntityUid? Uid, IShootable Shootable)> { (null, null!) });
                SEntMan.EventBus.RaiseLocalEvent(arm, ref ev);
            }
        });
    }

    /// <summary>It can't be put down, so you click the desk with it. Folding it in ends that.</summary>
    [Test]
    public async Task ArmLaserAtTheDesk()
    {
        await SpawnTarget(BrotherhoodDesk);
        EntityUid desk = default, augment = default, arm = default;
        await Server.WaitAssertion(() =>
        {
            Equip(SPlayer, ScribeId);
            desk = SEntMan.GetEntity(Target!.Value);
            augment = SEntMan.System<Content.Shared.Implants.SharedSubdermalImplantSystem>().AddImplant(SPlayer, "RPAugArmLaser")!.Value;
            SEntMan.EventBus.RaiseLocalEvent(augment, new CyberPopOutToggleEvent { Performer = SPlayer });
            arm = SEntMan.GetComponent<CyberPopOutComponent>(augment).Deployed!.Value;
        });
        await RunTicks(5);
        await Interact();
        await RunTicks(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<EnergyWorkbenchComponent>(desk).Arm, Is.EqualTo(arm), "clicking the desk with it did nothing");
            Assert.That(SEntMan.System<UserInterfaceSystem>().IsUiOpen(desk, EnergyWorkbenchUiKey.Key, SPlayer), "the window didn't open");
            Store(desk, "RPEnergyPartHeatSink");
            Store(desk, "RPEnergyPartHeatSink");
            Send(desk, new EnergyFitPartMessage("HeatSink", false));
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<EnergyWorkbenchWindow>();
            Assert.That(FindButton(window, Loc.GetString("energy-workbench-scrap"))?.VisibleInTree ?? false, Is.False, "you can't scrap your arm");
        });
        await PressButton("energy-workbench-side-plasma");
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(arm);
            Assert.That(SEntMan.GetComponent<EnergyWorkbenchComponent>(desk).ArmPlasma, "the plasma button did nothing");
            Send(desk, new EnergyFitPartMessage("HeatSink", false));
            Assert.That(comp.Parts.Values.Single().Part.Id, Is.EqualTo("HeatSink"));
            Assert.That(comp.OtherParts.Values.Single().Part.Id, Is.EqualTo("HeatSink"), "the plasma side has its own places");
            Assert.That(Stored(desk), Is.Empty);

            Send(desk, new EnergyScrapGunMessage());
            Assert.That(SEntMan.EntityExists(arm), "it scrapped the arm");
            Send(desk, new EnergyRemovePartMessage(EnergyPartSlot.Cooling));
            Assert.That(comp.OtherParts, Is.Empty);
            Assert.That(comp.Parts, Has.Count.EqualTo(1));
            Assert.That(Stored(desk), Has.Count.EqualTo(1));

            // These only make sense on a gun.
            Store(desk, ProtoMan.Index<EnergyPartPrototype>("WattzRegulator").Item);
            Send(desk, new EnergyFitPartMessage("WattzRegulator", false));
            Assert.That(Stored(desk), Has.Count.EqualTo(2));

            SEntMan.EventBus.RaiseLocalEvent(augment, new CyberPopOutToggleEvent { Performer = SPlayer });
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<EnergyWorkbenchComponent>(desk).Arm, Is.Null, "the desk still holds the arm");
            Send(desk, new EnergyFitPartMessage("HeatSink", false));
            Assert.That(SEntMan.GetComponent<EnergyWeaponComponent>(arm).OtherParts, Is.Empty);
        });
    }

    private async Task PressButton(string text)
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

    /// <summary>The parts and the power dial come back with a kept augment. Saves from before this still load.</summary>
    [Test]
    public async Task ArmLaserPartsAreSaved()
    {
        await Server.WaitAssertion(() =>
        {
            var implants = SEntMan.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            var features = SEntMan.System<CyberFeaturesSystem>();
            var persistence = SEntMan.System<CyberPersistenceSystem>();
            var weapons = SEntMan.System<EnergyWeaponSystem>();
            var body = SEntMan.SpawnEntity("MobHuman", MapData.GridCoords);
            var augment = implants.AddImplant(body, "RPAugArmLaser")!.Value;
            var arm = features.GetOrMake((augment, SEntMan.GetComponent<CyberPopOutComponent>(augment)));
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(arm);
            weapons.SetPart((arm, comp), EnergyPartSlot.Lens, new FittedEnergyPart { Part = "LancerPrism", Institute = true, Grade = SolderGrade.Clean }, false);
            weapons.SetPart((arm, comp), EnergyPartSlot.Cooling, new FittedEnergyPart { Part = "HeatSink" }, true);
            Load(arm, "N14PlasmaCartridge"); // sides are swapped while saving
            SEntMan.System<CyberLaserSystem>().SetPower((arm, SEntMan.GetComponent<CyberLaserComponent>(arm)), CyberLaserPower.High);

            var json = System.Text.Json.JsonSerializer.Serialize(persistence.Snapshot(body));
            var saved = System.Text.Json.JsonSerializer.Deserialize<CyberPersistenceSystem.SavedBody>(json)!;
            saved.Augments[0].Parts!.Add(new EnergyWeaponSystem.SavedPart { Slot = "Chip", Part = "NoLongerExists" });
            var (back, _, power) = Restored(saved);
            Assert.That(back.Plasma, Is.False);
            var lens = back.Parts.Values.Single();
            Assert.That((lens.Part.Id, lens.Institute, lens.Grade), Is.EqualTo(("LancerPrism", true, SolderGrade.Clean)));
            Assert.That(back.OtherParts.Values.Single().Part.Id, Is.EqualTo("HeatSink"));
            Assert.That(power, Is.EqualTo(CyberLaserPower.High));

            var old = System.Text.Json.JsonSerializer.Deserialize<CyberPersistenceSystem.SavedBody>(
                "{\"Augments\":[{\"Proto\":\"RPAugArmLaser\",\"ShutDown\":false,\"Broken\":false}],\"ExpanderDoses\":0,\"Limbs\":[]}")!;
            var (plain, _, normal) = Restored(old);
            Assert.That(plain.Parts.Count + plain.OtherParts.Count, Is.Zero);
            Assert.That(normal, Is.EqualTo(CyberLaserPower.Normal));

            (EnergyWeaponComponent, EntityUid, CyberLaserPower) Restored(CyberPersistenceSystem.SavedBody save)
            {
                var next = SEntMan.SpawnEntity("MobHuman", MapData.GridCoords);
                persistence.Restore(next, save);
                var again = SEntMan.System<CyberwareSystem>().GetAugments(next).Single().Uid;
                var item = features.GetOrMake((again, SEntMan.GetComponent<CyberPopOutComponent>(again)));
                return (SEntMan.GetComponent<EnergyWeaponComponent>(item), item, SEntMan.GetComponent<CyberLaserComponent>(item).Power);
            }
        });
    }

    #endregion

    #region Lenses and heat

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

    /// <summary>You can see how hot the gun in your hand is, and how long to wait (user, 2026-12-25).</summary>
    [Test]
    public async Task HeatShowsNextToTheAmmo()
    {
        var held = await PlaceInHands("N14WeaponLaserRifle");
        await RunTicks(10);
        var gun = SEntMan.GetEntity(held);
        EnergyHeatStatus status = default!;
        await Client.WaitAssertion(() =>
        {
            var ev = new Content.Client.Items.ItemStatusCollectMessage();
            CEntMan.EventBus.RaiseLocalEvent(CEntMan.GetEntity(held), ev);
            status = ev.Controls.OfType<EnergyHeatStatus>().Single();
            UiMan.RootControl.AddChild(status);
            Assert.That(status.Row.Visible, Is.False, "a gun without parts never overheats");
        });
        await Server.WaitPost(() => Put(gun, "LancerPrism"));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(status.Row.Visible);
            Assert.That(status.Text.Text, Is.EqualTo(Loc.GetString("energy-weapon-status-heat")));
        });

        await Heat(90f, EnergyLock.None); // cools while the test runs
        await Client.WaitAssertion(() => Assert.That(status.Text.Text, Is.EqualTo(Loc.GetString("energy-weapon-status-hot"))));
        await Heat(100f, EnergyLock.Overheated);
        await Client.WaitAssertion(() =>
        {
            var system = CEntMan.System<Content.Client._ReclamationProject.EnergyWeapons.EnergyWeaponSystem>();
            var comp = CEntMan.GetComponent<EnergyWeaponComponent>(CEntMan.GetEntity(held));
            Assert.That(status.Text.Text, Does.StartWith("OVERHEATED"));
            Assert.That(system.SecondsUntilReady(comp), Is.InRange(1.2f, 2f));
        });

        // The number is right: it fires when the wait is over and not before.
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() => Assert.That(CanFire(), Is.False));
        await RunSeconds(0.9f);
        await Client.WaitAssertion(() => Assert.That(status.Text.Text, Does.Not.StartWith("OVERHEATED")));
        await Server.WaitAssertion(() => Assert.That(CanFire()));
        await Client.WaitPost(() => status.Orphan());

        async Task Heat(float heat, EnergyLock state)
        {
            await Server.WaitPost(() =>
            {
                var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
#pragma warning disable RA0002
                (comp.Heat, comp.HeatTime, comp.Lock) = (heat, STiming.CurTime, state);
#pragma warning restore RA0002
                SEntMan.Dirty(gun, comp);
            });
            await RunTicks(6);
        }

        bool CanFire()
        {
            var ev = new AttemptShootEvent(SPlayer, null);
            SEntMan.EventBus.RaiseLocalEvent(gun, ref ev);
            return !ev.Cancelled;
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
            foreach (var id in new[] { BrotherhoodDesk, InstituteDesk, MinutemenDesk })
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
                Equip(member, id == BrotherhoodDesk ? ScribeId : id == MinutemenDesk ? "MinutemenIDDogtagsPrivate" : "InstituteDivisionHeadIDCard");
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

        Task Press(string text) => PressButton(text);
    }

    private static Robust.Client.UserInterface.Controls.Button? FindButton(Robust.Client.UserInterface.Control control, string text)
    {
        if (control is Robust.Client.UserInterface.Controls.Button button && HasText(button, text))
            return button;
        return control.Children.Select(c => FindButton(c, text)).FirstOrDefault(b => b != null);
    }

    private static bool HasText(Robust.Client.UserInterface.Control control, string text) =>
        control is Robust.Client.UserInterface.Controls.Label label && label.Text == text || control.Children.Any(c => HasText(c, text));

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
    [TestCase(MinutemenDesk, "MinutemenIDDogtagsPrivate")]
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

    /// <summary>
    /// A part the Director fitted themselves: hardly any bad side left, and ten more points of good one
    /// (user, 2026-12-28).
    /// </summary>
    [Test]
    public async Task TheDirectorsPartsHaveAlmostNoDownside()
    {
        await Server.WaitAssertion(() =>
        {
            var parts = ProtoMan.EnumeratePrototypes<EnergyPartPrototype>().ToList();
            Assert.That(parts, Is.Not.Empty);

            var checkedGood = 0;
            var checkedBad = 0;
            Assert.Multiple(() =>
            {
                foreach (var part in parts)
                {
                    foreach (var stat in Enum.GetValues<EnergyStat>())
                    {
                        var plain = EnergyWeaponMath.Value(part, stat, false);
                        var mine = EnergyWeaponMath.Value(part, stat, false, SolderGrade.Good, true);
                        if (MathF.Abs(plain - 1f) < 0.001f)
                        {
                            Assert.That(mine, Is.EqualTo(plain).Within(0.001f), $"{part.ID} {stat} came from nowhere");
                            continue;
                        }

                        if (EnergyWeaponMath.IsBad(stat, plain))
                        {
                            // A tenth of what it was, so it is nearly nothing.
                            checkedBad++;
                            Assert.That(MathF.Abs(mine - 1f), Is.LessThan(MathF.Abs(plain - 1f)),
                                $"{part.ID} {stat} is still as bad for the Director");
                            Assert.That(MathF.Abs(mine - 1f), Is.LessThanOrEqualTo(MathF.Abs(plain - 1f) * 0.11f + 0.001f)
                                .Or.EqualTo(0.8f).Within(0.001f), $"{part.ID} {stat} kept too much of its bad side");
                        }
                        else
                        {
                            // Ten points better: 30% becomes 40%.
                            checkedGood++;
                            var want = EnergyWeaponMath.MoreIsWorse(stat)
                                ? plain - EnergyWeaponMath.DirectorBonus
                                : plain + EnergyWeaponMath.DirectorBonus;
                            Assert.That(mine, Is.EqualTo(MathF.Max(0.2f, want)).Within(0.001f), $"{part.ID} {stat} was not polished");
                        }
                    }
                }
            });
            Assert.That(checkedGood, Is.GreaterThan(0), "no good sides to check");
            Assert.That(checkedBad, Is.GreaterThan(0), "no bad sides to check");

            // The catch a part comes with is gone too, and what bad side is left is far smaller.
            var withCatch = parts.First(p => p.CatchText != null);
            var catchText = Loc.GetString(withCatch.CatchText!);
            Assert.That(EnergyWeaponMath.Describe(withCatch, false).Bad, Does.Contain(catchText), "nothing to lose");
            Assert.That(EnergyWeaponMath.Describe(withCatch, false, SolderGrade.Good, true).Bad, Does.Not.Contain(catchText),
                "the Director's part still has its catch");

            var gun = SEntMan.SpawnEntity(Guns().First(g =>
                g.TryGetComponent<EnergyWeaponComponent>(out var e, SEntMan.ComponentFactory) && !e.Plasma && !e.Bolts).ID,
                MapData.GridCoords);
            var comp = SEntMan.GetComponent<EnergyWeaponComponent>(gun);
            var lens = parts.First(p => p.Slot == EnergyPartSlot.Lens &&
                p.Stats.Any(s => s.Key == EnergyStat.Damage && !EnergyWeaponMath.IsBad(s.Key, s.Value)));
            var weapons = SEntMan.System<EnergyWeaponSystem>();
            weapons.SetPart((gun, comp), lens.Slot, new FittedEnergyPart { Part = lens.ID });
            var normal = EnergyWeaponMath.Stats(comp, 1f, ProtoMan);
            weapons.SetPart((gun, comp), lens.Slot, new FittedEnergyPart { Part = lens.ID, Director = true });
            var directors = EnergyWeaponMath.Stats(comp, 1f, ProtoMan);
            Assert.That(directors.Damage, Is.GreaterThanOrEqualTo(normal.Damage), $"{lens.ID} is no better in the Director's hands");
        });
    }
}
