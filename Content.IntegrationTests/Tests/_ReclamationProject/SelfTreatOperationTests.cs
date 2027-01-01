#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Hands.Components;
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

// #Reclamation Project - limbs off and back on, organs out and back in, from the bio-monitor: on yourself and on a patient.
[TestFixture]
public sealed class SelfTreatOperationTests
{
    private static readonly string[] Tools = { "Scalpel", "Saw", "Hemostat", "Retractor", "Cautery" };
    private static readonly string[] Organs = { "brain", "eyes", "heart", "lungs", "liver", "kidneys", "stomach", "appendix" };
    private static readonly TargetBodyPart[] Limbs =
    {
        TargetBodyPart.Head, TargetBodyPart.LeftArm, TargetBodyPart.RightArm, TargetBodyPart.LeftHand, TargetBodyPart.RightHand,
        TargetBodyPart.LeftLeg, TargetBodyPart.RightLeg, TargetBodyPart.LeftFoot, TargetBodyPart.RightFoot,
    };

    private static readonly Dictionary<TargetBodyPart, TargetBodyPart> Ends = new()
    {
        [TargetBodyPart.LeftArm] = TargetBodyPart.LeftHand, [TargetBodyPart.RightArm] = TargetBodyPart.RightHand,
        [TargetBodyPart.LeftLeg] = TargetBodyPart.LeftFoot, [TargetBodyPart.RightLeg] = TargetBodyPart.RightFoot,
    };

