#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server.Body.Components;
using Content.Server.Traits;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Armor;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Inventory;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Explosion;
using Robust.Shared.Containers;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Projectiles;
using Content.Shared.Traits;
using Content.Shared.Verbs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Pip-Boy bio-monitor: bullet embed chances, fragments landing in the aimed limb,
/// the per-limb state the window shows, removal times (hands / tools / skilled) and the Field Medic perk.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class BioMonitorTests
{
    private static bool ShowsText(Control control, string text) =>
        control.Visible && (control is Label label && label.Text?.Contains(text) == true ||
                            control.Children.Any(child => ShowsText(child, text)));

    [Test]
    public async Task HandheldScannerShowsOrganInjuriesAndRefreshesAfterTreatment()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        var ticksPerSecond = pair.Server.ResolveDependency<IGameTiming>().TickRate;
        EntityUid patient = default, liver = default;
        string injured = "", missing = "", heading = "";

        await pair.Server.WaitAssertion(() =>
        {
            var medic = em.SpawnTraumaPatient(map.GridCoords);
            patient = em.SpawnTraumaPatient(map.GridCoords.Offset(new Vector2(1, 0)));
            pair.Server.PlayerMan.SetAttachedEntity(session, medic);
            var scanner = em.SpawnEntity("N14HandheldHealthAnalyzer", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(medic, scanner), Is.True);
            liver = em.System<SharedBodySystem>().GetBodyOrgans(patient).Single(o =>
                em.TryGetComponent<TraumaOrganComponent>(o.Id, out var organ) && organ.Kind == TraumaKind.Liver).Id;
            // Keep the displayed value stable during the timed scan and its network refreshes.
            em.GetComponent<TraumaBodyComponent>(patient).TickAccumulator = -30;
            em.System<TraumaSystem>().SetOrganDamage(liver, 35);
            heading = Loc.GetString("bio-monitor-organ-injuries");
            injured = Loc.GetString("trauma-report-organ", ("organ", em.GetComponent<MetaDataComponent>(liver).EntityName),
                ("health", "65"), ("maximum", "100"), ("status", Loc.GetString("trauma-limb-functional")));
            missing = Loc.GetString("trauma-organ-missing", ("organ", Loc.GetString("trauma-organ-liver")), ("count", 1));
            em.EventBus.RaiseLocalEvent(scanner, new AfterInteractEvent(medic, scanner, patient, map.GridCoords, true));
        });
        await pair.RunTicksSync(3 * ticksPerSecond);
        await pair.Client.WaitAssertion(() =>
        {
            var window = ui.WindowRoot.Children.OfType<BioMonitorWindow>().Single();
            Assert.That(ShowsText(window, injured), Is.True, injured);
            Assert.That(ShowsText(window, heading), Is.True);
        });

        await pair.Server.WaitAssertion(() => em.System<TraumaSystem>().SetOrganDamage(liver, 0));
        await pair.RunTicksSync(2 * ticksPerSecond);
        await pair.Client.WaitAssertion(() =>
        {
            var window = ui.WindowRoot.Children.OfType<BioMonitorWindow>().Single();
            Assert.That(ShowsText(window, heading), Is.False, "A repaired organ should clear the warning.");
        });

        await pair.Server.WaitAssertion(() => Assert.That(em.System<SharedBodySystem>().RemoveOrgan(liver), Is.True));
        await pair.RunTicksSync(2 * ticksPerSecond);
        await pair.Client.WaitAssertion(() =>
        {
            var window = ui.WindowRoot.Children.OfType<BioMonitorWindow>().Single();
            Assert.That(ShowsText(window, missing), Is.True, missing);
            Assert.That(ShowsText(window, injured), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    // #Reclamation Project - player request: the scan shows the whole-body damage by group and type
    // (what topicals and stims heal), not just each limb's integrity.
    [Test]
    public async Task ScannerShowsTotalDamageByType()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        var ticksPerSecond = pair.Server.ResolveDependency<IGameTiming>().TickRate;
        string brute = "", blunt = "", burn = "", heat = "", header = "";

        await pair.Server.WaitAssertion(() =>
        {
            var medic = em.SpawnTraumaPatient(map.GridCoords);
            var patient = em.SpawnTraumaPatient(map.GridCoords.Offset(new Vector2(1, 0)));
            pair.Server.PlayerMan.SetAttachedEntity(session, medic);
            var scanner = em.SpawnEntity("N14HandheldHealthAnalyzer", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(medic, scanner), Is.True);
            em.GetComponent<TraumaBodyComponent>(patient).TickAccumulator = -30;
            em.System<DamageableSystem>().TryChangeDamage(patient,
                new DamageSpecifier { DamageDict = new() { ["Blunt"] = 20, ["Heat"] = 10 } }, true);

            brute = protos.Index<Content.Shared.Damage.Prototypes.DamageGroupPrototype>("Brute").LocalizedName;
            burn = protos.Index<Content.Shared.Damage.Prototypes.DamageGroupPrototype>("Burn").LocalizedName;
            blunt = protos.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Blunt").LocalizedName;
            heat = protos.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Heat").LocalizedName;
            header = Loc.GetString("bio-monitor-damage");
            em.EventBus.RaiseLocalEvent(scanner, new AfterInteractEvent(medic, scanner, patient, map.GridCoords, true));
        });
        await pair.RunTicksSync(3 * ticksPerSecond);
        await pair.Client.WaitAssertion(() =>
        {
            var window = ui.WindowRoot.Children.OfType<BioMonitorWindow>().Single();
            Assert.That(ShowsText(window, header), Is.True, "a Damage line");
            Assert.That(ShowsText(window, brute), Is.True, brute);
            Assert.That(ShowsText(window, blunt), Is.True, blunt);
            Assert.That(ShowsText(window, burn), Is.True, burn);
            Assert.That(ShowsText(window, heat), Is.True, heat);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AssessHealthOpensThePatientsMonitorWhileTheMedicCanReachThem()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        EntityUid medic = default, patient = default;

        Verb? Assessment(EntityUid target) => em.System<SharedVerbSystem>().GetLocalVerbs(target, medic, typeof(Verb))
            .SingleOrDefault(v => v.Text == Loc.GetString("bio-monitor-assess-health"));

        await pair.Server.WaitAssertion(() =>
        {
            medic = em.SpawnTraumaPatient(map.GridCoords);
            patient = em.SpawnTraumaPatient(map.GridCoords.Offset(new Vector2(1, 0)));
            em.System<MetaDataSystem>().SetEntityName(patient, "Assessment patient");
            pair.Server.PlayerMan.SetAttachedEntity(session, medic);
            em.EnsureComponent<SpecialComponent>(medic);
            var special = em.System<SharedSpecialSystem>();
            Assert.That(special.TrySetBase(medic, SpecialStat.Intelligence, 9), Is.True);
            var pipBoy = em.SpawnEntity("N14EnclaveTrooperPipboy", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(medic, pipBoy), Is.True);
            Assert.That(em.System<BioMonitorSystem>().CanSelfScan(medic), Is.True);
            Assert.That(Assessment(patient), Is.Null);
            em.DeleteEntity(pipBoy);

            Assert.That(special.TrySetBase(medic, SpecialStat.Intelligence, 10), Is.True);
            Assert.That(Assessment(medic), Is.Null, "Self-scans already have an action.");
            var assess = Assessment(patient);
            Assert.That(assess, Is.Not.Null);
            assess!.Act!();
        });
        await pair.RunTicksSync(15);
        await pair.Client.WaitAssertion(() =>
        {
            var window = ui.WindowRoot.Children.OfType<BioMonitorWindow>().Single();
            Assert.That(ShowsText(window, "Assessment patient"), Is.True);
        });

        await pair.Server.WaitAssertion(() =>
            Assert.That(em.System<SharedSpecialSystem>().TrySetBase(medic, SpecialStat.Intelligence, 9), Is.True));
        await pair.RunTicksSync(90);
        await pair.Client.WaitAssertion(() => Assert.That(ui.WindowRoot.Children.OfType<BioMonitorWindow>(), Is.Empty));

        await pair.Server.WaitAssertion(() =>
        {
            em.EnsureComponent<SelfMedicComponent>(medic);
            var assess = Assessment(patient);
            Assert.That(assess, Is.Not.Null);
            assess!.Act!();
        });
        await pair.RunTicksSync(15);
        await pair.Client.WaitAssertion(() => Assert.That(ui.WindowRoot.Children.OfType<BioMonitorWindow>(), Has.Exactly(1).Items));
        await pair.Server.WaitAssertion(() =>
        {
            em.System<SharedTransformSystem>().SetCoordinates(patient, map.GridCoords.Offset(new Vector2(6, 0)));
            Assert.That(Assessment(patient), Is.Null);
        });
        await pair.RunTicksSync(90);
        await pair.Client.WaitAssertion(() => Assert.That(ui.WindowRoot.Children.OfType<BioMonitorWindow>(), Is.Empty));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScanShowsWholeBodyDamageByType()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var monitor = em.System<BioMonitorSystem>();
            Assert.That(monitor.BuildState(patient, patient, BioMonitorSource.Scanner).BodyDamage, Is.Empty);

            var damage = new DamageSpecifier();
            damage.DamageDict["Bloodloss"] = 12;
            damage.DamageDict["Poison"] = 5;
            em.System<DamageableSystem>().TryChangeDamage(patient, damage, true);

            var state = monitor.BuildState(patient, patient, BioMonitorSource.Scanner);
            Assert.That(state.BodyDamage["Bloodloss"], Is.EqualTo(12f).Within(0.01f), "Bloodloss isn't on any limb, but the scan shows it.");
            Assert.That(state.BodyDamage["Poison"], Is.EqualTo(5f).Within(0.01f));
            Assert.That(state.BodyDamage.ContainsKey("Blunt"), Is.False, "Only damage the patient actually has.");
            Assert.That(state.TotalDamage, Is.EqualTo(17f).Within(0.01f));
            em.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EmbedChancesMatchDesign()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        var factory = pair.Server.ResolveDependency<IComponentFactory>();

        await pair.Server.WaitAssertion(() =>
        {
            float Chance(string id, out string fragment)
            {
                Assert.That(prototypes.Index<EntityPrototype>(id).TryGetComponent<BulletEmbedChanceComponent>(out var comp, factory),
                    Is.True, $"{id} should be able to embed");
                fragment = comp!.Fragment;
                return comp.Chance;
            }

            Assert.That(Chance("N14Bullet10mm", out var pistol), Is.EqualTo(0.2f));
            Assert.That(pistol, Is.EqualTo("ReclamationBulletFragmentPistol"));
            Assert.That(Chance("N14Bullet9mm", out _), Is.EqualTo(0.2f));
            Assert.That(Chance("N14Bullet556", out var rifle), Is.EqualTo(0.15f));
            Assert.That(rifle, Is.EqualTo("ReclamationBulletFragmentRifle"));
            Assert.That(Chance("N14Bullet308", out _), Is.EqualTo(0.15f));
            // Spread pellets inherit from their base pellet.
            Assert.That(Chance("PelletShotgun12Spread", out var pellet), Is.EqualTo(0.25f));
            Assert.That(pellet, Is.EqualTo("ReclamationBulletFragmentPellet"));
            Assert.That(Chance("PelletShotgun20Spread", out _), Is.EqualTo(0.25f));

            // Lasers are hitscan (no projectile entity), so they can never embed.

            var perk = prototypes.Index<TraitPrototype>("ReclamationFieldMedic");
            Assert.That(perk.Points, Is.EqualTo(-5), "Field Medic costs 5 points.");
        });
        await pair.CleanReturnAsync();
    }

    // #Reclamation Project - power armor keeps bullets out unless it's broken or the shot breaks through
    // what's left of it. Covers an old-style suit (one integrity pool) and a modular one (a plate per area).
    [TestCase("N14ClothingOuterPowerArmorLegion")]
    [TestCase("N14ClothingOuterPowerArmorT45")]
    public async Task PowerArmorOnlyLetsBulletsInWhenBrokenOrPierced(string suitId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var monitor = em.System<BioMonitorSystem>();
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var suit = em.SpawnEntity(suitId, map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(patient, suit, "outerClothing", force: true), Is.True);
            Assert.That(em.HasComponent<Content.Shared._Misfits.PowerArmor.PowerArmorWornComponent>(patient), Is.True);

            DamageSpecifier Shot(float amount) => new() { DamageDict = new() { ["Piercing"] = amount } };
            Assert.That(monitor.PowerArmorStopsBullet(patient, TargetBodyPart.Torso, Shot(20)), Is.True,
                "an ordinary bullet stays in the armor");
            Assert.That(monitor.PowerArmorStopsBullet(patient, TargetBodyPart.Torso, Shot(100000)), Is.False,
                "a shot bigger than what's left of the armor gets through");
            // Radiation and the like aren't stopped by the plates, so they never count as hitting the armor.
            Assert.That(monitor.PowerArmorStopsBullet(patient, TargetBodyPart.Torso,
                new DamageSpecifier { DamageDict = new() { ["Radiation"] = 100000 } }), Is.True);

            // Break the armor (old suit: the whole pool; modular suit: the chest plate).
            if (em.TryGetComponent<Content.Shared._ReclamationProject.PowerArmor.ModularPowerArmorComponent>(suit, out var modular))
            {
                modular.BrokenSlots.Add(Content.Shared._ReclamationProject.PowerArmor.ArmorPlateSlot.Chest);
                Assert.That(monitor.PowerArmorStopsBullet(patient, TargetBodyPart.Head, Shot(20)), Is.True,
                    "the helmet plate is still fine");
            }
            else
                em.GetComponent<Content.Shared._Misfits.PowerArmor.PowerArmorIntegrityComponent>(suit).Broken = true;

            Assert.That(monitor.PowerArmorStopsBullet(patient, TargetBodyPart.Torso, Shot(20)), Is.False,
                "broken armor lets the bullet in");
            em.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WornPiercingArmorPreventsEmbeddingAtEachCutoff()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var inventory = em.System<InventorySystem>();
            var containers = em.System<SharedContainerSystem>();
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var vest = em.SpawnEntity("N14ClothingOuterLeatherArmor", map.GridCoords);
            var armor = em.GetComponent<ArmorComponent>(vest);

            int FragmentCount() =>
                containers.TryGetContainer(patient, BioMonitorSystem.FragmentContainer, out var inside)
                    ? inside.ContainedEntities.Count : 0;

            void CheckHit(string projectile, bool shouldEmbed)
            {
                var count = FragmentCount();
                var bullet = em.SpawnEntity(projectile, map.GridCoords);
                em.GetComponent<BulletEmbedChanceComponent>(bullet).Chance = 1f;
                var hit = new ProjectileHitEvent(new DamageSpecifier(), patient);
                em.EventBus.RaiseLocalEvent(bullet, ref hit);
                Assert.That(FragmentCount(), Is.EqualTo(count + (shouldEmbed ? 1 : 0)), projectile);
                em.DeleteEntity(bullet);
            }

            // The actual leather suit is rated at 20 Pierce while worn.
            CheckHit("N14Bullet9mm", true);
            Assert.That(inventory.TryEquip(patient, vest, "outerClothing", force: true), Is.True);
            CheckHit("N14Bullet9mm", false);
            CheckHit("PelletShotgun12", true);

            foreach (var (bullet, cutoff) in new[]
            {
                ("N14Bullet10mm", 20), ("PelletShotgun12Spread", 25), ("PelletShotgunSlug", 25),
                ("N14Bullet556", 30), ("N14Bullet762", 30), ("N14Bullet308", 35),
                ("N14BulletOver308", 35), ("N14Bullet50", 35),
            })
            {
                foreach (var rating in new[] { cutoff - 1, cutoff, cutoff + 1 })
                {
                    armor.Modifiers = new DamageModifierSet { Coefficients = { ["Piercing"] = (100 - rating) / 100f } };
                    CheckHit(bullet, rating < cutoff);
                }
            }

            // 20% on the vest plus 15% on the helmet gives 32% effective protection.
            armor.Modifiers = new DamageModifierSet { Coefficients = { ["Piercing"] = 0.8f } };
            var helmet = em.SpawnEntity("ClothingHeadHelmetBasic", map.GridCoords);
            em.GetComponent<ArmorComponent>(helmet).Modifiers =
                new DamageModifierSet { Coefficients = { ["Piercing"] = 0.85f } };
            Assert.That(inventory.TryEquip(patient, helmet, "head", force: true), Is.True);
            CheckHit("N14Bullet556", false);
            CheckHit("N14Bullet308", true);
            Assert.That(inventory.TryUnequip(patient, "head", force: true), Is.True);
            CheckHit("N14Bullet556", true);
            em.DeleteEntity(helmet);
            em.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GroinHitsAndLegacyEmbedsCanBeRemovedFromTheTorso()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var tickRate = pair.Server.ResolveDependency<IGameTiming>().TickRate;
        EntityUid patient = default, rifle = default, star = default;
        float piercingAtRemoval = 0;

        await pair.Server.WaitAssertion(() =>
        {
            patient = em.SpawnTraumaPatient(map.GridCoords);
            var monitor = em.System<BioMonitorSystem>();
            var projectiles = em.System<SharedProjectileSystem>();
            rifle = em.SpawnEntity("ReclamationBulletFragmentRifle", map.GridCoords);
            star = em.SpawnEntity("ThrowingStar", map.GridCoords);
            var fragment = em.GetComponent<BulletFragmentComponent>(rifle);
            var projectile = em.GetComponent<EmbeddableProjectileComponent>(star);

            Assert.That(monitor.EmbedFragment(rifle, patient, TargetBodyPart.Groin), Is.True);
            projectiles.Embed(star, patient, null, projectile, TargetBodyPart.Groin);
            Assert.That(fragment.Part, Is.EqualTo(TargetBodyPart.Torso));
            Assert.That(projectile.TargetBodyPart, Is.EqualTo(TargetBodyPart.Torso));
            Assert.That(em.GetComponent<EmbedPassiveDamageComponent>(rifle).EmbeddedBodyPart, Is.EqualTo(TargetBodyPart.Torso));
            Assert.That(em.GetComponent<EmbedPassiveDamageComponent>(star).EmbeddedBodyPart, Is.EqualTo(TargetBodyPart.Torso));

            // Simulate objects embedded before this fix. The monitor must still expose both removal targets.
            fragment.Part = TargetBodyPart.Groin;
            projectile.TargetBodyPart = TargetBodyPart.Groin;
            var state = monitor.BuildState(patient, patient, BioMonitorSource.Scanner);
            Assert.That(state.Parts.Any(p => p.Part == (ushort) TargetBodyPart.Groin), Is.False);
            var torso = state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.Torso);
            Assert.That(torso.Missing, Is.False);
            Assert.That(torso.Embedded.Select(e => em.GetEntity(e.Item)), Is.EquivalentTo(new[] { rifle, star }));
        });

        await pair.Server.WaitRunTicks(tickRate * 2);
        await pair.Server.WaitAssertion(() =>
        {
            var monitor = em.System<BioMonitorSystem>();
            piercingAtRemoval = em.GetComponent<DamageableComponent>(patient).Damage.DamageDict["Piercing"].Float();
            Assert.That(piercingAtRemoval, Is.Positive);
            monitor.RemoveFragment((rifle, em.GetComponent<BulletFragmentComponent>(rifle)), null);
            em.System<SharedProjectileSystem>().RemoveEmbed(star, em.GetComponent<EmbeddableProjectileComponent>(star));
            Assert.That(em.GetComponent<EmbedPassiveDamageComponent>(rifle).Embedded, Is.Null);
            Assert.That(em.GetComponent<EmbedPassiveDamageComponent>(star).Embedded, Is.Null);
            Assert.That(monitor.BuildState(patient, patient, BioMonitorSource.Scanner).Parts.SelectMany(p => p.Embedded), Is.Empty);
        });

        await pair.Server.WaitRunTicks(tickRate * 7);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(patient).Damage.DamageDict["Piercing"].Float(), Is.LessThanOrEqualTo(piercingAtRemoval));
            Assert.That(em.GetComponent<BloodstreamComponent>(patient).BleedAmount, Is.Zero);
            em.DeleteEntity(rifle);
            em.DeleteEntity(star);
            em.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BulletFragmentsShowInTheRightLimbAndRemovalTimesFollowSkill()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var monitor = em.System<BioMonitorSystem>();
            var containers = em.System<SharedContainerSystem>();
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var shooter = em.SpawnTraumaPatient(map.GridCoords);

            // Aim at the left arm and make the roll certain.
            em.EnsureComponent<TargetingComponent>(shooter).Target = TargetBodyPart.LeftArm;
            var bullet = em.SpawnEntity("N14Bullet10mm", map.GridCoords);
            em.GetComponent<BulletEmbedChanceComponent>(bullet).Chance = 1f;
            var hit = new ProjectileHitEvent(new DamageSpecifier(), patient, shooter);
            em.EventBus.RaiseLocalEvent(bullet, ref hit);

            var state = monitor.BuildState(patient, patient, BioMonitorSource.PipBoy);
            var arm = state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.LeftArm);
            Assert.That(arm.Missing, Is.False);
            Assert.That(arm.Embedded, Has.Count.EqualTo(1), "The fragment should be stuck in the aimed limb.");
            var fragment = arm.Embedded[0];
            Assert.That(fragment.Prototype, Is.EqualTo("ReclamationBulletFragmentPistol"));
            Assert.That(fragment.Deep, Is.False);
            Assert.That(fragment.Seconds, Is.EqualTo(6f), "Bare hands take twice the 3 s base time.");
            // It's inside the body (hidden container), not stuck on the outside where anyone could grab it.
            var fragmentUid = em.GetEntity(fragment.Item);
            Assert.That(containers.IsEntityInContainer(fragmentUid), Is.True);
            Assert.That(em.HasComponent<EmbeddableProjectileComponent>(fragmentUid), Is.False);
            Assert.That(state.Parts.Where(p => p.Part != (ushort) TargetBodyPart.LeftArm).All(p => p.Embedded.Count == 0));

            // A losing roll leaves nothing.
            var miss = em.SpawnEntity("N14Bullet10mm", map.GridCoords);
            em.GetComponent<BulletEmbedChanceComponent>(miss).Chance = 0f;
            var missHit = new ProjectileHitEvent(new DamageSpecifier(), patient, shooter);
            em.EventBus.RaiseLocalEvent(miss, ref missHit);
            Assert.That(monitor.BuildState(patient, patient, BioMonitorSource.PipBoy).Parts.Sum(p => p.Embedded.Count), Is.EqualTo(1));

            // A deep rifle round in the chest needs a hemostat, even for a skilled medic.
            var rifle = em.SpawnEntity("ReclamationBulletFragmentRifle", map.GridCoords);
            Assert.That(monitor.EmbedFragment(rifle, patient, TargetBodyPart.Torso, shooter), Is.True);

            // Bleeding: unskilled hands (no perk, low INT) risk 50% heavy bleeding.
            Assert.That(monitor.BleedRisk(shooter, patient), Is.EqualTo((0.5f, 4f)));

            // Field Medic perk = skilled: shallow fragments come out at tool speed.
            Assert.That(monitor.IsSkilled(patient), Is.False);
            em.System<TraitSystem>().AddTrait(patient, prototypes.Index<TraitPrototype>("ReclamationFieldMedic"));
            Assert.That(monitor.IsSkilled(patient), Is.True);

            // Skilled medic: 25% normal bleed on themselves, none on someone else.
            Assert.That(monitor.BleedRisk(patient, patient), Is.EqualTo((0.25f, 2f)));
            Assert.That(monitor.BleedRisk(patient, shooter), Is.EqualTo((0f, 2f)));

            state = monitor.BuildState(patient, patient, BioMonitorSource.Intelligence);
            Assert.That(state.ViewerSkilled, Is.True);
            Assert.That(state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.LeftArm).Embedded[0].BleedRisk, Is.EqualTo(0.25f));
            Assert.That(state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.LeftArm).Embedded[0].Seconds, Is.EqualTo(3f));
            var chest = state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.Torso).Embedded.Single();
            Assert.That(chest.Deep, Is.True);
            Assert.That(chest.NeedsTool, Is.True, "Skill doesn't replace a hemostat for deep rounds.");

            // Holding a hemostat clears that.
            var hemostat = em.SpawnEntity("Hemostat", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(patient, hemostat), Is.True);
            state = monitor.BuildState(patient, patient, BioMonitorSource.Intelligence);
            chest = state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.Torso).Embedded.Single();
            Assert.That(chest.NeedsTool, Is.False);
            Assert.That(chest.Seconds, Is.EqualTo(4f));

            // Pulling one out removes it from the list.
            var item = em.GetEntity(chest.Item);
            monitor.RemoveFragment((item, em.GetComponent<BulletFragmentComponent>(item)), patient);
            Assert.That(containers.TryGetContainingContainer(item, out var holder) && holder.ID == BioMonitorSystem.FragmentContainer,
                Is.False, "Pulled-out fragments come out of the body.");
            Assert.That(em.System<SharedHandsSystem>().IsHolding(patient, item), Is.True, "They land in the remover's hand.");
            state = monitor.BuildState(patient, patient, BioMonitorSource.Intelligence);
            Assert.That(state.Parts.Single(p => p.Part == (ushort) TargetBodyPart.Torso).Embedded, Is.Empty);

            // Explosions leave shrapnel (50% per roll, up to 3 rolls per blast): ten big blasts all but guarantee some.
            var before = monitor.BuildState(patient, patient, BioMonitorSource.PipBoy).Parts.Sum(p => p.Embedded.Count);
            for (var i = 0; i < 10; i++)
            {
                var big = new DamageSpecifier(prototypes.Index<DamageTypePrototype>("Blunt"), 80);
                var blast = new BeforeExplodeEvent(big, "Default", new List<EntityUid>());
                em.EventBus.RaiseLocalEvent(patient, ref blast);
            }
            state = monitor.BuildState(patient, patient, BioMonitorSource.PipBoy);
            Assert.That(state.Parts.SelectMany(p => p.Embedded).Count(e => e.Prototype == "ReclamationShrapnelFragment"),
                Is.GreaterThan(0), "Blasts should leave shrapnel.");
            Assert.That(state.Parts.Sum(p => p.Embedded.Count), Is.GreaterThan(before));

            // Fire bombs don't.
            var fireCount = state.Parts.Sum(p => p.Embedded.Count);
            for (var i = 0; i < 10; i++)
            {
                var fire = new BeforeExplodeEvent(new DamageSpecifier(prototypes.Index<DamageTypePrototype>("Heat"), 80), "FireBomb", new List<EntityUid>());
                em.EventBus.RaiseLocalEvent(patient, ref fire);
            }
            Assert.That(monitor.BuildState(patient, patient, BioMonitorSource.PipBoy).Parts.Sum(p => p.Embedded.Count), Is.EqualTo(fireCount));

            // Vitals are filled in for a living human.
            Assert.That(state.Dead, Is.False);
            Assert.That(state.Pulse, Is.GreaterThan(0));
            Assert.That(state.Blood, Is.GreaterThan(90f));

            em.DeleteEntity(patient);
            em.DeleteEntity(shooter);
        });
        await pair.CleanReturnAsync();
    }
}
