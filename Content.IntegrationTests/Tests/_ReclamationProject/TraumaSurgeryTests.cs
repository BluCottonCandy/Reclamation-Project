using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Standing;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class TraumaSurgeryTests
{
    private static float SurgeryWaitSeconds(IEntityManager em, EntityUid surgeon)
    {
        var action = em.GetComponent<DoAfterComponent>(surgeon).DoAfters.Values.Single(d =>
            !d.Cancelled && !d.Completed && d.Args.Event is SurgeryDoAfterEvent);
        return (float) action.Args.Delay.TotalSeconds + 1f;
    }

    [Test]
    public async Task FailedKidneysCanBeReplacedThroughTheTorsoSurgeryMenu()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid patient = default, surgeon = default, torso = default, original = default, donor = default;
        const string removal = "ReclamationSurgeryRemoveKidneys";
        const string insertion = "ReclamationSurgeryInsertKidneys";

        List<EntProtoId> Choices()
        {
            var ui = em.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<SurgeryBuiState>(patient, SurgeryUIKey.Key, out var state), Is.True);
            return state!.Choices[em.GetNetEntity(torso)];
        }

        await pair.Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords;
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid, origin.Offset(new Vector2(x, y)), map.Tile.Tile);
            patient = em.SpawnTraumaPatient(origin);
            surgeon = em.SpawnTraumaPatient(origin.Offset(new Vector2(1, 0)));
            pair.Server.PlayerMan.SetAttachedEntity(session, surgeon);
            var body = em.System<SharedBodySystem>();
            torso = body.GetBodyChildrenOfType(patient, BodyPartType.Torso).Single().Id;
            original = body.GetBodyOrgans(patient).Single(o => o.Component.SlotId == "kidneys").Id;
            var trauma = em.System<TraumaSystem>();
            trauma.SetOrganDamage(original, 100);
            trauma.Repair(patient, torso, TraumaKind.LimbDamage, surgical: true);
            Assert.That(trauma.GetFailedFilterCount(patient), Is.EqualTo(1), "Repair tissue leaves kidney failure in place.");
            var report = em.System<BioMonitorSystem>().BuildState(surgeon, patient, BioMonitorSource.Scanner);
            Assert.That(report.OrganFindings.Single(), Does.Contain(Loc.GetString("trauma-organ-disabled")));
            em.System<StandingStateSystem>().Down(patient, playSound: false, dropHeldItems: false);
            var scalpel = em.SpawnEntity("Scalpel", origin);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(surgeon, scalpel), Is.True);
            var operate = em.System<SharedVerbSystem>().GetLocalVerbs(patient, surgeon, typeof(UtilityVerb))
                .Single(v => v.Text == Loc.GetString("surgery-verb-text"));
            operate.Act!();
            Assert.That(Choices(), Does.Contain((EntProtoId) "ReclamationSurgeryRepairKidneys"));
            Assert.That(Choices(), Does.Contain((EntProtoId) removal));
            Assert.That(Choices(), Does.Not.Contain((EntProtoId) insertion));
        });

        async Task Perform(string surgery, string step, string tool)
        {
            var seconds = 0f;
            await pair.Server.WaitAssertion(() =>
            {
                var hands = em.System<SharedHandsSystem>();
                foreach (var item in hands.EnumerateHeld(surgeon).ToArray())
                    hands.TryDrop(surgeon, item);
                var instrument = em.SpawnEntity(tool, map.GridCoords);
                if (tool == "OrganHumanKidneys")
                    donor = instrument;
                Assert.That(hands.TryPickupAnyHand(surgeon, instrument), Is.True);
                Assert.That(em.System<SharedSurgerySystem>().TryDoSurgeryStep(patient, torso, surgeon, surgery, step),
                    Is.True, step);
                seconds = SurgeryWaitSeconds(em, surgeon);
            });
            await pair.RunSeconds(seconds);
        }

        await Perform("SurgeryOpenIncision", "SurgeryStepOpenIncisionScalpel", "Scalpel");
        await Perform("SurgeryOpenIncision", "SurgeryStepRetractSkin", "Retractor");
        await Perform("SurgeryOpenIncision", "SurgeryStepClampBleeders", "Hemostat");
        await Perform(removal, "SurgeryStepClampInternalBleeders", "Hemostat");
        await Perform(removal, "SurgeryStepRemoveOrgan", "Hemostat");
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Choices(), Does.Contain((EntProtoId) insertion));
            Assert.That(Choices(), Does.Not.Contain((EntProtoId) removal));
            Assert.That(em.System<SharedBodySystem>().GetBodyOrgans(patient).Any(o => o.Id == original), Is.False);
        });
        await Perform(insertion, "ReclamationSurgeryStepInsertKidneys", "OrganHumanKidneys");
        await Perform(insertion, "SurgeryStepSealOrganWound", "Cautery");
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<SharedBodySystem>().GetBodyOrgans(patient).Single(o => o.Component.SlotId == "kidneys").Id,
                Is.EqualTo(donor));
            Assert.That(Choices(), Does.Not.Contain((EntProtoId) insertion));
            Assert.That(em.System<TraumaSystem>().GetFailedFilterCount(patient), Is.Zero);
            var findings = em.System<BioMonitorSystem>().BuildState(surgeon, patient, BioMonitorSource.Scanner).OrganFindings;
            Assert.That(findings, Has.None.Contains("kidney").IgnoreCase);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(TraumaKind.LimbDamage, BodyPartType.Arm)]
    [TestCase(TraumaKind.LimbDamage, BodyPartType.Head)]
    [TestCase(TraumaKind.Fracture, BodyPartType.Arm)]
    [TestCase(TraumaKind.InternalBleeding, BodyPartType.Torso)]
    [TestCase(TraumaKind.Lungs, BodyPartType.Torso)]
    [TestCase(TraumaKind.Heart, BodyPartType.Torso)]
    [TestCase(TraumaKind.Liver, BodyPartType.Torso)]
    [TestCase(TraumaKind.Kidneys, BodyPartType.Torso)]
    [TestCase(TraumaKind.Eyes, BodyPartType.Head)]
    [TestCase(TraumaKind.Stomach, BodyPartType.Torso)]
    public async Task InjuryCanBeRepairedThroughRealToolDoAfters(TraumaKind kind, BodyPartType partType)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid patient = default, doctor = default, part = default;
        var tools = new List<EntityUid>();
        var origin = map.GridCoords.Offset(new Vector2(.5f, .5f));
        var toolIds = new Dictionary<string, string>
        {
            ["Scalpel"] = "Scalpel", ["Retractor"] = "Retractor", ["Hemostat"] = "Hemostat",
            ["Cautery"] = "Cautery", ["BoneSetter"] = "Bonesetter", ["BoneGel"] = "BoneGel", ["BoneSaw"] = "Saw",
        };
        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid, origin.Offset(new Vector2(x, y)), map.Tile.Tile);
            patient = em.SpawnTraumaPatient(origin);
            doctor = em.SpawnTraumaPatient(origin.Offset(new Vector2(1.3f, 0)));
            var body = em.System<SharedBodySystem>();
            part = body.GetBodyChildrenOfType(patient, partType).First().Id;
            var trauma = em.System<TraumaSystem>();
            if (kind == TraumaKind.LimbDamage)
            {
                var partName = em.GetComponent<MetaDataComponent>(part).EntityName;
                Assert.That(trauma.GetReport(patient), Does.Not.Contain(partName),
                    "Healthy parts should not clutter the injury scan.");
                em.System<DamageableSystem>().SetAllDamage(part, em.GetComponent<DamageableComponent>(part), 3);
                Assert.That(em.GetComponent<BodyPartComponent>(part).Enabled, Is.True,
                    "Early tissue repair must be available before limb failure.");
                if (partType == BodyPartType.Arm)
                    Assert.That(trauma.GetReport(patient), Does.Contain(partName));
            }
            else if (kind == TraumaKind.Fracture) trauma.Fracture(part);
            else if (kind == TraumaKind.InternalBleeding) trauma.AddInternalBleeding(patient, .5f);
            else
            {
                foreach (var (organ, _) in body.GetPartOrgans(part))
                {
                    if (!em.TryGetComponent<TraumaOrganComponent>(organ, out var injury))
                        continue;
                    if (injury.Kind == kind)
                        trauma.SetOrganDamage(organ, kind == TraumaKind.Kidneys ? 100 : 50);
                    else if (kind == TraumaKind.Kidneys && injury.Kind == TraumaKind.Liver)
                        trauma.SetOrganDamage(organ, 35);
                }
            }
            em.System<StandingStateSystem>().Down(patient, playSound: false, dropHeldItems: false);
            Assert.That(em.System<TraumaSurgerySystem>().NeedsRepair(patient, part, kind), Is.True);
        });
        var steps = 0;
        var complete = false;
        while (!complete && steps++ < 12)
        {
            EntityUid step = default;
            EntProtoId surgeryId = default;
            EntProtoId stepId = default;
            var seconds = 0f;
            await pair.Server.WaitAssertion(() =>
            {
                var surgery = em.System<SharedSurgerySystem>();
                var procedure = surgery.GetSingleton("ReclamationSurgeryRepair" + kind)!.Value;
                var next = surgery.GetNextStep(patient, part, procedure);
                Assert.That(next, Is.Not.Null);
                surgeryId = em.GetComponent<MetaDataComponent>(next!.Value.Surgery).EntityPrototype!.ID;
                stepId = next.Value.Surgery.Comp.Steps[next.Value.Step];
                step = surgery.GetSingleton(stepId)!.Value;
                var component = em.GetComponent<SurgeryStepComponent>(step);
                var hands = em.System<SharedHandsSystem>();
                foreach (var held in hands.EnumerateHeld(doctor).ToArray()) hands.TryDrop(doctor, held);
                if (stepId == "ReclamationSurgeryStepRepairFracture")
                {
                    var mender = em.SpawnEntity("N14Wrench", origin);
                    tools.Add(mender);
                    Assert.That(hands.TryPickupAnyHand(doctor, mender), Is.True);
                }
                else if (component.Tool != null)
                    foreach (var registry in component.Tool.Values)
                    {
                        var typeName = registry.Component.GetType().Name.Replace("Component", "");
                        var tool = em.SpawnEntity(toolIds[typeName], origin);
                        tools.Add(tool);
                        Assert.That(hands.TryPickupAnyHand(doctor, tool), Is.True);
                    }
                Assert.That(hands.EnumerateHeld(doctor).Count(), Is.EqualTo(1),
                    "Every surgical step must be usable with one tool in one hand.");
                Assert.That(surgery.TryDoSurgeryStep(patient, part, doctor, surgeryId, stepId), Is.True,
                    $"Cannot start {surgeryId}/{stepId} with its required tools.");
                seconds = SurgeryWaitSeconds(em, doctor);
            });
            await pair.RunSeconds(seconds);
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.System<SharedSurgerySystem>().IsStepComplete(patient, part, stepId,
                    em.System<SharedSurgerySystem>().GetSingleton(surgeryId)!.Value), Is.True, $"Step {stepId} did not finish.");
                complete = !em.System<TraumaSurgerySystem>().NeedsRepair(patient, part, kind);
            });
        }
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(complete, Is.True);
            if (kind == TraumaKind.Kidneys)
            {
                Assert.That(em.System<TraumaSystem>().GetFailedFilterCount(patient), Is.Zero);
                Assert.That(em.GetComponent<TraumaBodyComponent>(patient).LiverDamage, Is.GreaterThan(0),
                    "Repair kidneys must leave a separate liver injury for its own procedure.");
            }
            em.DeleteEntity(patient);
            em.DeleteEntity(doctor);
            foreach (var tool in tools) if (em.EntityExists(tool)) em.DeleteEntity(tool);
        });
        await pair.CleanReturnAsync();
    }
}
