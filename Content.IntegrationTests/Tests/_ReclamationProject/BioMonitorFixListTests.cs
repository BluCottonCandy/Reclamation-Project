#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server.Body.Systems;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Standing;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - the HEAL YOURSELF list on the bio-monitor: every problem has a line, the line picks the right item
// or says what is missing, and its button really starts the treatment.
[TestFixture, NonParallelizable]
public sealed class BioMonitorFixListTests
{
    private const TargetBodyPart Arm = TargetBodyPart.LeftArm;

    private static void Hurt(IEntityManager em, EntityUid uid, string type, float amount) =>
        em.System<DamageableSystem>().TryChangeDamage(uid, new DamageSpecifier { DamageDict = { [type] = amount } }, true, canSever: false);

    private static EntityUid Part(IEntityManager em, EntityUid body, TargetBodyPart part) =>
        em.System<SharedBodySystem>().GetBodyChildren(body).First(p => em.System<SharedBodySystem>().GetTargetBodyPart(p.Component) == part).Id;

    private static void Give(IEntityManager em, EntityUid person, params string[] items)
    {
        var at = em.GetComponent<TransformComponent>(person).Coordinates;
        if (!em.System<InventorySystem>().TryGetSlotEntity(person, "back", out var bag))
        {
            bag = em.SpawnEntity("ClothingBackpackDuffel", at);
            Assert.That(em.System<InventorySystem>().TryEquip(person, bag.Value, "back", true, true));
        }

        // A full bag: in a hand.
        foreach (var id in items)
        {
            var item = em.SpawnEntity(id, at);
            Assert.That(em.System<SharedStorageSystem>().Insert(bag!.Value, item, out _, playSound: false)
                        || em.System<SharedHandsSystem>().TryPickupAnyHand(person, item), id);
        }
    }

    private static void HurtLungs(IEntityManager em, EntityUid person, float damage = 60)
    {
        var lungs = em.System<SharedBodySystem>().GetPartOrgans(Part(em, person, TargetBodyPart.Torso))
            .First(o => em.TryGetComponent<TraumaOrganComponent>(o.Id, out var t) && t.Kind == TraumaKind.Lungs).Id;
        em.System<TraumaSystem>().SetOrganDamage(lungs, damage);
    }

