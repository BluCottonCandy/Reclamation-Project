using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>The Institute bio-lab and the ChemMaster 4000 must move reagents from the beaker into their buffer (it used to have 0 room).</summary>
[TestFixture]
public sealed class BioLabChemMasterTest
{
    [TestCase("RPInstituteBioLab")]
    [TestCase("ChemMaster")]
    public async Task TransferIntoBuffer(string machine)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var sol = entMan.System<SolutionContainerSystem>();
        var slots = entMan.System<ItemSlotsSystem>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var lab = entMan.SpawnEntity(machine, map.GridCoords);
            var beaker = entMan.SpawnEntity("LargeBeaker", map.GridCoords);
            Assert.That(sol.TryGetFitsInDispenser(beaker, out var bSoln, out _));
            sol.TryAddReagent(bSoln!.Value, "UnstableMutagen", FixedPoint2.New(90), out _);
            Assert.That(slots.TryInsert(lab, SharedChemMaster.InputSlotName, beaker, null), "beaker into slot");

            Assert.That(sol.TryGetSolution(lab, SharedChemMaster.BufferSolutionName, out _, out var buffer), "has buffer");
            TestContext.Out.WriteLine($"buffer max {buffer!.MaxVolume}, avail {buffer.AvailableVolume}");

            var msg = new ChemMasterReagentAmountButtonMessage(new ReagentId("UnstableMutagen", null), 20, false, false);
            entMan.EventBus.RaiseLocalEvent(lab, msg);
            TestContext.Out.WriteLine($"buffer now {buffer.Volume}");
            Assert.That(buffer.Volume, Is.EqualTo(FixedPoint2.New(20)));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The bio-lab has no power hookup; its Mix button used to say "No power!" and never mix.</summary>
    [Test]
    public async Task BioLabMixes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var sol = entMan.System<SolutionContainerSystem>();
        var slots = entMan.System<ItemSlotsSystem>();
        var mixer = entMan.System<SharedSolutionContainerMixerSystem>();
        var map = await pair.CreateTestMap();
        EntityUid lab = default;
        Entity<SolutionComponent>? soln = null;

        await server.WaitAssertion(() =>
        {
            lab = entMan.SpawnEntity("RPInstituteBioLab", map.GridCoords);
            var beaker = entMan.SpawnEntity("LargeBeaker", map.GridCoords);
            Assert.That(sol.TryGetFitsInDispenser(beaker, out soln, out _));
            // Heat first so nothing reacts early, then add the FEV super mutant strain ingredients.
            sol.SetTemperature(soln!.Value, 420);
            sol.TryAddReagent(soln.Value, "Uranium", FixedPoint2.New(1), out _);
            sol.TryAddReagent(soln.Value, "Plasma", FixedPoint2.New(1), out _);
            sol.TryAddReagent(soln.Value, "Desoxyephedrine", FixedPoint2.New(1), out _);
            sol.TryAddReagent(soln.Value, "UnstableMutagen", FixedPoint2.New(4), out _);
            sol.TryAddReagent(soln.Value, "MagicViralBase", FixedPoint2.New(4), out _);
            Assert.That(soln.Value.Comp.Solution.GetTotalPrototypeQuantity("FEVSuperMutantStrain"), Is.EqualTo(FixedPoint2.Zero), "should not react before mixing");
            Assert.That(slots.TryInsert(lab, SharedChemMaster.InputSlotName, beaker, null), "beaker into slot");

            var comp = entMan.GetComponent<SolutionContainerMixerComponent>(lab);
            mixer.TryStartMix((lab, comp), null);
            Assert.That(comp.Mixing, "bio-lab should start mixing without a power hookup");
        });

        await pair.RunSeconds(12);

        await server.WaitAssertion(() =>
        {
            Assert.That(soln!.Value.Comp.Solution.GetTotalPrototypeQuantity("FEVSuperMutantStrain"), Is.GreaterThan(FixedPoint2.Zero), "mixing should make the strain");
        });
        await pair.CleanReturnAsync();
    }
}
