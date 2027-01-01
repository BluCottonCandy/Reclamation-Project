using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Misfits.Scavenging;
using Content.Shared._Misfits.Surgery.Contamination;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Burial.Components;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Prying.Components;
using Content.Shared.Standing;
using Content.Shared.Tools.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project (user, 2026-12-25): the scan blocker, advanced augments that only the auto-doc can fit and only the
/// Institute can read, the "Stop the bleeding" button, the quick bleeding surgery and the better advanced tool arm.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class ScanBlockerAndBleedingTest
{
    [Test]
    public async Task ScanBlockerHidesAugmentsFromEveryoneElse()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            var implants = em.System<SharedSubdermalImplantSystem>();
            var doctor = em.SpawnTraumaPatient(map.GridCoords);
            var staffer = em.SpawnTraumaPatient(map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(staffer, "Institute");
            var target = em.SpawnTraumaPatient(map.GridCoords);
            implants.AddImplant(target, "RPAugCyberHeart");
            const BioMonitorSource scanner = BioMonitorSource.Scanner;

            bool HeartShows(EntityUid viewer, BioMonitorSource source) =>
                bio.BuildState(viewer, target, source).Organs.Single(o => o.Key == "heart").Cyber;

            Assert.That(bio.ScanBlocked(doctor, target, scanner), Is.False, "nothing blocks it yet");
            Assert.That(HeartShows(doctor, scanner), "a cyber heart shows on the organ scan");

            var blocker = implants.AddImplant(target, "RPAugScanBlockerAdv")!.Value;
            Assert.That(em.GetComponent<CyberAugmentComponent>(blocker).Slot, Is.EqualTo(CyberSlot.Stomach));
            foreach (var viewer in new[] { doctor, staffer })
            {
                var blocked = bio.ScanAugments(viewer, target, scanner);
                Assert.That(blocked.Blocked);
                Assert.That(blocked.Augments, Is.Empty, "the blocked scan still sends the augments");
                Assert.That(blocked.Used, Is.Zero);
                Assert.That(HeartShows(viewer, scanner), Is.False, "the organ scan gives the cyber heart away");
            }

            // Out cold: still blocked.
            em.System<MobStateSystem>().ChangeMobState(target, MobState.Critical);
            Assert.That(bio.ScanAugments(doctor, target, scanner).Blocked);

            // The wearer, admins and the machine they lie in still see everything.
            Assert.That(bio.ScanAugments(target, target, scanner).Augments, Has.Count.EqualTo(2));
            Assert.That(HeartShows(target, scanner));
            Assert.That(bio.ScanAugments(doctor, target, BioMonitorSource.Admin).Augments, Has.Count.EqualTo(2));
            Assert.That(HeartShows(doctor, BioMonitorSource.Admin));
            Assert.That(bio.BuildAugmentScreen(target).Augments, Has.Count.EqualTo(2), "the chamber can't see them");

            // The button.
            Assert.That(em.GetComponent<CyberActionsComponent>(blocker).Actions.Select(a => a.Id), Does.Contain("RPActionAugScanBlockerToggle"));
            em.EventBus.RaiseLocalEvent(blocker, new CyberScanBlockerToggleEvent { Performer = target });
            Assert.That(bio.ScanAugments(doctor, target, scanner).Blocked, Is.False, "switched off it still blocks");
            Assert.That(HeartShows(doctor, scanner));
            em.EventBus.RaiseLocalEvent(blocker, new CyberScanBlockerToggleEvent { Performer = target });
            Assert.That(bio.ScanAugments(doctor, target, scanner).Blocked, "switched on again it doesn't block");

            // Shut down by the Director it stops working.
            em.System<CyberwareSystem>().SetShutDown(blocker, true);
            Assert.That(bio.ScanAugments(doctor, target, scanner).Blocked, Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OutsidersReadAdvancedAugmentsAsUnknown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            var implants = em.System<SharedSubdermalImplantSystem>();
            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            var staffer = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(staffer, "Institute");
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            implants.AddImplant(target, "RPAugCyberHeart");
            implants.AddImplant(target, "RPAugBrainLink");

            foreach (var viewer in new[] { outsider, target })
            {
                var state = bio.BuildAugmentScreen(target, viewer);
                var advanced = state.Augments.Single(a => a.Advanced);
                Assert.That(advanced.Name, Is.EqualTo("???"));
                Assert.That(advanced.Prototype, Is.Empty, "the picture gives it away");
                Assert.That(advanced.Description, Does.Contain("beyond your comprehension"));
                Assert.That(state.BrainLinkOnline, Is.False);
                Assert.That(state.Augments.Single(a => !a.Advanced).Name, Is.EqualTo("cyber heart"));
            }

            var known = bio.BuildAugmentScreen(target, staffer);
            Assert.That(known.Augments.Select(a => a.Name), Does.Contain("advanced brain link"));
            Assert.That(known.BrainLinkOnline);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyTheAutoDocFitsAdvancedAugments()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();

        EntityUid patient = default, loaded = default;
        await pair.Server.WaitAssertion(() =>
        {
            var cyber = em.System<CyberwareSystem>();
            var implanters = em.System<SharedImplanterSystem>();
            var staffer = em.SpawnEntity("MobGen3Synth", map.GridCoords);

            // By hand, even by the Institute: no advanced one goes in, every normal one still does.
            foreach (var proto in protos.EnumeratePrototypes<EntityPrototype>().Where(p => !p.Abstract && p.ID.StartsWith("RPAug") && p.ID.EndsWith("Implanter")))
            {
                var body = em.SpawnEntity("MobHuman", map.GridCoords);
                var implanter = em.SpawnEntity(proto.ID, map.GridCoords);
                var comp = em.GetComponent<ImplanterComponent>(implanter);
                var tier = em.GetComponent<CyberAugmentComponent>(comp.ImplanterSlot.ContainerSlot!.ContainedEntity!.Value).Tier;
                implanters.Implant(staffer, body, implanter, comp);
                Assert.That(cyber.GetAugments(body).Count(), Is.EqualTo(tier == CyberTier.Advanced ? 0 : 1), proto.ID);
                em.DeleteEntity(body);
                em.DeleteEntity(implanter);
            }

            // The other rules count by hand too: no robots or super mutants, and no overfull slots.
            var full = em.SpawnEntity("MobHuman", map.GridCoords);
            for (var i = 0; i < 3; i++)
            {
                var implanter = em.SpawnEntity("RPAugPainEditorImplanter", map.GridCoords);
                implanters.Implant(staffer, full, implanter, em.GetComponent<ImplanterComponent>(implanter));
            }
            Assert.That(cyber.GetAugments(full).Count(), Is.EqualTo(CyberwareSystem.HardLimit(CyberSlot.Brain)));

            // The chamber: loose and loaded ones both go in.
            var chamber = em.SpawnEntity("RPAugmentChamber", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(chamber);
            patient = em.SpawnEntity("MobGen3Synth", map.GridCoords.Offset(new Vector2(-1, 0)));
            Assert.That(em.System<Content.Shared.Buckle.SharedBuckleSystem>().TryBuckle(patient, patient, chamber, popup: false));
            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            Assert.That(storage.Insert(chamber, em.SpawnEntity("RPAugScanBlockerAdv", map.GridCoords), out _, playSound: false));
            loaded = em.SpawnEntity("RPAugSpeedLegsAdvImplanter", map.GridCoords);
            Assert.That(storage.Insert(chamber, loaded, out _, playSound: false));
            var machine = em.GetComponent<CyberAugmentChamberComponent>(chamber);
            em.RemoveComponent<Content.Shared.Access.Components.AccessReaderComponent>(chamber);
            em.System<CyberAugmentChamberSystem>().TryStart((chamber, machine), patient, null);
            Assert.That(machine.Working);
        });

        await pair.RunSeconds(12);
        await pair.Server.WaitAssertion(() =>
            Assert.That(em.System<CyberwareSystem>().GetAugments(patient).Select(a => em.GetComponent<MetaDataComponent>(a.Uid).EntityPrototype!.ID),
                Is.EquivalentTo(new[] { "RPAugScanBlockerAdv", "RPAugSpeedLegsAdv" })));

        await pair.CleanReturnAsync();
    }

    /// <summary>The button on someone else, with a hemostat or gauze that is still inside a bag.</summary>
    [TestCase("Hemostat", false)]
    [TestCase("Gauze", true)]
    public async Task StopTheBleedingButtonWorksOnOthers(string tool, bool packed)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid medic = default, patient = default;
        float seconds = 0f;

        await pair.Server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            var trauma = em.System<TraumaSystem>();
            for (var x = -1; x <= 2; x++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, 0)), map.Tile.Tile);
            medic = em.SpawnTraumaPatient(map.GridCoords);
            patient = em.SpawnTraumaPatient(map.GridCoords.Offset(new Vector2(1, 0)));

            Assert.That(bio.TryStopBleed(medic, patient), Is.False, "nothing is bleeding");
            trauma.AddInternalBleeding(patient, 2f);
            Assert.That(bio.TryStopBleed(medic, patient), Is.False, "with empty hands");

            var bag = em.SpawnEntity("ClothingBackpack", map.GridCoords);
            Assert.That(em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>().Insert(bag, em.SpawnEntity(tool, map.GridCoords), out _, playSound: false));
            Assert.That(em.System<InventorySystem>().TryEquip(medic, bag, "back", force: true));

            Assert.That(bio.TryStopBleed(medic, patient), $"{tool} in a bag");
            seconds = (float) em.GetComponent<DoAfterComponent>(medic).DoAfters.Values.Single().Args.Delay.TotalSeconds;
            Assert.That(seconds, Is.EqualTo(BioMonitorSystem.StopBleedSeconds).Within(0.01f));
            em.EnsureComponent<SelfMedicComponent>(medic);
            Assert.That(bio.StopBleedTime(medic, patient), Is.LessThan(seconds), "a Field Medic isn't faster");
        });

        await pair.RunSeconds(seconds + 1f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<TraumaSystem>().HasInternalBleeding(patient), Is.False, "still bleeding");
            Assert.That(em.HasComponent<PackedWoundComponent>(patient), Is.EqualTo(packed));
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The real button in the real window, on yourself with a hemostat, while blood loss keeps hurting you.</summary>
    [Test]
    public async Task StopTheBleedingButtonWorksOnYourself()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid person = default;

        await pair.Server.WaitAssertion(() =>
        {
            person = em.SpawnTraumaPatient(map.GridCoords);
            em.System<TraumaSystem>().AddInternalBleeding(person, 1f);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(person, em.SpawnEntity("HandheldHealthAnalyzer", map.GridCoords)));
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(person, em.SpawnEntity("Hemostat", map.GridCoords)));
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, person);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitPost(() => em.System<BioMonitorSystem>().Open(person, person, BioMonitorSource.Scanner));
        await pair.RunTicksSync(10);

        Button Button(string text)
        {
            var window = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<BioMonitorWindow>().Single();
            return Find(window).SingleOrDefault(b => b.Text == Loc.GetString(text) && b.Visible);
        }

        await pair.Client.WaitAssertion(() =>
        {
            var button = Button("bio-monitor-fix-do-internal"); // in the HEAL YOURSELF list
            Assert.That(button, Is.Not.Null, "the button doesn't show");
            Press(button);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitPost(() => em.System<Content.Shared.Damage.DamageableSystem>().TryChangeDamage(person,
            new Content.Shared.Damage.DamageSpecifier { DamageDict = { ["Bloodloss"] = 2 } }, true));
        await pair.RunSeconds(BioMonitorSystem.StopBleedSeconds * 2f + 1.5f);

        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<TraumaSystem>().HasInternalBleeding(person), Is.False);
            Assert.That(em.HasComponent<PackedWoundComponent>(person), Is.False);
        });
        await pair.Client.WaitAssertion(() => Assert.That(Button("bio-monitor-fix-do-internal"), Is.Null, "the button stays after the bleeding stopped"));

        await pair.CleanReturnAsync();
    }

    private static IEnumerable<Button> Find(Control control)
    {
        if (control is Button button)
            yield return button;
        foreach (var child in control.Children)
        foreach (var found in Find(child))
            yield return found;
    }

    private static void Press(Button button)
    {
        var press = typeof(BaseButton).GetField("OnPressed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        ((Action<BaseButton.ButtonEventArgs>) press!.GetValue(button)!).Invoke(null!);
    }

    /// <summary>One quick step on uncut skin. The advanced tool arm does it faster and stays spotless, the ordinary one doesn't.</summary>
    [TestCase("Hemostat", 1f, true)]
    [TestCase("RPAugItemToolSurgery", 2f, true)]
    [TestCase("RPAugItemToolSurgeryAdv", 3f, false)]
    public async Task BleedingSurgeryIsOneQuickStep(string tool, float speed, bool dirties)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid patient = default, surgeon = default, torso = default, item = default, gloves = default;
        var seconds = 0f;
        const string surgery = "ReclamationSurgeryRepairInternalBleeding";

        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -1; x <= 2; x++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, 0)), map.Tile.Tile);
            patient = em.SpawnTraumaPatient(map.GridCoords);
            surgeon = em.SpawnTraumaPatient(map.GridCoords.Offset(new Vector2(1, 0)));
            torso = em.System<SharedBodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Torso).Single().Id;
            em.System<TraumaSystem>().AddInternalBleeding(patient, 2f);
            em.EnsureComponent<PackedWoundComponent>(patient);
            em.System<StandingStateSystem>().Down(patient, playSound: false, dropHeldItems: false);
            gloves = em.SpawnEntity("ClothingHandsGlovesLatex", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(surgeon, gloves, "gloves", force: true));
            item = em.SpawnEntity(tool, map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(surgeon, item));

            Assert.That(em.System<SharedSurgerySystem>().TryDoSurgeryStep(patient, torso, surgeon, surgery, "ReclamationSurgeryStepRepairInternalBleeding"),
                "it needs an incision first");
            seconds = (float) em.GetComponent<DoAfterComponent>(surgeon).DoAfters.Values.Single().Args.Delay.TotalSeconds;
            Assert.That(seconds, Is.LessThanOrEqualTo(4f / speed + 0.01f), "too slow");
        });

        await pair.RunSeconds(seconds + 1f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<TraumaSystem>().HasInternalBleeding(patient), Is.False);
            Assert.That(em.HasComponent<PackedWoundComponent>(patient), Is.False, "the gauze is still in");

            // Whether this very step soils things is up to the step, so use one that certainly does.
            var step = em.SpawnEntity("SurgeryStepOpenIncisionScalpel", map.GridCoords);
            var ev = new SurgeryDirtinessEvent(surgeon, torso, new List<EntityUid> { item }, step);
            em.EventBus.RaiseLocalEvent(patient, ref ev);
            var clean = em.System<SurgeryCleanSystem>();
            foreach (var thing in new[] { item, gloves })
                Assert.That(clean.RequiresCleaning(thing), Is.EqualTo(dirties), em.ToPrettyString(thing).ToString());
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryAdvancedToolSetIsFaster()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var (basic, adv) = (Spawn("RPAugItemToolSurgery"), Spawn("RPAugItemToolSurgeryAdv"));
            var tools = 0;
            foreach (var comp in em.GetComponents<ISurgeryToolComponent>(basic))
            {
                var better = em.GetComponents<ISurgeryToolComponent>(adv).Single(c => c.GetType() == comp.GetType());
                Assert.That(better.Speed, Is.GreaterThan(comp.Speed), comp.ToolName);
                tools++;
            }
            Assert.That(tools, Is.GreaterThanOrEqualTo(10));

            (basic, adv) = (Spawn("RPAugItemToolEngineering"), Spawn("RPAugItemToolEngineeringAdv"));
            Assert.That(em.GetComponent<ToolComponent>(adv).SpeedModifier, Is.GreaterThan(em.GetComponent<ToolComponent>(basic).SpeedModifier));
            Assert.That(em.GetComponent<PryingComponent>(adv).SpeedModifier, Is.GreaterThan(em.GetComponent<PryingComponent>(basic).SpeedModifier));

            foreach (var set in new[] { "RPAugItemToolFarming", "RPAugItemToolScavenging" })
            {
                (basic, adv) = (Spawn(set), Spawn(set + "Adv"));
                Assert.That(em.GetComponent<ShovelComponent>(adv).SpeedModifier, Is.GreaterThan(em.GetComponent<ShovelComponent>(basic).SpeedModifier), set);
            }

            // Searching a junk pile.
            float Search(EntityUid tool)
            {
                var person = em.SpawnEntity("MobHuman", map.GridCoords);
                var pile = Spawn("MobHuman");
                em.EnsureComponent<JunkPileSearchableComponent>(pile);
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(person, tool));
                em.EventBus.RaiseLocalEvent(pile, new InteractUsingEvent(person, tool, pile, map.GridCoords));
                return (float) em.GetComponent<DoAfterComponent>(person).DoAfters.Values.Single().Args.Delay.TotalSeconds;
            }

            Assert.That(Search(adv), Is.EqualTo(Search(basic) / 2f).Within(0.01f));
        });

        await pair.CleanReturnAsync();
    }
}
