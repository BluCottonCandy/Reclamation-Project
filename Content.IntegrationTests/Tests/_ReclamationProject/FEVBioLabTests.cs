using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.FEV;

using Content.Server.Paper;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - Institute bio-lab: dispenser + ChemMaster on one beaker, recipe book, helper, auto-make.
[TestFixture]
public sealed class FEVBioLabTests
{
    private static Entity<SolutionComponent> LoadBeaker(IEntityManager em, EntityUid lab, Robust.Shared.Map.EntityCoordinates at,
        params (string Id, float Amount)[] reagents)
    {
        var solutions = em.System<SharedSolutionContainerSystem>();
        var beaker = em.SpawnEntity("LargeBeaker", at);
        Assert.That(solutions.TryGetSolution(beaker, "beaker", out var ent, out _));
        foreach (var (id, amount) in reagents)
            solutions.TryAddReagent(ent!.Value, id, amount, out _);
        Assert.That(em.System<ItemSlotsSystem>().TryInsert(lab, "beakerSlot", beaker, null), "beaker goes in the shared slot");
        return ent!.Value;
    }

    [Test]
    public async Task OneMachineHasEverything()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var lab = em.SpawnEntity("RPInstituteBioLab", map.GridCoords);
            Assert.That(em.HasComponent<ReagentDispenserComponent>(lab), "dispenser");
            Assert.That(em.HasComponent<ChemMasterComponent>(lab), "ChemMaster");
            Assert.That(em.HasComponent<ReactionMixerComponent>(lab), "mixer");
            Assert.That(em.HasComponent<FEVBioLabComponent>(lab), "heater + recipe book");

            LoadBeaker(em, lab, map.GridCoords, ("Water", 10));
            var bio = em.System<FEVBioLabSystem>();
            Assert.That(bio.Beaker((lab, em.GetComponent<FEVBioLabComponent>(lab))), Is.Not.Null, "lab sees the beaker");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BookWritesDownWhatYouMake()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<FEVBioLabSystem>();
            var labUid = em.SpawnEntity("RPInstituteBioLab", map.GridCoords);
            var lab = (labUid, em.GetComponent<FEVBioLabComponent>(labUid));
            var book = em.SpawnEntity("BookBase", map.GridCoords);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(labUid, "recipeBook", book, null), "book goes in");

            var beaker = LoadBeaker(em, labUid, map.GridCoords,
                ("Phalanximine", 2), ("Cryoxadone", 1), ("Arithrazine", 1), ("Uranium", 1), ("Plasma", 1));
            bio.TrackReactions(lab); // what was there before

            bio.SetTarget(lab, 420); // heat: Gene Mender reacts
            Assert.That(beaker.Comp.Solution.GetTotalPrototypeQuantity("GeneMender"), Is.GreaterThan(FixedPoint2.Zero), "made Gene Mender");

            bio.TrackReactions(lab);
            Assert.That(bio.KnownRecipes(lab).Any(r => r.ID == "GeneMender"), "book now knows Gene Mender");
            Assert.That(em.GetComponent<PaperComponent>(book).PaperContent, Does.Contain("K"), "book has the written recipe");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HandWrittenRecipesCount()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<FEVBioLabSystem>();
            var labUid = em.SpawnEntity("RPInstituteBioLab", map.GridCoords);
            var lab = (labUid, em.GetComponent<FEVBioLabComponent>(labUid));

            string Name(string id) => proto.Index<ReagentPrototype>(id).LocalizedName;
            var paper = em.SpawnEntity("Paper", map.GridCoords);
            em.System<PaperSystem>().SetContent(paper,
                $"my notes: {Name("FEVCurling13")} = 4 {Name("MagicViralBase")}, 4 {Name("UnstableMutagen")}, " +
                $"1 {Name("Lexorin")}, some {Name("Uranium")} and {Name("Plasma")}, hot");
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(labUid, "recipeBook", paper, null), "paper goes in");

            Assert.That(bio.KnownRecipes(lab).Any(r => r.ID == "FEVCurling13"), "a correct hand-written recipe counts");
            Assert.That(bio.KnownRecipes(lab).Any(r => r.ID == "FEVCure"), Is.False, "recipes that aren't written don't count");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HelperAndAutoMakeChain()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<FEVBioLabSystem>();
            var labUid = em.SpawnEntity("RPInstituteBioLab", map.GridCoords);
            var lab = (labUid, em.GetComponent<FEVBioLabComponent>(labUid));
            var book = em.SpawnEntity("BookBase", map.GridCoords);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(labUid, "recipeBook", book, null));
            foreach (var id in new[] { "FEVWeakenedVirus", "GeneMender", "FEVCure" })
                bio.WriteRecipe(lab, proto.Index<ReactionPrototype>(id));
            Assert.That(bio.KnownRecipes(lab).Count, Is.GreaterThanOrEqualTo(3), "three recipes in the book");

            var beaker = LoadBeaker(em, labUid, map.GridCoords,
                ("MagicViralBase", 4), ("Hyronalin", 1),
                ("Phalanximine", 2), ("Cryoxadone", 1), ("Arithrazine", 2),
                ("Uranium", 1), ("Plasma", 1));

            Assert.That(bio.Makeable(lab).Any(r => r.ID == "FEVWeakenedVirus"), "helper: Weakened Virus can be made");

            var steps = bio.PlanSteps(lab, "FEVCure");
            Assert.That(steps, Has.Count.EqualTo(3), "Weakened Virus, Gene Mender, then the Cure");
            Assert.That(steps.Last(), Is.EqualTo("FEVCure"));

            bio.StartAutoMake(lab, null, "FEVCure");
            for (var i = 0; i < 3; i++)
                bio.RunAutoStep(lab);

            Assert.That(beaker.Comp.Solution.GetTotalPrototypeQuantity("FEVCure"), Is.GreaterThan(FixedPoint2.Zero), "auto-make made the FEV Cure");
        });

        await pair.CleanReturnAsync();
    }
}