    private static async Task Run(System.Action<IEntityManager, BioMonitorSystem, EntityCoordinates> test)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() => test(em, em.System<BioMonitorSystem>(), map.GridCoords));
        await pair.CleanReturnAsync();
    }

    private static EntityUid? Part(IEntityManager em, EntityUid body, TargetBodyPart part)
    {
        var sys = em.System<SharedBodySystem>();
        foreach (var (id, comp) in sys.GetBodyChildren(body))
            if (sys.GetTargetBodyPart(comp) == part)
                return id;
        return null;
    }

    private static EntityUid? Organ(IEntityManager em, EntityUid body, string slot)
    {
        foreach (var (id, comp) in em.System<SharedBodySystem>().GetBodyOrgans(body))
            if (comp.SlotId == slot)
                return id;
        return null;
    }

    private static void Give(IEntityManager em, EntityUid person, params string[] items)
    {
        var at = em.GetComponent<TransformComponent>(person).Coordinates;
        if (!em.System<InventorySystem>().TryGetSlotEntity(person, "back", out var bag))
        {
            bag = em.SpawnEntity("ClothingBackpackDuffel", at);
            Assert.That(em.System<InventorySystem>().TryEquip(person, bag.Value, "back", true, true));
        }

        foreach (var id in items)
            Assert.That(em.System<SharedStorageSystem>().Insert(bag!.Value, em.SpawnEntity(id, at), out _, playSound: false), id);
    }

    private static void Down(IEntityManager em, EntityUid person) => em.System<StandingStateSystem>().Down(person, dropHeldItems: false);

    /// <summary>Someone who can operate, with all tools, and whoever they operate on (maybe themselves), lying down.</summary>
    private static (EntityUid Doctor, EntityUid Patient) Pair(IEntityManager em, EntityCoordinates at, bool self, params string[] tools)
    {
        var doctor = em.SpawnTraumaPatient(at);
        var patient = self ? doctor : em.SpawnTraumaPatient(at);
        if (self)
            em.EnsureComponent<SelfMedicComponent>(doctor);
        else
            em.RemoveComponent<SelfMedicComponent>(doctor);
        Give(em, doctor, tools.Length > 0 ? tools : Tools);
        Down(em, patient);
        return (doctor, patient);
    }

    private static List<BioMonitorOperation> Shown(BioMonitorSystem bio, EntityUid doctor, EntityUid patient) =>
        bio.BuildState(doctor, patient, BioMonitorSource.Scanner).Operations;

    private static float Blood(IEntityManager em, EntityUid uid) => em.System<BloodstreamSystem>().GetBloodLevelPercentage(uid);

    [Test]
    public Task EveryLimbComesOffAndGoesBackOn([Values] bool self) => Run((em, bio, at) => Assert.Multiple(() =>
    {
        foreach (var part in Limbs)
        {
            var name = $"{part} (self: {self})";
            var (doctor, patient) = Pair(em, at, self);
            BioMonitorOperation? Op(SelfTreatKind kind, TargetBodyPart where) =>
                Shown(bio, doctor, patient).FirstOrDefault(o => o.Kind == kind && o.Part == (ushort) where);

            if (self && part == TargetBodyPart.Head)
            {
                Assert.That(Op(SelfTreatKind.CutOff, part), Is.Null, "never your own head");
                Assert.That(bio.TryStartOperation(doctor, patient, SelfTreatKind.CutOff, part), Is.False);
                continue;
            }

            var hands = em.GetComponent<HandsComponent>(patient).Count;
            var limb = Part(em, patient, part)!.Value;
            Assert.That(Op(SelfTreatKind.CutOff, part)?.Needs, Is.Empty, $"{name}: button works");
            Assert.That(bio.TryStartOperation(doctor, patient, SelfTreatKind.CutOff, part), $"{name}: starts");
            Assert.That(bio.FinishOperation(doctor, patient, SelfTreatKind.CutOff, part, "", EntityUid.Invalid, 0), $"{name}: cut off");
            Assert.That(Part(em, patient, part), Is.Null, $"{name}: gone");
            Assert.That(em.EntityExists(limb), $"{name}: you keep the piece");
            var end = Ends.TryGetValue(part, out var e) ? e : (TargetBodyPart?) null;
            if (end is { } gone)
            {
                Assert.That(Part(em, patient, gone), Is.Null, $"{name}: {gone} goes with it");
                Assert.That(Op(SelfTreatKind.PutOn, gone), Is.Null, $"{name}: {gone} waits for the {part}");
            }

            Assert.That(Op(SelfTreatKind.PutOn, part)?.Needs, Is.Empty, $"{name}: can go back on");
            Assert.That(bio.FinishOperation(doctor, patient, SelfTreatKind.PutOn, part, "", limb, 0), $"{name}: put on");
            Assert.That(Part(em, patient, part), Is.EqualTo(limb), $"{name}: back");
            Assert.That(em.GetComponent<BodyPartComponent>(limb).Enabled, $"{name}: works");
            if (end is { } back)
                Assert.That(Part(em, patient, back), Is.Not.Null, $"{name}: {back} back too");
            Assert.That(em.GetComponent<HandsComponent>(patient).Count, Is.EqualTo(hands), $"{name}: same number of hands");
            if (part == TargetBodyPart.Head)
                continue;

            // It really works: a small bump doesn't switch it off again.
            em.System<Content.Shared.Damage.DamageableSystem>().TryChangeDamage(patient, new Content.Shared.Damage.DamageSpecifier { DamageDict = { ["Blunt"] = 1 } }, true, canSever: false, targetPart: part);
            Assert.That(em.GetComponent<BodyPartComponent>(limb).Enabled, $"{name}: still works after a bump");
            Assert.That(em.GetComponent<HandsComponent>(patient).Count, Is.EqualTo(hands), $"{name}: still the same number of hands");

            // It is weak like after ordinary surgery, and medicine from the bio-monitor gets it all the way back.
            if (!self)
                continue;
            var weak = em.GetComponent<TraumaLimbComponent>(limb);
            Assert.That(weak.MaximumHealth, Is.LessThan(100f), $"{name}: weak at first");
            Assert.That(bio.BuildState(patient, patient, BioMonitorSource.PipBoy).Fixes.Any(f => f.Problem == BioMonitorProblem.WeakLimb && f.Part == (ushort) part), $"{name}: on the list");
            for (var i = 0; i < 6; i++)
                bio.FinishTreat(patient, SelfTreatKind.AutoInject, part, em.SpawnEntity("N14SuperStimpak", at), 0);
            Assert.That(weak.MaximumHealth, Is.GreaterThan(99f), $"{name}: healed all the way");
        }
    }));

    [Test]
    public Task EveryOrganComesOutAndGoesBackIn([Values] bool self) => Run((em, bio, at) => Assert.Multiple(() =>
    {
        foreach (var organ in Organs)
        {
            var name = $"{organ} (self: {self})";
            var (doctor, patient) = Pair(em, at, self);
            BioMonitorOperation? Op(SelfTreatKind kind) => Shown(bio, doctor, patient).FirstOrDefault(o => o.Kind == kind && o.Organ == organ);
            if (self && organ is ("brain" or "heart"))
            {
                Assert.That(Op(SelfTreatKind.TakeOut), Is.Null, $"never your own {organ}");
                Assert.That(bio.TryStartOperation(doctor, patient, SelfTreatKind.TakeOut, TargetBodyPart.Torso, organ), Is.False);
                continue;
            }

            var piece = Organ(em, patient, organ);
            Assert.That(piece, Is.Not.Null, name);
            Assert.That(Op(SelfTreatKind.TakeOut)?.Needs, Is.Empty, $"{name}: button works");
            var part = (TargetBodyPart) Op(SelfTreatKind.TakeOut)!.Part;
            Assert.That(bio.TryStartOperation(doctor, patient, SelfTreatKind.TakeOut, part, organ), $"{name}: starts");
            Assert.That(bio.FinishOperation(doctor, patient, SelfTreatKind.TakeOut, part, organ, EntityUid.Invalid, 2), $"{name}: out");
            Assert.That(Organ(em, patient, organ), Is.Null, $"{name}: gone");
            if (em.TryGetComponent<TraumaOrganComponent>(piece, out var injury))
                Assert.That(injury.Damage, Is.EqualTo(2 * BioMonitorSystem.OrganMistakeDamage), $"{name}: slips damage it");

            Assert.That(Op(SelfTreatKind.TakeOut), Is.Null, name);
            Assert.That(Op(SelfTreatKind.PutIn)?.Needs, Is.Empty, $"{name}: can go back in");
            Assert.That(bio.FinishOperation(doctor, patient, SelfTreatKind.PutIn, part, organ, piece!.Value, 0), $"{name}: in");
            Assert.That(Organ(em, patient, organ), Is.EqualTo(piece), $"{name}: back");
            Assert.That(em.HasComponent<OrganReattachedComponent>(piece), Is.False, name);
        }
    }));

    [Test]
    public Task SaysWhatIsMissing() => Run((em, bio, at) => Assert.Multiple(() =>
    {
        const TargetBodyPart arm = TargetBodyPart.LeftArm, chest = TargetBodyPart.Torso;
        List<string>? Needs(EntityUid who, EntityUid on, SelfTreatKind kind, TargetBodyPart part, string organ = "") => bio.NeedsFor(who, on, kind, part, organ);

        // Every tool by itself.
        foreach (var (tool, key) in Tools.Zip(new[] { "scalpel", "saw", "hemostat", "retractor", "cautery" }))
        {
            var (doctor, patient) = Pair(em, at, false, Tools.Where(t => t != tool).ToArray());
            Assert.That(Needs(doctor, patient, SelfTreatKind.CutOff, arm), Is.EqualTo(tool == "Retractor" ? new string[0] : new[] { key }), $"cut off without {tool}");
            Assert.That(Needs(doctor, patient, SelfTreatKind.TakeOut, chest, "liver"), Is.EqualTo(tool == "Saw" ? new string[0] : new[] { key }), $"take out without {tool}");
            if (tool != "Retractor")
                Assert.That(bio.TryStartOperation(doctor, patient, SelfTreatKind.CutOff, arm), Is.False, $"doesn't start without {tool}");
        }

        // An axe or a chainsaw is saw enough, a knife isn't.
        foreach (var (weapon, works) in new[] { ("FireAxe", true), ("Chainsaw", true), ("KitchenKnife", false) })
        {
            var (doctor, patient) = Pair(em, at, false, Tools.Where(t => t != "Saw").ToArray());
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(doctor, em.SpawnEntity(weapon, at)), weapon);
            Assert.That(Needs(doctor, patient, SelfTreatKind.CutOff, arm), Is.EqualTo(works ? new string[0] : new[] { "saw" }), weapon);
        }

        // On yourself you need to know medicine to cut, but not to put back.
        var (me, _) = Pair(em, at, true);
        em.RemoveComponent<SelfMedicComponent>(me);
        if (!bio.IsSkilled(me))
        {
            Assert.That(Needs(me, me, SelfTreatKind.CutOff, arm), Is.EqualTo(new[] { "skill" }));
            Assert.That(Needs(me, me, SelfTreatKind.TakeOut, chest, "liver"), Is.EqualTo(new[] { "skill" }));
        }

        Assert.That(bio.FinishOperation(me, me, SelfTreatKind.CutOff, TargetBodyPart.LeftLeg, "", EntityUid.Invalid, 0));
        Assert.That(Needs(me, me, SelfTreatKind.PutOn, TargetBodyPart.LeftLeg), Is.Empty, "anyone can put their own leg back");

        // Standing patient, clothes in the way, piece gone, nonsense requests.
        var (medic, standing) = Pair(em, at, false);
        em.System<StandingStateSystem>().Stand(standing, force: true);
        Assert.That(Needs(medic, standing, SelfTreatKind.CutOff, arm), Is.EqualTo(new[] { "patient-down" }));
        Down(em, standing);
        Assert.That(em.System<InventorySystem>().TryEquip(standing, em.SpawnEntity("ClothingUniformJumpsuitSuitBlack", at), "jumpsuit", true, true));
        Assert.That(Needs(medic, standing, SelfTreatKind.CutOff, arm), Is.EqualTo(new[] { "bare" }));
        Assert.That(Needs(medic, standing, SelfTreatKind.CutOff, chest), Is.Null, "no cutting off a chest");
        Assert.That(Needs(medic, standing, SelfTreatKind.PutOn, arm), Is.Null, "it's still on");
        Assert.That(Needs(medic, standing, SelfTreatKind.PutIn, chest, "liver"), Is.Null, "it's still in");
        Assert.That(Needs(medic, standing, SelfTreatKind.TakeOut, chest, "nonsense"), Is.Null);
        Assert.That(Needs(medic, standing, SelfTreatKind.Wrap, arm), Is.Null);

        var (surgeon, armless) = Pair(em, at, false);
        var limb = Part(em, armless, arm)!.Value;
        Assert.That(bio.FinishOperation(surgeon, armless, SelfTreatKind.CutOff, arm, "", EntityUid.Invalid, 0));
        em.DeleteEntity(limb);
        Assert.That(Needs(surgeon, armless, SelfTreatKind.PutOn, arm), Is.EqualTo(new[] { "piece" }));
        Assert.That(bio.FinishOperation(surgeon, armless, SelfTreatKind.PutOn, arm, "", Part(em, surgeon, TargetBodyPart.RightArm)!.Value, 0), Is.False, "not someone's attached right arm");
        Assert.That(Part(em, surgeon, TargetBodyPart.RightArm), Is.Not.Null);

        // Your last hand can't cut itself off, but it can cut a leg off.
        var (single, _) = Pair(em, at, true);
        Assert.That(bio.FinishOperation(single, single, SelfTreatKind.CutOff, TargetBodyPart.LeftHand, "", EntityUid.Invalid, 0));
        Assert.That(Needs(single, single, SelfTreatKind.CutOff, TargetBodyPart.RightHand), Does.Contain("hand"));
        Assert.That(Needs(single, single, SelfTreatKind.CutOff, TargetBodyPart.RightArm), Does.Contain("hand"));
        Assert.That(Needs(single, single, SelfTreatKind.CutOff, TargetBodyPart.LeftArm), Is.Empty);
        Assert.That(Needs(single, single, SelfTreatKind.CutOff, TargetBodyPart.RightLeg), Is.Empty);
    }));

    [Test]
    public Task TourniquetSavesBlood() => Run((em, bio, at) =>
    {
        var (doctor, patient) = Pair(em, at, false);
        var before = Blood(em, patient);
        Assert.That(bio.FinishOperation(doctor, patient, SelfTreatKind.CutOff, TargetBodyPart.LeftLeg, "", EntityUid.Invalid, 0));
        Assert.That(before - Blood(em, patient), Is.EqualTo(BioMonitorSystem.NoTourniquetBloodLoss).Within(0.02f));

        (doctor, patient) = Pair(em, at, false, Tools.Append("Tourniquet").ToArray());
        before = Blood(em, patient);
        Assert.That(bio.CarriedMedical(doctor, 99).Any(i => i.Prototype == "Tourniquet"));
        Assert.That(bio.FinishOperation(doctor, patient, SelfTreatKind.CutOff, TargetBodyPart.LeftLeg, "", EntityUid.Invalid, 0));
        Assert.That(Blood(em, patient), Is.EqualTo(before).Within(0.01f), "no blood lost");
        Assert.That(em.GetComponent<BloodstreamComponent>(patient).BleedAmount, Is.LessThan(0.01f), "the stump is sealed");
    });

    [Test]
    public Task SomeoneElsesLungsWorkAndTheListOffersThem() => Run((em, bio, at) =>
    {
        // The list: one line per missing thing, a hand waits for its arm, nobody misses an appendix.
        var (person, _) = Pair(em, at, true);
        List<BioMonitorFix> Missing() => bio.BuildState(person, person, BioMonitorSource.PipBoy).Fixes.Where(f => f.Problem == BioMonitorProblem.Missing).ToList();
        Assert.That(Missing(), Is.Empty);
        var liver = Organ(em, person, "liver")!.Value;
        Assert.That(bio.FinishOperation(person, person, SelfTreatKind.TakeOut, TargetBodyPart.Torso, "liver", EntityUid.Invalid, 0));
        Assert.That(bio.FinishOperation(person, person, SelfTreatKind.TakeOut, TargetBodyPart.Torso, "appendix", EntityUid.Invalid, 0));
        Assert.That(bio.FinishOperation(person, person, SelfTreatKind.CutOff, TargetBodyPart.LeftArm, "", EntityUid.Invalid, 0));
        Assert.That(Missing().Select(f => (f.Kind, f.Part, f.Name)), Is.EquivalentTo(new[]
        {
            (SelfTreatKind.PutOn, (ushort) TargetBodyPart.LeftArm, ""), (SelfTreatKind.PutIn, (ushort) TargetBodyPart.Torso, "liver"),
        }));
        Assert.That(Missing().All(f => f.Need == string.Empty && f.Item != null), "both pieces are right here");
        em.DeleteEntity(liver);
        var line = Missing().Single(f => f.Name == "liver");
        Assert.That(line.Need, Is.EqualTo("bio-monitor-op-need"));
        Assert.That(line.Needs, Is.EqualTo(new[] { "piece" }));

        // A liver from someone else fits too, the healthiest one first.
        var hurt = em.SpawnTraumaPatient(at);
        var healthy = em.SpawnTraumaPatient(at);
        var bad = Organ(em, hurt, "liver")!.Value;
        var good = Organ(em, healthy, "liver")!.Value;
        em.System<TraumaSystem>().SetOrganDamage(bad, 50);
        Assert.That(em.System<SharedBodySystem>().RemoveOrgan(bad) && em.System<SharedBodySystem>().RemoveOrgan(good));
        Assert.That(em.GetEntity(Missing().Single(f => f.Name == "liver").Item), Is.EqualTo(good));
        Assert.That(bio.FinishOperation(person, person, SelfTreatKind.PutIn, TargetBodyPart.Torso, "liver", good, 0));
        Assert.That(Organ(em, person, "liver"), Is.EqualTo(good));
    });

    [Test]
    public async Task EveryTextExists()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            foreach (var kind in new[] { "cutoff", "puton", "takeout", "putin" })
            foreach (var key in new[] { $"self-treat-title-{kind}", $"self-treat-hint-{kind}", $"self-treat-op-done-{kind}", $"self-treat-op-done-{kind}-patient", $"bio-monitor-op-{kind}", $"bio-monitor-op-{kind}-tip" })
                Assert.That(HasText(key), key);
            foreach (var need in new[] { "skill", "lie-down", "patient-down", "hand", "bare", "piece", "scalpel", "saw", "hemostat", "retractor", "cautery" })
                Assert.That(HasText($"bio-monitor-op-need-{need}"), need);
            foreach (var organ in Organs)
                Assert.That(HasText($"bio-monitor-organ-{organ}"), organ);
            foreach (var part in Limbs)
                Assert.That(HasText($"wound-infection-part-{part.ToString().ToLowerInvariant()}"), $"{part}");
            foreach (var key in new[] { "bio-monitor-op-surgery", "bio-monitor-op-surgery-tip", "bio-monitor-op-need", "bio-monitor-fix-do-puton", "bio-monitor-fix-do-putin", "self-treat-op-failed", "self-treat-surgery-done-other" })
                Assert.That(HasText(key), key);
        }));
        await pair.CleanReturnAsync();
    }

    private static bool HasText(string key) => Loc.GetString(key) != key;

    private static IEnumerable<Control> All(Control control) => control.Children.SelectMany(All).Prepend(control);

    private static object? Field(object from, string name) =>
        from.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(from);

    /// <summary>The whole way: real window on a patient, real buttons, over the network, until the arm is off and on again.</summary>
    [Test]
    public async Task RealWindowOnAPatient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var root = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
        const TargetBodyPart arm = TargetBodyPart.LeftArm;
        EntityUid doctor = default, patient = default;
        await pair.Server.WaitAssertion(() =>
        {
            (doctor, patient) = Pair(em, map.GridCoords, false);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(doctor, em.SpawnEntity("HandheldHealthAnalyzer", map.GridCoords)));
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, doctor);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitPost(() => em.System<BioMonitorSystem>().Open(doctor, patient, BioMonitorSource.Scanner));
        await pair.RunTicksSync(10);

        async Task Press(TargetBodyPart part, SelfTreatKind kind)
        {
            await pair.RunSeconds(1.5f);
            await pair.Client.WaitAssertion(() =>
            {
                var window = root.Children.OfType<BioMonitorWindow>().Single();
                All(window).OfType<BioMonitorStage>().Single().Select(part);
                var button = All(window).OfType<Button>().FirstOrDefault(b => b.Visible && b.Text == Loc.GetString($"bio-monitor-op-{kind.ToString().ToLowerInvariant()}"));
                Assert.That(button, Is.Not.Null, $"{kind} button");
                Assert.That(button!.Disabled, Is.False, $"{kind} works");
                ((System.Action<BaseButton.ButtonEventArgs>) typeof(BaseButton).GetField("OnPressed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(button)!).Invoke(null!);
            });
            await pair.RunTicksSync(10);
            await pair.Client.WaitAssertion(() =>
                Assert.That(root.Children.OfType<SelfTreatWindow>().Single().Title, Is.EqualTo(Loc.GetString($"self-treat-title-{kind.ToString().ToLowerInvariant()}"))));
        }

        // Every button and text of this part fits in the window. RP_DUMP_SCENES saves the layout, for a picture.
        async Task Fits(TargetBodyPart part, string name)
        {
            await pair.Client.WaitAssertion(() =>
            {
                var window = root.Children.OfType<BioMonitorWindow>().Single();
                All(window).OfType<BioMonitorStage>().Single().Select(part);
            });
            await pair.RunTicksSync(5);
            await pair.Client.WaitAssertion(() =>
            {
                var window = root.Children.OfType<BioMonitorWindow>().Single();
                window.Measure(new System.Numerics.Vector2(1920, 1080));
                window.Arrange(UIBox2.FromDimensions(System.Numerics.Vector2.Zero, window.SetSize));
                var buttons = All(window).OfType<Button>().Where(b => b.VisibleInTree && b.Text is { Length: > 0 }).ToList();
                Assert.That(buttons.Count(b => b.Text == Loc.GetString("bio-monitor-op-takeout")), Is.EqualTo(part == TargetBodyPart.Torso ? 6 : 0), "one per organ");
                Assert.Multiple(() =>
                {
                    foreach (var button in buttons)
                    {
                        Assert.That(button.Label.DesiredSize.X, Is.LessThanOrEqualTo(button.Size.X), $"{name}: text fits: {button.Text}");
                        Assert.That(button.GlobalPosition.X + button.Size.X, Is.LessThanOrEqualTo(window.GlobalPosition.X + window.Size.X), $"{name}: inside the window: {button.Text}");
                    }
                });

                if (System.Environment.GetEnvironmentVariable("RP_DUMP_SCENES") is not { Length: > 0 } dump)
                    return;
                System.IO.Directory.CreateDirectory(dump);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dump, $"patient-{name}.json"), System.Text.Json.JsonSerializer.Serialize(All(window).Where(c => c.VisibleInTree).Select(c => new
                {
                    Type = c.GetType().Name, c.GlobalPosition.X, c.GlobalPosition.Y, W = c.Size.X, H = c.Size.Y,
                    Text = (c as Label)?.Text ?? (c as RichTextLabel)?.GetMessage(), Color = (c as Label)?.FontColorOverride?.ToHex(),
                    Disabled = (c as Button)?.Disabled ?? false,
                })));
            });
        }

        async Task Win(float seconds)
        {
            await pair.RunSeconds(seconds);
            await pair.Client.WaitPost(() => ((System.Action<float>) Field(root.Children.OfType<SelfTreatWindow>().Single(), "OnDone")!).Invoke(0f));
            await pair.RunTicksSync(10);
        }

        // Finished in no time: doesn't count.
        await Press(arm, SelfTreatKind.CutOff);
        await Win(0.5f);
        await pair.Server.WaitAssertion(() => Assert.That(Part(em, patient, arm), Is.Not.Null, "too fast to be real"));

        // The patient gets up: it stops.
        await Press(arm, SelfTreatKind.CutOff);
        await pair.Server.WaitPost(() => em.System<StandingStateSystem>().Stand(patient, force: true));
        await pair.RunSeconds(1.5f);
        await pair.Client.WaitAssertion(() => Assert.That(root.Children.OfType<SelfTreatWindow>(), Is.Empty, "stopped"));
        await pair.Server.WaitPost(() => Down(em, patient));

        await Press(arm, SelfTreatKind.CutOff);
        await Win(5.5f);
        await pair.Server.WaitAssertion(() => Assert.That(Part(em, patient, arm), Is.Null, "off"));
        await Press(arm, SelfTreatKind.PutOn);
        await Win(4.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Part(em, patient, arm), Is.Not.Null, "on again");
            Assert.That(Part(em, patient, TargetBodyPart.LeftHand), Is.Not.Null, "with the hand");
        });

        await Fits(TargetBodyPart.Torso, "torso");
        await Fits(TargetBodyPart.LeftArm, "arm");
        await pair.Server.WaitPost(() => em.System<StandingStateSystem>().Stand(patient, force: true));
        await pair.RunSeconds(1.5f);
        await Fits(TargetBodyPart.Torso, "torso-standing");
        await pair.Server.WaitPost(() => Down(em, patient));

        await Press(TargetBodyPart.Head, SelfTreatKind.TakeOut);
        await Win(5.5f);
        await pair.Server.WaitAssertion(() => Assert.That(Organ(em, patient, "brain") == null || Organ(em, patient, "eyes") == null, "the first organ on the list is out"));
        await pair.CleanReturnAsync();
    }
}