    /// <summary>Problem, how to get it, what fixes it, and the minigame that should open.</summary>
    private static readonly (BioMonitorProblem Problem, System.Action<IEntityManager, EntityUid> Cause, string[] Items, SelfTreatKind Kind)[] Cases =
    {
        (BioMonitorProblem.InternalBleeding, (em, p) => em.System<TraumaSystem>().AddInternalBleeding(p, 1f), new[] { "Gauze" }, SelfTreatKind.Pack),
        (BioMonitorProblem.Bleeding, (em, p) => { Hurt(em, Part(em, p, Arm), "Slash", 10); em.System<BloodstreamSystem>().TryModifyBleedAmount(p, 4f); }, new[] { "Tourniquet" }, SelfTreatKind.Tourniquet),
        (BioMonitorProblem.Stuck, (em, p) => em.System<BioMonitorSystem>().EmbedFragment(em.SpawnEntity(BioMonitorSystem.ShrapnelProto, em.GetComponent<TransformComponent>(p).Coordinates), p, Arm), new string[0], SelfTreatKind.Pull),
        (BioMonitorProblem.Fracture, (em, p) => em.System<TraumaSystem>().Fracture(Part(em, p, Arm)), new[] { "ReclamationMedicalSplint" }, SelfTreatKind.SetBone),
        (BioMonitorProblem.Poison, (em, p) => Hurt(em, p, "Poison", 20), new[] { "N14ChemicalSyringeAntidote" }, SelfTreatKind.AutoInject),
        (BioMonitorProblem.LowBlood, (em, p) => em.System<BloodstreamSystem>().TryModifyBloodLevel(p, -150), new[] { "Bloodpack" }, SelfTreatKind.Drip),
        (BioMonitorProblem.Organ, (em, p) => { HurtLungs(em, p); em.EnsureComponent<SelfMedicComponent>(p); em.System<StandingStateSystem>().Down(p, dropHeldItems: false); }, new[] { "Scalpel", "Hemostat", "Retractor", "Cautery" }, SelfTreatKind.Surgery),
        (BioMonitorProblem.Packed, (em, p) => { em.EnsureComponent<PackedWoundComponent>(p); em.EnsureComponent<SelfMedicComponent>(p); em.System<StandingStateSystem>().Down(p, dropHeldItems: false); }, new[] { "Scalpel", "Hemostat", "Retractor", "Cautery" }, SelfTreatKind.Surgery),
        // The same without surgery, and without knowing anything about medicine.
        (BioMonitorProblem.Organ, (em, p) => HurtLungs(em, p), new[] { "N14Stimpak" }, SelfTreatKind.AutoInject),
        (BioMonitorProblem.Organ, (em, p) => HurtLungs(em, p), new[] { "ReclamationDoctorsBag" }, SelfTreatKind.BodyWrap),
        (BioMonitorProblem.Packed, (em, p) => em.EnsureComponent<PackedWoundComponent>(p), new[] { "N14SuperStimpak" }, SelfTreatKind.AutoInject),
        (BioMonitorProblem.Scar, (em, p) => { HurtLungs(em, p, 100); HurtLungs(em, p, 0); }, new[] { "N14Stimpak" }, SelfTreatKind.AutoInject),
        (BioMonitorProblem.WeakLimb, (em, p) => { var arm = Part(em, p, Arm); em.System<TraumaSystem>().Fracture(arm); em.System<TraumaSystem>().Repair(p, arm, TraumaKind.Fracture, splint: true); }, new[] { "ReclamationDoctorsBag" }, SelfTreatKind.Wrap),
        (BioMonitorProblem.Exhausted, (em, p) => Hurt(em, p, "Cellular", 12), new[] { "N14Stimpak" }, SelfTreatKind.AutoInject),
        (BioMonitorProblem.Burn, (em, p) => Hurt(em, Part(em, p, Arm), "Heat", 15), new[] { "Ointment" }, SelfTreatKind.Burn),
        (BioMonitorProblem.Wound, (em, p) => Hurt(em, Part(em, p, Arm), "Slash", 15), new[] { "Brutepack" }, SelfTreatKind.Wrap),
        (BioMonitorProblem.Wound, (em, p) => Hurt(em, Part(em, p, Arm), "Slash", 15), new[] { "N14Stimpak" }, SelfTreatKind.AutoInject),
        (BioMonitorProblem.Infection, (em, p) => em.System<WoundInfectionSystem>().Infect(p, Arm), new[] { "ReclamationAntiseptic" }, SelfTreatKind.Clean),
        (BioMonitorProblem.Radiation, (em, p) => Hurt(em, p, "Radiation", 20), new[] { "N14RadAwayBloodbag" }, SelfTreatKind.Drip),
        (BioMonitorProblem.Pain, (em, p) => { foreach (var part in new[] { Arm, TargetBodyPart.RightArm, TargetBodyPart.LeftLeg, TargetBodyPart.RightLeg }) em.System<TraumaSystem>().Fracture(Part(em, p, part)); }, new[] { "N14Med-X" }, SelfTreatKind.Syringe),
    };

    [Test]
    public async Task EveryProblemHasALineThatWorks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            EntityUid Hurting()
            {
                var other = em.SpawnTraumaPatient(map.GridCoords);
                Hurt(em, Part(em, other, Arm), "Slash", 15);
                return other;
            }

