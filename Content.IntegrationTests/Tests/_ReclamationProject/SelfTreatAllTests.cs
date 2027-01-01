using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Misfits.Special;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Rejuvenate;
using Content.Shared.Stacks;
using Content.Shared.Standing;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - what every medical minigame does to the body, the "Normal way" button and wound infections.
[TestFixture]
public sealed class SelfTreatAllTests
{
    private static async Task Run(System.Action<IEntityManager, EntityCoordinates> test)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() => test(em, map.GridCoords));
        await pair.CleanReturnAsync();
    }

    private static float Body(IEntityManager em, EntityUid uid, string type) =>
        em.GetComponent<DamageableComponent>(uid).Damage.DamageDict.GetValueOrDefault(type).Float();

    private static void Hurt(IEntityManager em, EntityUid uid, string type, float amount) =>
        em.System<DamageableSystem>().TryChangeDamage(uid, new DamageSpecifier { DamageDict = { [type] = amount } }, true, canSever: false);

    private static EntityUid Part(IEntityManager em, EntityUid body, BodyPartType type) =>
        em.System<SharedBodySystem>().GetBodyChildrenOfType(body, type).First().Id;

    private static float Volume(IEntityManager em, EntityUid item, string solution) =>
        em.System<SharedSolutionContainerSystem>().TryGetSolution(item, solution, out _, out var found) ? found.Volume.Float() : -1f;

    [Test]
    public Task EveryItemOpensItsOwnGame() => Run((em, at) =>
    {
        var bio = em.System<BioMonitorSystem>();
        Assert.Multiple(() =>
        {
            foreach (var (id, part, kind) in new (string, TargetBodyPart, SelfTreatKind?)[]
                     {
                         ("Gauze", TargetBodyPart.LeftArm, SelfTreatKind.Wrap),
                         ("Gauze", TargetBodyPart.Torso, SelfTreatKind.BodyWrap),
                         ("Brutepack", TargetBodyPart.Head, SelfTreatKind.BodyWrap),
                         ("N14CleanGauze10", TargetBodyPart.RightLeg, SelfTreatKind.Wrap),
                         ("MedicatedSuture", TargetBodyPart.Torso, SelfTreatKind.Stitch),
                         ("Ointment", TargetBodyPart.LeftArm, SelfTreatKind.Burn),
                         ("RegenerativeMesh", TargetBodyPart.LeftArm, SelfTreatKind.Burn),
                         ("N14Ointment10", TargetBodyPart.Torso, SelfTreatKind.Burn),
                         ("Bloodpack", TargetBodyPart.LeftArm, SelfTreatKind.Drip),
                         ("N14RadAwayBloodbag", TargetBodyPart.LeftArm, SelfTreatKind.Drip),
                         ("Tourniquet", TargetBodyPart.LeftLeg, SelfTreatKind.Tourniquet),
                         ("MisfitsSnakebiteTourniquet", TargetBodyPart.LeftLeg, SelfTreatKind.Tourniquet),
                         ("ReclamationMedicalSplint", TargetBodyPart.LeftLeg, SelfTreatKind.SetBone),
                         ("N14Stimpak", TargetBodyPart.LeftArm, SelfTreatKind.AutoInject),
                         ("N14StimpakDirty", TargetBodyPart.LeftArm, SelfTreatKind.AutoInject),
                         ("N14SuperStimpak", TargetBodyPart.LeftArm, SelfTreatKind.AutoInject),
                         ("N14ChemicalSyringeAntidote", TargetBodyPart.LeftArm, SelfTreatKind.AutoInject),
                         ("N14Med-X", TargetBodyPart.LeftArm, SelfTreatKind.Syringe),
                         ("SyringeTranexamicAcid", TargetBodyPart.LeftArm, SelfTreatKind.Syringe),
                         ("ReclamationAntiseptic", TargetBodyPart.LeftArm, SelfTreatKind.Clean),
                         ("Scalpel", TargetBodyPart.Torso, SelfTreatKind.Surgery),
                         ("KitchenKnife", TargetBodyPart.Torso, null),
                         ("N14Jet", TargetBodyPart.Torso, null),
                     })
            {
                Assert.That(bio.TreatKindFor(em.SpawnEntity(id, at), part), Is.EqualTo(kind), $"{id} on {part}");
            }
        });
    });

    [Test]
    public Task CleanGamesHealTwiceAsMuchAndHealTheLimb() => Run((em, at) =>
    {
        var bio = em.System<BioMonitorSystem>();
        Assert.Multiple(() =>
        {
            foreach (var (id, kind, type, normal) in new[]
                     {
                         ("Brutepack", SelfTreatKind.Wrap, "Slash", 10f),
                         ("MedicatedSuture", SelfTreatKind.Stitch, "Slash", 15f),
                         ("Ointment", SelfTreatKind.Burn, "Heat", 10f),
                     })
            {
                var person = em.SpawnTraumaPatient(at);
                var arm = Part(em, person, BodyPartType.Arm);
                var target = em.System<SharedBodySystem>().GetTargetBodyPart(em.GetComponent<BodyPartComponent>(arm))!.Value;
                Hurt(em, person, type, 60);
                Hurt(em, arm, type, 30);
                var (body, limb) = (Body(em, person, type), Body(em, arm, type));
                var smart = em.System<SharedSpecialSystem>().GetIntelligenceTopicalHealingMultiplier(person);
                var item = em.SpawnEntity(id, at);
                const int count = 5;
                em.System<SharedStackSystem>().SetCount(item, count);

                bio.FinishTreat(person, kind, target, item, 0);

                Assert.That(body - Body(em, person, type), Is.EqualTo(normal * 2f * smart).Within(0.2f), $"{id}: twice the normal healing");
                Assert.That(Body(em, arm, type), Is.LessThan(limb), $"{id}: the limb itself healed too");
                Assert.That(em.GetComponent<StackComponent>(item).Count, Is.EqualTo(count - 1), $"{id}: one used");
            }
        });
        Assert.That(BioMonitorSystem.WrapQuality(20), Is.GreaterThan(1f), "even a terrible try beats the normal way");
    });

    [Test]
    public Task TourniquetStopsBleedingWithoutHurting() => Run((em, at) =>
    {
        var person = em.SpawnTraumaPatient(at);
        em.System<BloodstreamSystem>().TryModifyBleedAmount(person, 9f);
        var before = em.GetComponent<DamageableComponent>(person).TotalDamage;
        em.System<BioMonitorSystem>().FinishTreat(person, SelfTreatKind.Tourniquet, TargetBodyPart.LeftLeg, em.SpawnEntity("Tourniquet", at), 0);
        Assert.That(em.GetComponent<BloodstreamComponent>(person).BleedAmount, Is.Zero);
        Assert.That(em.GetComponent<DamageableComponent>(person).TotalDamage, Is.EqualTo(before), "no pinched skin when done right");
    });

    [Test]
    public Task DripGivesBloodAndSlowsInternalBleeding() => Run((em, at) =>
    {
        var person = em.SpawnTraumaPatient(at);
        var blood = em.System<BloodstreamSystem>();
        blood.TryModifyBloodLevel(person, -150);
        em.System<TraumaSystem>().AddInternalBleeding(person, 2f);
        var comp = em.GetComponent<BloodstreamComponent>(person);
        var before = blood.GetBloodLevelPercentage(person, comp);
        em.System<BioMonitorSystem>().FinishTreat(person, SelfTreatKind.Drip, TargetBodyPart.LeftArm, em.SpawnEntity("Bloodpack", at), 0);
        Assert.That(blood.GetBloodLevelPercentage(person, comp), Is.GreaterThan(before));
        Assert.That(em.GetComponent<TraumaBodyComponent>(person).InternalBleeding, Is.LessThan(2f));
    });

    [Test]
    public Task InjectionsGiveTheDoseAndABonus() => Run((em, at) =>
    {
        var bio = em.System<BioMonitorSystem>();
        var solutions = em.System<SharedSolutionContainerSystem>();

        var person = em.SpawnTraumaPatient(at);
        Hurt(em, person, "Blunt", 40);
        var before = Body(em, person, "Blunt");
        var stim = em.SpawnEntity("N14Stimpak", at);
        bio.FinishTreat(person, SelfTreatKind.AutoInject, TargetBodyPart.LeftArm, stim, 0);
        Assert.That(Volume(em, stim, "pen"), Is.Zero, "the whole Stimpak went in");
        Assert.That(before - Body(em, person, "Blunt"), Is.EqualTo(3f).Within(0.1f), "clean injection heals a bit right away");
        Assert.That(solutions.TryGetSolution(person, BloodstreamComponent.DefaultChemicalsSolutionName, out _, out var chems));
        Assert.That(chems!.GetTotalPrototypeQuantity("HealingMixture").Float(), Is.EqualTo(25f).Within(0.1f));

        // Refilled with water: it goes in, but no bonus.
        var thirsty = em.SpawnTraumaPatient(at);
        Hurt(em, thirsty, "Blunt", 40);
        before = Body(em, thirsty, "Blunt");
        var water = em.SpawnEntity("N14Stimpak", at);
        Assert.That(solutions.TryGetSolution(water, "pen", out var pen, out _));
        solutions.RemoveAllSolution(pen!.Value);
        solutions.TryAddReagent(pen.Value, "Water", 25, out _);
        bio.FinishTreat(thirsty, SelfTreatKind.AutoInject, TargetBodyPart.LeftArm, water, 0);
        Assert.That(Volume(em, water, "pen"), Is.Zero);
        Assert.That(Body(em, thirsty, "Blunt"), Is.EqualTo(before), "water heals nothing");

        // Ordinary syringe: one dose, and the clotting medicine slows bleeding inside.
        var bleeder = em.SpawnTraumaPatient(at);
        em.System<TraumaSystem>().AddInternalBleeding(bleeder, 2f);
        var syringe = em.SpawnEntity("SyringeTranexamicAcid", at);
        var full = Volume(em, syringe, "injector");
        bio.FinishTreat(bleeder, SelfTreatKind.Syringe, TargetBodyPart.LeftArm, syringe, 0);
        Assert.That(Volume(em, syringe, "injector"), Is.EqualTo(full - 5f).Within(0.1f), "one 5u dose");
        Assert.That(em.GetComponent<TraumaBodyComponent>(bleeder).InternalBleeding, Is.EqualTo(1.5f).Within(0.01f));
    });

    [Test]
    public Task SurgeryNeedsToolsAndFixesTheOrgan() => Run((em, at) =>
    {
        var bio = em.System<BioMonitorSystem>();
        var trauma = em.System<TraumaSystem>();
        var person = em.SpawnTraumaPatient(at);
        var torso = Part(em, person, BodyPartType.Torso);
        var lungs = em.System<SharedBodySystem>().GetPartOrgans(torso)
            .First(o => em.TryGetComponent<TraumaOrganComponent>(o.Id, out var t) && t.Kind == TraumaKind.Lungs).Id;
        trauma.SetOrganDamage(lungs, 60);
        trauma.AddInternalBleeding(person, 2f);
        em.EnsureComponent<SelfMedicComponent>(person);
        em.System<StandingStateSystem>().Down(person, dropHeldItems: false);

        var scalpel = em.SpawnEntity("Scalpel", at);
        Assert.That(bio.TryStartItemTreat(person, TargetBodyPart.Torso, torso, scalpel), Is.False, "no clamp, retractor or cautery");
        var bag = em.SpawnEntity("ClothingBackpack", at);
        Assert.That(em.System<InventorySystem>().TryEquip(person, bag, "back", true, true));
        foreach (var tool in new[] { "Hemostat", "Retractor", "Cautery" })
            Assert.That(em.System<SharedStorageSystem>().Insert(bag, em.SpawnEntity(tool, at), out _, playSound: false), tool);
        Assert.That(bio.TryStartItemTreat(person, TargetBodyPart.Torso, torso, scalpel), "all tools in the backpack");

        bio.FinishTreat(person, SelfTreatKind.Surgery, TargetBodyPart.Torso, scalpel, 0);
        Assert.That(em.GetComponent<TraumaOrganComponent>(lungs).Damage, Is.Zero);
        Assert.That(trauma.HasInternalBleeding(person), Is.False);
        Assert.That(em.EntityExists(scalpel), "the scalpel isn't used up");
    });

    [Test]
    public Task NormalWayUsesTheItemLikeAlways() => Run((em, at) =>
    {
        var bio = em.System<BioMonitorSystem>();
        var hands = em.System<SharedHandsSystem>();
        int Busy(EntityUid uid) => em.TryGetComponent<DoAfterComponent>(uid, out var comp) ? comp.DoAfters.Count(d => !d.Value.Completed && !d.Value.Cancelled) : 0;

        foreach (var (id, kind) in new[]
                 {
                     ("Brutepack", SelfTreatKind.Wrap), ("Brutepack", SelfTreatKind.BodyWrap), ("MedicatedSuture", SelfTreatKind.Stitch),
                     ("Ointment", SelfTreatKind.Burn), ("Tourniquet", SelfTreatKind.Tourniquet), ("Bloodpack", SelfTreatKind.Drip),
                     ("ReclamationMedicalSplint", SelfTreatKind.SetBone), ("ReclamationMedicalSplint", SelfTreatKind.Splint),
                     ("SyringeTranexamicAcid", SelfTreatKind.Syringe), ("ReclamationAntiseptic", SelfTreatKind.Clean), ("Gauze", SelfTreatKind.Pack),
                 })
        {
            var person = em.SpawnTraumaPatient(at);
            Hurt(em, person, "Slash", 20);
            Hurt(em, person, "Heat", 20);
            em.System<BloodstreamSystem>().TryModifyBleedAmount(person, 3f);
            em.System<BloodstreamSystem>().TryModifyBloodLevel(person, -100);
            em.System<TraumaSystem>().AddInternalBleeding(person, 1f);
            em.System<TraumaSystem>().Fracture(Part(em, person, BodyPartType.Arm));
            em.System<WoundInfectionSystem>().Infect(person, TargetBodyPart.LeftArm);

            // It comes out of the backpack by itself.
            var bag = em.SpawnEntity("ClothingBackpack", at);
            Assert.That(em.System<InventorySystem>().TryEquip(person, bag, "back", true, true));
            var item = em.SpawnEntity(id, at);
            Assert.That(em.System<SharedStorageSystem>().Insert(bag, item, out _, playSound: false), id);

            Assert.That(bio.StartNormalWay(person, kind, item), $"{id} started");
            Assert.That(Busy(person), Is.EqualTo(1), $"{id}: the ordinary timer is running ({kind})");
            if (kind != SelfTreatKind.Pack)
                Assert.That(hands.GetActiveItem(person), Is.EqualTo(item), $"{id} is in hand");
        }

        var hurt = em.SpawnTraumaPatient(at);
        var stim = em.SpawnEntity("N14Stimpak", at);
        Assert.That(hands.TryPickupAnyHand(hurt, stim, checkActionBlocker: false));
        Assert.That(bio.StartNormalWay(hurt, SelfTreatKind.AutoInject, stim));
        Assert.That(Volume(em, stim, "pen"), Is.Zero, "a Stimpak is instant, like always");

        var shot = em.SpawnTraumaPatient(at);
        var shard = em.SpawnEntity(BioMonitorSystem.ShrapnelProto, at);
        Assert.That(bio.EmbedFragment(shard, shot, TargetBodyPart.Torso));
        Assert.That(bio.StartNormalWay(shot, SelfTreatKind.Pull, shard));
        Assert.That(Busy(shot), Is.EqualTo(1), "pulling it out on a timer");
    });

    [Test]
    public Task InfectionGrowsAndGetsCured() => Run((em, at) =>
    {
        var infection = em.System<WoundInfectionSystem>();
        var bio = em.System<BioMonitorSystem>();
        var person = em.SpawnTraumaPatient(at);
        const TargetBodyPart arm = TargetBodyPart.LeftArm;

        Assert.That(infection.Infect(person, arm));
        Assert.That(infection.GetInfection(person, arm), Is.EqualTo(WoundInfectionSystem.StartLevel));
        var comp = em.GetComponent<WoundInfectionComponent>(person);
        infection.Tick(person, comp);
        Assert.That(infection.GetInfection(person, arm), Is.GreaterThan(WoundInfectionSystem.StartLevel), "gets worse");
        Assert.That(Body(em, person, "Poison"), Is.Zero, "not sick yet");
        comp.Parts[arm] = 60f;
        infection.Tick(person, comp);
        Assert.That(Body(em, person, "Poison"), Is.EqualTo(1f).Within(0.01f), "sick past halfway");

        var state = bio.BuildState(person, person, BioMonitorSource.PipBoy);
        Assert.That(state.Parts.First(p => (TargetBodyPart) p.Part == arm).Infection, Is.GreaterThan(50f), "shows on the scan");
        Assert.That(state.Pain, Is.GreaterThan(0f));

        var bottle = em.SpawnEntity("ReclamationAntiseptic", at);
        var uses = em.GetComponent<AntisepticComponent>(bottle).Uses;
        bio.FinishTreat(person, SelfTreatKind.Clean, arm, bottle, 0);
        Assert.That(em.HasComponent<WoundInfectionComponent>(person), Is.False, "clean");
        Assert.That(em.GetComponent<AntisepticComponent>(bottle).Uses, Is.EqualTo(uses - 1));

        infection.Infect(person, arm);
        Assert.That(em.System<BloodstreamSystem>().TryAddToChemicals(person, new Solution(WoundInfectionSystem.Antibiotics, 5)));
        for (var i = 0; i < 3 && em.TryGetComponent(person, out comp); i++)
            infection.Tick(person, comp);
        Assert.That(em.HasComponent<WoundInfectionComponent>(person), Is.False, "antibiotics cure it");

        infection.Infect(person, arm);
        em.EventBus.RaiseLocalEvent(person, new RejuvenateEvent());
        Assert.That(em.HasComponent<WoundInfectionComponent>(person), Is.False, "rejuvenate cures it");

        Assert.That(infection.Infect(em.SpawnEntity("MobGen3Synth", at), arm), Is.False, "synths can't get infected");
    });

    [Test]
    public Task SameItemsShareOneBox() => Run((em, at) =>
    {
        var person = em.SpawnTraumaPatient(at);
        var bag = em.SpawnEntity("ClothingBackpack", at);
        Assert.That(em.System<InventorySystem>().TryEquip(person, bag, "back", true, true));
        foreach (var id in new[] { "N14Stimpak", "N14Stimpak", "N14Stimpak", "Scalpel", "ReclamationAntiseptic" })
            Assert.That(em.System<SharedStorageSystem>().Insert(bag, em.SpawnEntity(id, at), out _, playSound: false), id);
        var carried = em.System<BioMonitorSystem>().CarriedMedical(person);
        Assert.That(carried, Has.Count.EqualTo(3));
        Assert.That(carried.First(c => c.Prototype == "N14Stimpak").Count, Is.EqualTo(3));
    });
}
