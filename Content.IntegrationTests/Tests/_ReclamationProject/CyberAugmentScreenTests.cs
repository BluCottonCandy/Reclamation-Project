using Robust.Shared.Containers;
using System.Linq;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared.Bed.Sleep;
using Content.Shared.Implants;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Storage.Components;
using Content.Shared.Interaction;
using Content.Shared.Weapons.Ranged.Components;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Robust.Client.UserInterface;
using Robust.Server.Player;
using Robust.Shared.Localization;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the one arm rifle (.308 / .50 / 40mm), the augment screen data and
/// the bio-monitor button for admin-spawned bodies.
/// </summary>
[TestFixture]
public sealed class CyberAugmentScreenTests
{
    private static int Loaded(IEntityManager em, EntityUid gun) =>
        em.GetComponent<BallisticAmmoProviderComponent>(gun).Container.ContainedEntities.Count;

    [Test]
    public async Task ArmRifleIsOneGunThatTakesAnyRound()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            // The old split versions are gone; only one arm gun implanter is left.
            Assert.That(protos.HasIndex<EntityPrototype>("RPAugArmRifle308"), Is.False);
            Assert.That(protos.HasIndex<EntityPrototype>("RPAugArmRifle50"), Is.False);
            Assert.That(protos.HasIndex<EntityPrototype>("RPAugArmLauncher"), Is.False);
            Assert.That(protos.HasIndex<EntityPrototype>("RPAugArmRifleImplanter"));

            var user = em.SpawnEntity("MobHuman", map.GridCoords);

            void Load(EntityUid gun, string ammo)
            {
                var round = em.SpawnEntity(ammo, map.GridCoords);
                em.EventBus.RaiseLocalEvent(gun, new InteractUsingEvent(user, round, gun, map.GridCoords));
            }

            // #Reclamation Project - a 6-slot inventory of any rounds / magazines that feeds the chamber each shot.
            var rifle = em.SpawnEntity("RPAugItemArmRifle", map.GridCoords);
            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            var gunSys = em.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>();
            foreach (var ammo in new[] { "N14Cartridge308Rifle", "N14Cartridge2mmEC", "N14Magazine50AMR" })
                Assert.That(storage.Insert(rifle, em.SpawnEntity(ammo, map.GridCoords), out _, user, playSound: false), $"{ammo} goes in the inventory");
            Assert.That(storage.Insert(rifle, em.SpawnEntity("MobHuman", map.GridCoords), out _, user, playSound: false), Is.False, "only ammo goes in");
            Assert.That(em.GetComponent<Content.Shared.Weapons.Ranged.Components.GunComponent>(rifle).FireRate, Is.EqualTo(2.5f));

            var before = em.System<Content.Server._ReclamationProject.Cyberware.CyberArmRifleSystem>().StoredRounds(rifle);
            Assert.That(before, Is.GreaterThanOrEqualTo(3), "rounds in the inventory are counted (2 loose + the magazine's)");
            // three shots: each takes one round out of the inventory
            for (var i = 0; i < 3; i++)
            {
                var shot = new Content.Shared.Weapons.Ranged.Events.TakeAmmoEvent(1, new(), map.GridCoords, user);
                em.EventBus.RaiseLocalEvent(rifle, shot);
                Assert.That(shot.Ammo.Count, Is.EqualTo(1), $"shot {i + 1} fires");
            }
            Assert.That(em.System<Content.Server._ReclamationProject.Cyberware.CyberArmRifleSystem>().StoredRounds(rifle), Is.EqualTo(before - 3));