            Assert.That(bio.BuildState(em.SpawnTraumaPatient(map.GridCoords), Hurting(), BioMonitorSource.Scanner).Fixes, Is.Empty, "only for yourself");
            Assert.Multiple(() =>
            {
                foreach (var (problem, cause, items, kind) in Cases)
                {
                    var name = $"{problem} with {string.Join(", ", items)}";
                    var person = em.SpawnTraumaPatient(map.GridCoords);
                    List<BioMonitorFix> Fixes() => bio.BuildState(person, person, BioMonitorSource.PipBoy).Fixes;
                    Assert.That(Fixes(), Is.Empty, "healthy at first");

                    cause(em, person);
                    var without = Fixes().FirstOrDefault(f => f.Problem == problem);
                    Assert.That(without, Is.Not.Null, $"{name}: has a line");
                    if (without == null)
                        continue;
                    Assert.That(without.Need != string.Empty && Loc.GetString(without.Need) != without.Need, Is.EqualTo(items.Length > 0), $"{name}: says what's missing ({without.Need})");

                    Give(em, person, items);
                    var fix = Fixes().First(f => f.Problem == problem);
                    Assert.That(fix.Need, Is.Empty, $"{name}: ready");
                    Assert.That(fix.Kind, Is.EqualTo(kind), name);
                    if (fix.Stuck != null || problem == BioMonitorProblem.InternalBleeding)
                        continue;
                    var part = (TargetBodyPart) fix.Part;
                    Assert.That(bio.TryStartItemTreat(person, part, Part(em, person, part), em.GetEntity(fix.Item!.Value)), $"{name}: the button's treatment is accepted");
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PicksSensibly()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            BioMonitorFix Fix(EntityUid who, BioMonitorProblem problem) =>
                bio.BuildState(who, who, BioMonitorSource.PipBoy).Fixes.First(f => f.Problem == problem);

            // Bandages before Stimpaks, stitches before bandages, no second dose while the first still works.
            var person = em.SpawnTraumaPatient(map.GridCoords);
            Hurt(em, Part(em, person, Arm), "Slash", 20);
            Give(em, person, "N14Stimpak");
            Assert.That(Fix(person, BioMonitorProblem.Wound).Prototype, Is.EqualTo("N14Stimpak"));
            bio.FinishTreat(person, SelfTreatKind.AutoInject, Arm, em.SpawnEntity("N14Stimpak", map.GridCoords), 0);
            Assert.That(Fix(person, BioMonitorProblem.Wound).Need, Is.EqualTo("bio-monitor-fix-working"));
            Give(em, person, "Brutepack");
            Assert.That(Fix(person, BioMonitorProblem.Wound).Prototype, Is.EqualTo("Brutepack"));
            Assert.That(Fix(person, BioMonitorProblem.Wound).Need, Is.Empty);
            Give(em, person, "MedicatedSuture");
            Assert.That(Fix(person, BioMonitorProblem.Wound).Prototype, Is.EqualTo("MedicatedSuture"));

            // A tourniquet never goes on the chest.
            var chest = em.SpawnTraumaPatient(map.GridCoords);
            Hurt(em, Part(em, chest, TargetBodyPart.Torso), "Slash", 10);
            em.System<BloodstreamSystem>().TryModifyBleedAmount(chest, 4f);
            Give(em, chest, "Tourniquet");
            Assert.That(Fix(chest, BioMonitorProblem.Bleeding).Need, Is.EqualTo("bio-monitor-fix-need-bleeding"));

            // Surgery is a choice: only offered when everything for it is there.
            var hurt = em.SpawnTraumaPatient(map.GridCoords);
            HurtLungs(em, hurt);
            em.RemoveComponent<SelfMedicComponent>(hurt);
            Give(em, hurt, "Scalpel", "Hemostat", "Retractor", "Cautery");
            if (!bio.IsSkilled(hurt))
                Assert.That(Fix(hurt, BioMonitorProblem.Organ).Need, Is.EqualTo("bio-monitor-fix-need-deep-or-surgery"));
            em.EnsureComponent<SelfMedicComponent>(hurt);
            Assert.That(Fix(hurt, BioMonitorProblem.Organ).Need, Is.EqualTo("bio-monitor-fix-need-lie-down"));
            Give(em, hurt, "N14Stimpak");
            Assert.That(Fix(hurt, BioMonitorProblem.Organ).Kind, Is.EqualTo(SelfTreatKind.AutoInject));
            Assert.That(Fix(hurt, BioMonitorProblem.Organ).Surgery, Is.Null, "standing up");
            em.System<StandingStateSystem>().Down(hurt, dropHeldItems: false);
            Assert.That(Fix(hurt, BioMonitorProblem.Organ).Kind, Is.EqualTo(SelfTreatKind.AutoInject), "medicine stays the first choice");
            Assert.That(Fix(hurt, BioMonitorProblem.Organ).Surgery, Is.Not.Null, "both choices");

            // Packed chest: the surgery takes the gauze out, with no damaged organ needed.
            var packed = em.SpawnTraumaPatient(map.GridCoords);
            em.EnsureComponent<PackedWoundComponent>(packed);
            bio.FinishTreat(packed, SelfTreatKind.Surgery, TargetBodyPart.Torso, em.SpawnEntity("Scalpel", map.GridCoords), 0);
            Assert.That(em.HasComponent<PackedWoundComponent>(packed), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Badly hurt, no medical skill, no surgery: only ever do what the list's first working button does, until nothing is left.
    /// Then every number on the screen has to be back at 100%.
    /// </summary>
    [Test]
    public async Task HealsAllTheWayWithoutSurgery()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var bio = em.System<BioMonitorSystem>();
        EntityUid person = default;
        await pair.Server.WaitAssertion(() =>
        {
            person = em.SpawnTraumaPatient(map.GridCoords);
            // The test map has no air, food or warmth.
            em.RemoveComponent<Content.Server.Body.Components.RespiratorComponent>(person);
            em.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(person);
            em.RemoveComponent<Content.Server.Temperature.Components.TemperatureComponent>(person);
            em.RemoveComponent<Content.Shared.Nutrition.Components.HungerComponent>(person);
            em.RemoveComponent<Content.Shared.Nutrition.Components.ThirstComponent>(person);
            em.RemoveComponent<SelfMedicComponent>(person);
            Assert.That(bio.IsSkilled(person), Is.False);

            var trauma = em.System<TraumaSystem>();
            trauma.Fracture(Part(em, person, TargetBodyPart.RightLeg));
            trauma.Fracture(Part(em, person, TargetBodyPart.LeftHand));
            Hurt(em, Part(em, person, Arm), "Slash", 12);
            Hurt(em, Part(em, person, TargetBodyPart.Torso), "Heat", 10);
            foreach (var (type, amount) in new[] { ("Poison", 10f), ("Radiation", 10f), ("Cellular", 6f), ("Slash", 8f), ("Heat", 8f) })
                Hurt(em, person, type, amount);
            foreach (var (organ, _) in em.System<SharedBodySystem>().GetBodyOrgans(person).ToList())
                if (em.TryGetComponent<TraumaOrganComponent>(organ, out var injury))
                    trauma.SetOrganDamage(organ, injury.Kind == TraumaKind.Lungs ? 100 : 45);
            em.System<WoundInfectionSystem>().Infect(person, TargetBodyPart.RightArm);
            Assert.That(bio.EmbedFragment(em.SpawnEntity(BioMonitorSystem.ShrapnelProto, map.GridCoords), person, TargetBodyPart.LeftLeg));
            trauma.AddInternalBleeding(person, 1f);
            em.System<BloodstreamSystem>().TryModifyBleedAmount(person, 3f);
            em.System<BloodstreamSystem>().TryModifyBloodLevel(person, -60);
        });

        var supplies = new[] { "Gauze", "Brutepack", "Ointment", "Tourniquet", "ReclamationMedicalSplint", "Bloodpack", "N14ChemicalSyringeAntidote",
            "N14RadAwayBloodbag", "ReclamationAntiseptic", "N14Stimpak", "N14SuperStimpak", "ReclamationDoctorsBag", "N14Med-X" };
        var log = new List<string>();
        BioMonitorStateMessage state = default!;
        for (var step = 0; step < 90; step++)
        {
            var wait = 1f;
            var done = false;
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.EntityExists(person));
                state = bio.BuildState(person, person, BioMonitorSource.PipBoy);
                done = state.Fixes.Count == 0;
                var fix = state.Fixes.FirstOrDefault(f => f.Need == string.Empty);
                log.Add($"{step}: {string.Join(" | ", state.Fixes.Select(f => $"{f.Problem} {(TargetBodyPart) f.Part} {f.Amount:0.#} [{f.Need}{f.Prototype}]"))}");
                if (done)
                    return;
                if (fix == null)
                {
                    var waiting = state.Fixes.All(f => f.Need == "bio-monitor-fix-working");
                    // Out of something: a new one of everything, like walking to the medicine cabinet.
                    var carried = bio.CarriedMedical(person, int.MaxValue).Select(c => c.Prototype).ToHashSet();
                    foreach (var id in supplies.Where(id => !carried.Contains(id)))
                        Give(em, person, id);
                    if (waiting)
                        wait = 5f;
                    return;
                }

                Assert.That(fix.Kind, Is.Not.EqualTo(SelfTreatKind.Surgery), "never surgery");
                var item = em.GetEntity(fix.Stuck ?? fix.Item!.Value);
                if (fix.Kind is not (SelfTreatKind.Pull or SelfTreatKind.Pack))
                    Assert.That(bio.TryStartItemTreat(person, (TargetBodyPart) fix.Part, Part(em, person, (TargetBodyPart) fix.Part), item), $"{fix.Problem} {fix.Prototype}");
                bio.FinishTreat(person, fix.Kind, (TargetBodyPart) fix.Part, item, 0);
            });
            if (done)
                break;
            await pair.RunSeconds(wait);
        }

        await TestContext.Out.WriteLineAsync(string.Join("\n", log));
        if (System.Environment.GetEnvironmentVariable("RP_DUMP_SCENES") is { Length: > 0 } dump)
        {
            Directory.CreateDirectory(dump);
            await File.WriteAllLinesAsync(Path.Combine(dump, "fullheal.txt"), log);
        }

        Assert.That(state.Fixes, Is.Empty, log.Last());
        Assert.Multiple(() =>
        {
            Assert.That(state.Overall, Is.GreaterThan(98), string.Join(", ", state.BodyDamage));
            Assert.That(state.Packed, Is.False);
            foreach (var part in state.Parts)
                Assert.That(part.Health, Is.GreaterThan(98), $"{(TargetBodyPart) part.Part}");
            foreach (var organ in state.Organs)
                Assert.That(organ.Health, Is.GreaterThan(98), organ.Key);
        });
        await pair.CleanReturnAsync();
    }

    private static IEnumerable<Control> All(Control control) => control.Children.SelectMany(All).Prepend(control);

    private static void Press(Button button) =>
        ((System.Action<BaseButton.ButtonEventArgs>) typeof(BaseButton)
            .GetField("OnPressed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(button)!).Invoke(null!);

    /// <summary>The real window over the network: hurt, press the button in the list, the right minigame opens.</summary>
    [Test]
    public async Task ButtonsInTheRealWindowOpenTheMinigames()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var root = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
        EntityUid person = default;
        await pair.Server.WaitAssertion(() =>
        {
            person = em.SpawnTraumaPatient(map.GridCoords);
            Hurt(em, Part(em, person, Arm), "Slash", 22);
            Hurt(em, Part(em, person, TargetBodyPart.Torso), "Heat", 14);
            em.System<TraumaSystem>().Fracture(Part(em, person, TargetBodyPart.RightLeg));
            em.System<BloodstreamSystem>().TryModifyBleedAmount(person, 3f);
            em.System<WoundInfectionSystem>().Infect(person, TargetBodyPart.RightArm);
            // Deep rifle round, and the hemostat is in the bag.
            Assert.That(em.System<BioMonitorSystem>().EmbedFragment(em.SpawnEntity(BioMonitorSystem.ShrapnelProto, map.GridCoords), person, TargetBodyPart.LeftLeg));
            Give(em, person, "Brutepack", "Ointment", "ReclamationMedicalSplint", "Tourniquet", "Hemostat");
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(person, em.SpawnEntity("HandheldHealthAnalyzer", map.GridCoords)));
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, person);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitPost(() => em.System<BioMonitorSystem>().Open(person, person, BioMonitorSource.Scanner));
        await pair.RunTicksSync(10);

        BioMonitorWindow Window() => root.Children.OfType<BioMonitorWindow>().Single();
        foreach (var (text, kind) in new[]
                 {
                     ("tourniquet", SelfTreatKind.Tourniquet), ("pull", SelfTreatKind.Pull), ("setbone", SelfTreatKind.SetBone),
                     ("burn", SelfTreatKind.Burn), ("wrap", SelfTreatKind.Wrap),
                 })
        {
            await pair.Client.WaitAssertion(() =>
            {
                var button = All(Window()).OfType<Button>().FirstOrDefault(b => b.Visible && b.Text == Loc.GetString($"bio-monitor-fix-do-{kind.ToString().ToLowerInvariant()}"));
                Assert.That(button, Is.Not.Null, $"button for {text}");
                Press(button!);
            });
            await pair.RunTicksSync(10);
            await pair.Client.WaitAssertion(() =>
            {
                var game = root.Children.OfType<SelfTreatWindow>().SingleOrDefault();
                Assert.That(game, Is.Not.Null, $"{text}: the minigame opened");
                Assert.That(game!.Title, Is.EqualTo(Loc.GetString($"self-treat-title-{kind.ToString().ToLowerInvariant()}")));
                game.Close();
            });
            await pair.RunTicksSync(10);
        }

        // Damaged lungs, with a Stimpak and everything for surgery: both buttons, and the second one really is surgery.
        await pair.Server.WaitAssertion(() =>
        {
            HurtLungs(em, person);
            em.EnsureComponent<SelfMedicComponent>(person);
            em.System<StandingStateSystem>().Down(person, dropHeldItems: false);
            Give(em, person, "N14Stimpak", "Scalpel", "Retractor", "Cautery");
        });
        await pair.RunSeconds(2.5f);
        await pair.Client.WaitAssertion(() =>
        {
            Button? Shown(string text) => All(Window()).OfType<Button>().FirstOrDefault(b => b.Visible && b.Text == Loc.GetString(text));
            Assert.That(Shown("bio-monitor-fix-do-autoinject"), Is.Not.Null, "without surgery");
            Assert.That(Shown("bio-monitor-fix-or-surgery"), Is.Not.Null, "or with surgery");
            Press(Shown("bio-monitor-fix-or-surgery")!);
        });
        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var game = root.Children.OfType<SelfTreatWindow>().Single();
            Assert.That(game.Title, Is.EqualTo(Loc.GetString("self-treat-title-surgery")));
            game.Close();
        });
        await pair.RunTicksSync(10);

        await pair.Client.WaitAssertion(() =>
        {
            var window = Window();
            window.Measure(new Vector2(1920, 1080));
            window.Arrange(UIBox2.FromDimensions(Vector2.Zero, window.SetSize));
            var list = All(window).OfType<BioMonitorFixList>().Single();
            var bounds = UIBox2.FromDimensions(window.GlobalPosition, window.Size);
            Assert.Multiple(() =>
            {
                Assert.That(All(window).Any(c => c is Label { Text: { } t } && t == Loc.GetString("bio-monitor-fix-title")), "title");
                Assert.That(list.GlobalPosition.Y - window.GlobalPosition.Y, Is.LessThan(180), "at the top");
                foreach (var button in All(list).OfType<Button>().Where(b => b.Visible))
                {
                    Assert.That(button.Size.X, Is.GreaterThan(100), button.Text);
                    Assert.That(button.GlobalPosition.X + button.Size.X, Is.LessThanOrEqualTo(bounds.Right), $"{button.Text} fits");
                    Assert.That(button.Label.DesiredSize.X, Is.LessThanOrEqualTo(button.Size.X), $"{button.Text} text fits");
                }

                foreach (var label in All(list).OfType<Label>().Where(l => l.ClipText && l.VisibleInTree))
                    Assert.That(label.Size.X, Is.GreaterThan(140), label.Text);
            });

            // The list with the fixed things gone, for a picture.
            if (System.Environment.GetEnvironmentVariable("RP_DUMP_SCENES") is { Length: > 0 } dump)
            {
                var controls = All(window).Where(c => c.VisibleInTree).Select(c => new
                {
                    Type = c.GetType().Name, X = c.GlobalPosition.X, Y = c.GlobalPosition.Y, W = c.Size.X, H = c.Size.Y,
                    Text = (c as Label)?.Text, Color = (c as Label)?.FontColorOverride?.ToHex(), InList = c == list || All(list).Contains(c),
                });
                Directory.CreateDirectory(dump);
                File.WriteAllText(Path.Combine(dump, "window.json"), JsonSerializer.Serialize(controls));
            }
        });
        await pair.CleanReturnAsync();
    }
}