            // it has its own pop-out message
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Cyberware.CyberPopOutTextComponent>(rifle));
            var loc = server.ResolveDependency<ILocalizationManager>();
            var text = em.GetComponent<Content.Shared._ReclamationProject.Cyberware.CyberPopOutTextComponent>(rifle);
            Assert.That(loc.HasString(text.Deploy) && loc.HasString(text.Retract), "pop-out messages exist");


            // the arm laser takes any energy cell
            var laser = em.SpawnEntity("RPAugItemArmLaser", map.GridCoords);
            var laserGun = em.GetComponent<Content.Shared.Weapons.Ranged.Components.GunComponent>(laser);
            Assert.That(laserGun.FireRate, Is.EqualTo(6f));
            Assert.That(laserGun.SelectedMode, Is.EqualTo(Content.Shared.Weapons.Ranged.Components.SelectiveFire.FullAuto));
            var slots = server.ResolveDependency<IEntityManager>().System<Content.Shared.Containers.ItemSlots.ItemSlotsSystem>();
            var slot = em.GetComponent<Content.Shared.Containers.ItemSlots.ItemSlotsComponent>(laser).Slots["gun_magazine"];
            foreach (var cell in new[] { "N14MicrofusionCell", "N14FusionCore", "N14ElectronChargePack", "N14PlasmaCartridge", "PowerCellMedium" })
                Assert.That(slots.CanInsert(laser, em.SpawnEntity(cell, map.GridCoords), user, slot), $"arm laser takes {cell}");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AugmentScreenShowsSlotsAndCapacity()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var implants = em.System<SharedSubdermalImplantSystem>();
            var bio = em.System<BioMonitorSystem>();
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            implants.AddImplant(mob, "RPAugCyberHeart");
            implants.AddImplant(mob, "RPAugArmRifle");

            var state = bio.BuildAugmentScreen(mob);
            Assert.That(state.CanHaveAugments);
            Assert.That(state.Species, Is.EqualTo("Human"));
            Assert.That(state.Capacity, Is.EqualTo(6));
            Assert.That(state.Used, Is.EqualTo(em.GetComponent<CyberBodyComponent>(mob).Used));
            Assert.That(state.Augments, Has.Count.EqualTo(2));
            Assert.That(state.Augments.Any(a => a.Slot == CyberSlot.Heart && a.Prototype == "RPAugCyberHeart"));
            // "Arm" augments are put on an actual arm for the screen.
            var gun = state.Augments.Single(a => a.Prototype == "RPAugArmRifle");
            Assert.That(gun.Slot, Is.EqualTo(CyberSlot.RightArm).Or.EqualTo(CyberSlot.LeftArm));
            Assert.That(gun.Advanced);
            Assert.That(state.SecondSlots, Is.False, "a normal human without a Body Expander");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AdminSpawnedBodyGetsTheBioMonitorButton()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var players = server.ResolveDependency<IPlayerManager>();

        EntityUid mob = default;
        await server.WaitPost(() =>
        {
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.HasComponent<BioMonitorUserComponent>(mob), Is.False);
            players.SetAttachedEntity(pair.Player!, mob);
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
            Assert.That(em.HasComponent<BioMonitorUserComponent>(mob), "taking over a body gives it the bio-monitor button"));

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AugmentsButtonOpensTheAugmentScreen()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;
        var sEm = server.ResolveDependency<IEntityManager>();
        var cEm = client.ResolveDependency<IEntityManager>();
        var players = server.ResolveDependency<IPlayerManager>();

        EntityUid mob = default;
        await server.WaitPost(() =>
        {
            mob = sEm.SpawnEntity("MobHuman", map.GridCoords);
            sEm.AddComponent<SelfMedicComponent>(mob); // can look at themselves without a device
            var implants = sEm.System<SharedSubdermalImplantSystem>();
            implants.AddImplant(mob, "RPAugCyberHeart");
            implants.AddImplant(mob, "RPAugArmRifle");
            players.SetAttachedEntity(pair.Player!, mob);
        });
        await pair.RunTicksSync(10);

        // Open the bio-monitor on themselves, then press AUGMENTS (the same message the button sends).
        await server.WaitPost(() => sEm.System<BioMonitorSystem>().Open(mob, mob, BioMonitorSource.Intelligence));
        await pair.RunTicksSync(10);
        var netMob = sEm.GetNetEntity(mob);
        await client.WaitPost(() =>
            cEm.EntityNetManager!.SendSystemNetworkMessage(new CyberAugmentScreenRequest { Target = netMob }));
        await pair.RunTicksSync(15);

        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<AugmentScreenWindow>().SingleOrDefault();
            Assert.That(window, Is.Not.Null, "the augment screen opened");
            Assert.That(window!.Target, Is.Not.EqualTo(NetEntity.Invalid));
            window.Close();
        });

        // Every line of text the screen and the button use exists (no raw keys on screen).
        await client.WaitAssertion(() =>
        {
            var loc = client.ResolveDependency<ILocalizationManager>();
            var keys = new[]
            {
                "bio-monitor-augments", "augment-screen-title", "augment-screen-title-institute", "augment-screen-subject",
                "augment-screen-brain-link", "augment-screen-cant", "augment-screen-blocked", "augment-screen-beyond", "augment-screen-one-slot", "augment-screen-two-slots",
                "augment-screen-empty", "augment-screen-empty-second", "augment-screen-empty-second-locked",
                "augment-screen-adv", "augment-screen-broken", "augment-screen-offline", "augment-screen-working",
                "augment-screen-tier-adv", "augment-screen-tier-normal", "augment-screen-capacity",
                "augment-screen-capacity-parts", "augment-screen-fitted", "augment-screen-overloaded",
                "augment-screen-pick", "augment-screen-info",
            };
            foreach (var key in keys)
                Assert.That(loc.HasString(key), $"missing text {key}");
            foreach (var slot in System.Enum.GetValues<CyberSlot>())
                Assert.That(loc.HasString($"augment-slot-{slot.ToString().ToLowerInvariant()}"), $"missing slot name {slot}");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScanningSomeoneElsesAugmentsNeedsAYesUnlessUnconscious()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            var mobState = em.System<MobStateSystem>();
            var doctor = em.SpawnEntity("MobHuman", map.GridCoords);
            var awake = em.SpawnEntity("MobHuman", map.GridCoords);
            var knocked = em.SpawnEntity("MobHuman", map.GridCoords);
            var sleeper = em.SpawnEntity("MobHuman", map.GridCoords);

            Assert.That(bio.MayScanAugments(doctor, doctor), "your own augments: no question");
            Assert.That(bio.MayScanAugments(doctor, awake), Is.False, "awake: they have to say yes");

            mobState.ChangeMobState(knocked, MobState.Critical);
            Assert.That(bio.MayScanAugments(doctor, knocked), "unconscious (crit): no question");

            em.AddComponent<SleepingComponent>(sleeper);
            Assert.That(bio.MayScanAugments(doctor, sleeper), "asleep: no question");
        });

        await pair.CleanReturnAsync();
    }

    [TestCase("RPAugmentTestBoxNormal", CyberTier.Normal, 20)]
    [TestCase("RPAugmentTestBoxAdvanced", CyberTier.Advanced, 26)]
    public async Task AugmentBoxHoldsEveryAugmentOfItsTier(string boxId, CyberTier tier, int count)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var fill = protos.Index<EntityPrototype>(boxId)
                .Components["StorageFill"].Component as StorageFillComponent;
            Assert.That(fill, Is.Not.Null);
            Assert.That(fill!.Contents, Has.Count.EqualTo(count));
            // Just the augments themselves, no implanters, and every one of them is Normal tier.
            foreach (var entry in fill.Contents)
            {
                var augment = protos.Index(entry.PrototypeId!.Value);
                Assert.That(augment.Components.ContainsKey("Implanter"), Is.False, $"{entry.PrototypeId} is an implanter");
                var aug = (CyberAugmentComponent) augment.Components["CyberAugment"].Component;
                Assert.That(aug.Tier, Is.EqualTo(tier), $"{entry.PrototypeId} is {tier} tier");
                Assert.That(augment.Components.ContainsKey("Item"), $"{entry.PrototypeId} can sit in a box");
            }

            // Every Normal-tier augment is in it.
            var allNormal = protos.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.ID.StartsWith("RPAug")
                    && p.Components.TryGetValue("CyberAugment", out var a)
                    && ((CyberAugmentComponent) a.Component).Tier == tier
                    && !p.Components.ContainsKey("CyberDirectorPowers")) // Director's Muscles: not in the boxes everyone tests with
                .Select(p => p.ID).ToHashSet();
            Assert.That(fill.Contents.Select(c => c.PrototypeId!.Value.Id).ToHashSet(), Is.EquivalentTo(allNormal));

            // The box really spawns with all 24 inside.
            var box = em.SpawnEntity(boxId, map.GridCoords);
            var storage = em.GetComponent<Content.Shared.Storage.StorageComponent>(box);
            Assert.That(storage.Container.ContainedEntities, Has.Count.EqualTo(count));

            // Advanced ones say "advanced" in their name (that's what the crafting list shows), Normal ones don't.
            foreach (var id in allNormal)
            {
                var name = protos.Index<EntityPrototype>(id).Name;
                Assert.That(name.StartsWith("advanced "), Is.EqualTo(tier == CyberTier.Advanced), $"{id} is named '{name}'");
                if (protos.TryIndex<EntityPrototype>(id + "Implanter", out var imp))
                    Assert.That(imp.Name.StartsWith("advanced "), Is.EqualTo(tier == CyberTier.Advanced), $"{imp.ID} is named '{imp.Name}'");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BareAugmentIsAnItemAndInstalls()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var heart = em.SpawnEntity("RPAugCyberHeart", map.GridCoords);
            Assert.That(em.HasComponent<Content.Shared.Item.ItemComponent>(heart), "a bare augment is an item");
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var implanted = em.System<SharedSubdermalImplantSystem>();
            implanted.ForceImplant(mob, heart, em.GetComponent<Content.Shared.Implants.Components.SubdermalImplantComponent>(heart));
            var cyber = em.System<CyberwareSystem>();
            Assert.That(cyber.GetAugments(mob).Any(a => a.Uid == heart), "it went in");
            Assert.That(em.GetComponent<CyberAugmentComponent>(heart).Active, "and it works");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CraftingMakesTheAugmentAndTheEmptyInjectorLoadsIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            // Every augment recipe makes the augment itself, not an implanter.
            var allRecipes = protos.EnumeratePrototypes<Content.Shared.Research.Prototypes.LatheRecipePrototype>().ToList();
            var recipes = allRecipes
                .Where(r => r.Result is { } res && res.Id.StartsWith("RPAug") && r.Category is { } cat && cat.Id.StartsWith("RPAug")).ToList();
            Assert.That(recipes, Has.Count.GreaterThanOrEqualTo(38));
            foreach (var recipe in recipes)
            {
                var result = protos.Index(recipe.Result!.Value);
                Assert.That(result.Components.ContainsKey("Implanter"), Is.False, $"{recipe.ID} makes an implanter");
                Assert.That(result.Components.ContainsKey("CyberAugment"), $"{recipe.ID} makes an augment");
                Assert.That(result.Components.ContainsKey("Item"), $"{recipe.ID} makes something you can hold");
            }

            // #Reclamation Project - the Body Expander can't be crafted; the neural expansion can.
            Assert.That(allRecipes.Any(r => r.Result?.Id == "RPBodyExpander"), Is.False, "Body Expander isn't craftable");
            Assert.That(allRecipes.Any(r => r.Result?.Id == "RPAugNeuralExpansion"), "neural expansion is craftable");

            // Anyone can build the empty injector and the augment table at the Tinker bench.
            var bench = protos.Index("N14WorkbenchTinkerbench");
            var lathe = (Content.Shared.Lathe.LatheComponent) bench.Components["Lathe"].Component;
            Assert.That(lathe.StaticRecipes.Select(r => r.Id), Does.Contain("RPAugInjectorEmptyRecipe").And.Contain("RPAugmentTableRecipe"));

            // A crafted (bare) augment loads into an empty injector, which then fits it.
            var doctor = em.SpawnEntity("MobHuman", map.GridCoords);
            var patient = em.SpawnEntity("MobHuman", map.GridCoords);
            var injector = em.SpawnEntity("RPAugInjectorEmpty", map.GridCoords);
            var legs = em.SpawnEntity("RPAugCyberHeart", map.GridCoords);
            var slots = em.System<Content.Shared.Containers.ItemSlots.ItemSlotsSystem>();
            Assert.That(slots.TryInsert(injector, Content.Shared.Implants.Components.ImplanterComponent.ImplanterSlotId, legs, doctor), "augment loads into the injector");

            var implanter = em.GetComponent<Content.Shared.Implants.Components.ImplanterComponent>(injector);
            em.System<SharedImplanterSystem>().Implant(doctor, patient, injector, implanter);
            Assert.That(em.System<CyberwareSystem>().GetAugments(patient).Any(a => a.Uid == legs), "the injector fitted it");

            // Something that isn't an augment won't load.
            var other = em.SpawnEntity("RPAugInjectorEmpty", map.GridCoords);
            var notAnAugment = em.SpawnEntity("FoodApple", map.GridCoords);
            Assert.That(slots.TryInsert(other, Content.Shared.Implants.Components.ImplanterComponent.ImplanterSlotId, notAnAugment, doctor), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>#Reclamation Project - the craftable augment table: Cyberneticist trait, Normal augments only,
    /// right-click the patient for "Install augments", and fitting can get infected.</summary>
    [Test]
    public async Task AugmentTableNeedsTheTraitAndOnlyFitsNormalAugments()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        EntityUid table = default, patient = default, user = default, heart = default, advanced = default;
        await server.WaitAssertion(() =>
        {
            table = em.SpawnEntity("RPAugmentTable", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(table);
            patient = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(-1, 0)));
            user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(1, 0)));
            Assert.That(em.System<Content.Shared.Buckle.SharedBuckleSystem>().TryBuckle(patient, patient, table, popup: false), "patient lying on it");

            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            heart = em.SpawnEntity("RPAugCyberHeart", map.GridCoords);
            advanced = em.SpawnEntity("RPAugCyberHeartAdv", map.GridCoords);
            Assert.That(storage.Insert(table, heart, out _, playSound: false));
            Assert.That(storage.Insert(table, advanced, out _, playSound: false));

            var sys = em.System<CyberAugmentChamberSystem>();
            var comp = em.GetComponent<CyberAugmentChamberComponent>(table);
            comp.InfectionChance = 1f; // make the infection roll certain for the test

            // The window: the Normal heart can go in, the Advanced one can't.
            var state = sys.BuildState((table, comp));
            Assert.That(state.Institute, Is.False, "table window, not the Institute one");
            Assert.That(state.Items.Single(i => i.Item == em.GetNetEntity(heart)).CanInstall);
            Assert.That(state.Items.Single(i => i.Item == em.GetNetEntity(advanced)).CanInstall, Is.False, "Advanced refused");

            // No trait: nothing starts.
            sys.TryStart((table, comp), user, heart);
            Assert.That(comp.Working, Is.False, "needs the Cyberneticist trait");

            // The patient can't work it on themselves, even with the trait.
            em.AddComponent<CyberneticistComponent>(patient);
            sys.TryStart((table, comp), patient, heart);
            Assert.That(comp.Working, Is.False, "can't operate on yourself");

            // Right-clicking the patient offers "Install augments".
            em.AddComponent<CyberneticistComponent>(user);
            var verbs = em.System<Content.Shared.Verbs.SharedVerbSystem>().GetLocalVerbs(patient, user, typeof(Content.Shared.Verbs.AlternativeVerb));
            Assert.That(verbs.Select(v => v.Text), Does.Contain(Loc.GetString("cyber-chamber-verb-install")));

            sys.TryStart((table, comp), user, heart);
            Assert.That(comp.Working, "with the trait it starts");
        });

        await pair.RunSeconds(12);

        await server.WaitAssertion(() =>
        {
            var fitted = em.System<CyberwareSystem>().GetAugments(patient).Select(a => a.Uid).ToList();
            Assert.That(fitted, Does.Contain(heart), "Normal heart fitted");
            Assert.That(fitted, Does.Not.Contain(advanced));
            Assert.That(em.HasComponent<CyberInfectionComponent>(patient), "the table isn't perfectly clean");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Only the Institute makes plasteel. Wasteland (Normal) augment recipes use steel instead.</summary>
    [Test]
    public async Task OnlyTheInstituteUsesAndMakesPlasteel()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var wasteland = new[] { "RPAugTinker", "RPAugArmor", "RPAugWeapon" };
            foreach (var recipe in protos.EnumeratePrototypes<Content.Shared.Research.Prototypes.LatheRecipePrototype>())
            {
                if (recipe.Category is { } cat && wasteland.Contains(cat.Id))
                    Assert.That(recipe.Materials.Keys.Select(k => k.Id), Does.Not.Contain("Plasteel"), $"{recipe.ID} needs plasteel");
            }

            var plasteel = protos.Index<Content.Shared.Research.Prototypes.LatheRecipePrototype>("RPInstitutePlasteel10Recipe");
            Assert.That(plasteel.Category?.Id, Is.EqualTo("RPAugInstitute"));
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The Augment chamber lets you pick which augment to install; only that one goes in.</summary>
    [Test]
    public async Task ChamberInstallsOnlyThePickedAugment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        EntityUid chamber = default, patient = default, user = default, heart = default, eyes = default;
        await server.WaitAssertion(() =>
        {
            chamber = em.SpawnEntity("RPAugmentChamber", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(chamber);
            em.RemoveComponent<Content.Shared.Access.Components.AccessReaderComponent>(chamber); // test user has no Institute ID
            patient = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(-1, 0))); // beside it; buckling moves them in
            user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(1, 0))); // next to the chamber, not on it
            Assert.That(em.System<Content.Shared.Buckle.SharedBuckleSystem>().TryBuckle(patient, patient, chamber, popup: false), "patient strapped in");

            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            heart = em.SpawnEntity("RPAugCyberHeart", map.GridCoords);
            eyes = em.SpawnEntity("RPAugCyberEyes", map.GridCoords);
            Assert.That(storage.Insert(chamber, heart, out _, playSound: false));
            Assert.That(storage.Insert(chamber, eyes, out _, playSound: false));

            // the window shows the patient's augment screen and both augments, each installable
            var sys = em.System<Content.Server._ReclamationProject.Cyberware.CyberAugmentChamberSystem>();
            var comp = em.GetComponent<Content.Server._ReclamationProject.Cyberware.CyberAugmentChamberComponent>(chamber);
            var state = sys.BuildState((chamber, comp));
            Assert.That(state.Patient, Is.Not.Null, "patient's augment screen");
            Assert.That(state.Items.Select(i => i.Name), Is.EquivalentTo(new[]
            {
                em.GetComponent<MetaDataComponent>(heart).EntityName,
                em.GetComponent<MetaDataComponent>(eyes).EntityName,
            }));
            Assert.That(state.Items.All(i => i.CanInstall && i.Prototype != null), "both can go in, both have an icon");
            Assert.That(em.System<Robust.Server.GameObjects.UserInterfaceSystem>().HasUi(chamber, CyberChamberUiKey.Key), "chamber has the window");

            sys.TryStart((chamber, comp), user, eyes); // pick only the eyes
            Assert.That(comp.Working, "install started");
        });

        await pair.RunSeconds(12);

        await server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<Content.Server._ReclamationProject.Cyberware.CyberAugmentChamberComponent>(chamber);
            Assert.That(em.GetComponent<Content.Shared.Buckle.Components.StrapComponent>(chamber).BuckledEntities, Does.Contain(patient), "patient still strapped in");
            Assert.That(comp.Working, Is.False, "install finished");
            Assert.That(em.GetComponent<Content.Shared.Storage.StorageComponent>(chamber).Container.Contains(eyes), Is.False, "eyes left the chamber");
            Assert.That(em.HasComponent<Content.Shared.Implants.Components.ImplantedComponent>(patient), "patient has implants");
            var implants = em.GetComponent<Content.Shared.Implants.Components.ImplantedComponent>(patient).ImplantContainer.ContainedEntities;
            Assert.That(implants, Does.Contain(eyes), "picked augment installed");
            Assert.That(implants, Does.Not.Contain(heart), "the other one stays in the chamber");
            Assert.That(em.GetComponent<Content.Shared.Storage.StorageComponent>(chamber).Container.Contains(heart));
        });

        await pair.CleanReturnAsync();
    }

    // #Reclamation Project - the chamber's Remove button takes one augment out, back into its implanter, into the chamber.
    [Test]
    public async Task ChamberRemovesThePickedAugment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        EntityUid chamber = default, patient = default, user = default, heart = default, eyes = default;
        await server.WaitAssertion(() =>
        {
            chamber = em.SpawnEntity("RPAugmentChamber", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(chamber);
            em.RemoveComponent<Content.Shared.Access.Components.AccessReaderComponent>(chamber);
            patient = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(-1, 0)));
            user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(1, 0)));
            Assert.That(em.System<Content.Shared.Buckle.SharedBuckleSystem>().TryBuckle(patient, patient, chamber, popup: false), "patient strapped in");

            var implants = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            heart = implants.AddImplant(patient, "RPAugCyberHeart")!.Value;
            eyes = implants.AddImplant(patient, "RPAugCyberEyes")!.Value;

            var sys = em.System<Content.Server._ReclamationProject.Cyberware.CyberAugmentChamberSystem>();
            var comp = em.GetComponent<Content.Server._ReclamationProject.Cyberware.CyberAugmentChamberComponent>(chamber);
            var state = sys.BuildState((chamber, comp));
            Assert.That(state.Patient!.Augments.Select(a => a.Prototype), Is.EquivalentTo(new[] { "RPAugCyberHeart", "RPAugCyberEyes" }),
                "the window lists what the patient has, each with a Remove button");

            // Advanced ones need the Cyberneticist trait or the Institute, normal ones don't (user, 2026-12-26).
            var advanced = implants.AddImplant(patient, "RPAugSpeedLegsAdv")!.Value;
            sys.TryStartRemove((chamber, comp), user, advanced);
            Assert.That(comp.Working, Is.False, "anyone could take an advanced one out");
            sys.TryStartRemove((chamber, comp), user, eyes);
            Assert.That(comp.Working, "removal started");
        });

        await pair.RunSeconds(12);

        await server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<Content.Server._ReclamationProject.Cyberware.CyberAugmentChamberComponent>(chamber);
            Assert.That(comp.Working, Is.False, "removal finished");
            var fitted = em.System<CyberwareSystem>().GetAugments(patient).Select(a => a.Uid).ToList();
            Assert.That(fitted, Does.Not.Contain(eyes), "the eyes came out");
            Assert.That(fitted, Does.Contain(heart), "the heart stays in");
            var inChamber = em.GetComponent<Content.Shared.Storage.StorageComponent>(chamber).Container.ContainedEntities
                .Select(e => em.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID).ToList();
            Assert.That(inChamber, Does.Contain("RPAugCyberEyes"), "the loose augment, in the chamber");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Taking Advanced augments out: Cyberneticists and the Institute only. Normal ones: anyone (user, 2026-12-26).</summary>
    [Test]
    public async Task OnlyAdvancedAugmentsNeedTheTraitToTakeOut()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var factions = em.System<Content.Shared.NPC.Systems.NpcFactionSystem>();
            var step = em.SpawnEntity("RPSurgeryStepRemoveAugment", map.GridCoords);
            var patient = em.SpawnEntity("MobHuman", map.GridCoords);
            EntityUid Person(string faction)
            {
                var person = em.SpawnEntity("MobHuman", map.GridCoords);
                factions.ClearFactions(person);
                factions.AddFaction(person, faction);
                return person;
            }

            bool May(EntityUid user)
            {
                var ev = new Content.Shared._Shitmed.Medical.Surgery.Steps.SurgeryCanPerformStepEvent(user, patient, new(), Content.Shared.Inventory.SlotFlags.HEAD);
                em.EventBus.RaiseLocalEvent(step, ref ev);
                return ev.Invalid != Content.Shared._Shitmed.Medical.Surgery.StepInvalidReason.MissingSkills;
            }

            var implants = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            var cyber = em.System<CyberwareSystem>();
            var surgery = em.System<Content.Server._ReclamationProject.Cyberware.CyberSurgerySystem>();
            var advanced = implants.AddImplant(patient, "RPAugSpeedLegsAdv")!.Value;
            var wastelander = Person("Wastelander");
            Assert.That(May(wastelander), Is.False, "a plain wastelander can take an advanced one out");

            // With a normal one in there too, they get that one and never the advanced one.
            var heart = implants.AddImplant(patient, "RPAugCyberHeart")!.Value;
            Assert.That(May(wastelander), "a normal one needs no trait");
            Assert.That(surgery.RemoveOne(patient, wastelander), Is.EqualTo(heart), "the normal one comes out");
            Assert.That(surgery.RemoveOne(patient, wastelander), Is.Null, "the advanced one stays in");
            Assert.That(cyber.GetAugments(patient).Select(a => a.Uid), Is.EqualTo(new[] { advanced }));

            em.EnsureComponent<Content.Shared._ReclamationProject.Cyberware.CyberneticistComponent>(wastelander);
            Assert.That(May(wastelander), "a Cyberneticist can't");
            Assert.That(May(Person("Institute")), "the Institute can't");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Under 7 Intelligence without the trait: the patient is hurt and the remover can get shocked (user, 2026-12-26).</summary>
    [Test]
    public async Task UnskilledRemovalHurtsAndShocks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var special = em.System<Content.Shared._Misfits.Special.SharedSpecialSystem>();
            var stamina = em.System<Content.Shared.Damage.Systems.StaminaSystem>();
            var surgery = em.System<Content.Server._ReclamationProject.Cyberware.CyberSurgerySystem>();
            var implants = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            EntityUid Person(int intelligence)
            {
                var person = em.SpawnEntity("MobHuman", map.GridCoords);
                em.EnsureComponent<Content.Shared._Misfits.Special.Components.SpecialComponent>(person);
                Assert.That(special.TrySetBase(person, Content.Shared._Misfits.Special.SpecialStat.Intelligence, intelligence));
                return person;
            }

            float Shock(EntityUid uid) =>
                em.GetComponent<Content.Shared.Damage.DamageableComponent>(uid).Damage.DamageDict.TryGetValue("Shock", out var amount) ? amount.Float() : 0f;

            bool Screamed(EntityUid uid)
            {
                var children = em.GetComponent<TransformComponent>(uid).ChildEnumerator;
                while (children.MoveNext(out var child))
                {
                    if (!em.TryGetComponent<Robust.Shared.Audio.Components.AudioComponent>(child, out var audio))
                        continue;

                    var file = audio.FileName;
                    if (file.Contains("scream", System.StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                return false;
            }

            EntityUid Patient()
            {
                var patient = em.SpawnEntity("MobHuman", map.GridCoords);
                Assert.That(implants.AddImplant(patient, "RPAugCyberHeart"), Is.Not.Null);
                return patient;
            }

            // Skilled: 7 Intelligence, or the trait. Nothing bad ever happens.
            var cyberneticist = Person(1);
            em.EnsureComponent<Content.Shared._ReclamationProject.Cyberware.CyberneticistComponent>(cyberneticist);
            foreach (var skilled in new[] { Person(7), cyberneticist })
            {
                for (var i = 0; i < 15; i++)
                {
                    var patient = Patient();
                    Assert.That(surgery.RemoveOne(patient, skilled), Is.Not.Null);
                    Assert.That(Shock(patient), Is.Zero, "a skilled removal hurt");
                    Assert.That(Screamed(patient), Is.False, "they screamed at a skilled removal");
                    Assert.That(stamina.GetStaminaDamage(patient), Is.Zero);
                    em.DeleteEntity(patient);
                }

                Assert.That(Shock(skilled), Is.Zero, "a skilled remover was shocked");
            }

            // 6 Intelligence: it comes out, it hurts every time, and about half of them get shocked.
            var shocked = 0;
            const int tries = 40;
            for (var i = 0; i < tries; i++)
            {
                var (patient, user) = (Patient(), Person(6));
                Assert.That(surgery.RemoveOne(patient, user), Is.Not.Null, "it still comes out");
                Assert.That(Shock(patient), Is.GreaterThan(0f), "it didn't hurt");
                Assert.That(Screamed(patient), "they didn't scream");
                Assert.That(stamina.GetStaminaDamage(patient), Is.GreaterThan(0f), "they didn't feel it");
                if (Shock(user) > 0f)
                    shocked++;
                em.DeleteEntity(patient);
                em.DeleteEntity(user);
            }

            Assert.That(shocked, Is.InRange(5, 35), "shocks out of 40");

            // Under anesthesia the damage is there but they don't feel it.
            var asleep = Patient();
            em.EnsureComponent<Content.Shared._Misfits.Surgery.Anesthesia.AnesthesiaComponent>(asleep);
            surgery.RemoveOne(asleep, Person(6));
            Assert.That(Shock(asleep), Is.GreaterThan(0f));
            Assert.That(stamina.GetStaminaDamage(asleep), Is.Zero, "felt it under anesthesia");
            Assert.That(Screamed(asleep), Is.False, "screamed under anesthesia");
        });

        await pair.CleanReturnAsync();
    }
}
