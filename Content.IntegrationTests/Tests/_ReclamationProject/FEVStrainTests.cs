using System.Collections.Generic;
using System.Linq;
using Content.Server._Misfits.Disease;
using Content.Server._ReclamationProject.FEV;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._Misfits.Disease.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - FEV strains: bio-lab-only recipes, Curling-13, Healing on the dead, the FEV Cure and Gene Mender.
[TestFixture]
public sealed class FEVStrainTests
{
    [Test]
    public async Task StrainsOnlyReactInTheBioLab()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var solutions = em.System<SharedSolutionContainerSystem>();

        await server.WaitAssertion(() =>
        {
            Entity<SolutionComponent>? PrepBeaker(out Solution sol)
            {
                var beaker = em.SpawnEntity("LargeBeaker", map.GridCoords);
                Assert.That(solutions.TryGetSolution(beaker, "beaker", out var ent, out var s));
                solutions.TryAddReagent(ent!.Value, "Uranium", 1, out _);
                solutions.TryAddReagent(ent.Value, "Plasma", 1, out _);
                solutions.TryAddReagent(ent.Value, "MagicViralBase", 4, out _);
                solutions.TryAddReagent(ent.Value, "UnstableMutagen", 4, out _);
                solutions.TryAddReagent(ent.Value, "Lexorin", 1, out _);
                solutions.SetTemperature(ent.Value, 425);
                sol = s!;
                return ent;
            }

            // A normal beaker: nothing happens.
            PrepBeaker(out var plain);
            Assert.That(plain.GetTotalPrototypeQuantity("FEVCurling13"), Is.EqualTo(FixedPoint2.Zero), "no Curling-13 outside the bio-lab");

            // Mixed by the bio-lab: it reacts.
            var lab = em.SpawnEntity("RPInstituteBioLab", map.GridCoords);
            var mixer = em.GetComponent<ReactionMixerComponent>(lab);
            var labEnt = PrepBeaker(out var labSol);
            solutions.UpdateChemicals(labEnt!.Value, true, mixer);
            Assert.That(labSol.GetTotalPrototypeQuantity("FEVCurling13"), Is.EqualTo(FixedPoint2.New(2)), "bio-lab makes Curling-13");
            Assert.That(labSol.GetTotalPrototypeQuantity("Uranium"), Is.EqualTo(FixedPoint2.New(1)), "uranium kept");
            Assert.That(labSol.GetTotalPrototypeQuantity("Plasma"), Is.EqualTo(FixedPoint2.New(1)), "plasma kept");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CurlingHurtsMutantsMore()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var fev = em.System<FEVStrainSystem>();
            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            var mutant = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(mutant, "SuperMutant");

            fev.Exposure(human, FEVStrain.Curling13, 1);
            fev.Exposure(mutant, FEVStrain.Curling13, 1);

            var h = em.GetComponent<DamageableComponent>(human).Damage.DamageDict.GetValueOrDefault("Cellular");
            var m = em.GetComponent<DamageableComponent>(mutant).Damage.DamageDict.GetValueOrDefault("Cellular");
            Assert.That(h, Is.EqualTo(FixedPoint2.New(2.5)), "2.5 Cellular per 1u on a human");
            Assert.That(m, Is.EqualTo(FixedPoint2.New(10)), "4x on a mutant");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HealingStrainHealsTheDeadButDoesNotRevive()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid body = default;

        await server.WaitAssertion(() =>
        {
            body = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<DamageableSystem>().TryChangeDamage(body, new DamageSpecifier { DamageDict = { ["Blunt"] = 400 } }, true);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var mob = em.System<MobStateSystem>();
            Assert.That(mob.IsDead(body), "body is dead first");

            em.System<FEVStrainSystem>().Exposure(body, FEVStrain.Healing, FEVStrainSystem.DoseSize);

            Assert.That(em.GetComponent<DamageableComponent>(body).TotalDamage, Is.EqualTo(FixedPoint2.Zero), "body fully healed");
            Assert.That(mob.IsDead(body), "still dead: healing does not revive");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CureFlushesStrainsAndEndsSickness()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var person = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<DiseaseSystem>().AddDisease(person, FEVStrainSystem.Sickness);
            Assert.That(em.GetComponent<DiseaseCarrierComponent>(person).Diseases.ContainsKey(FEVStrainSystem.Sickness), "sick first");

            Assert.That(em.System<BloodstreamSystem>().TryAddToChemicals(person, new Solution("FEVMutationStrain", 10)));

            em.System<FEVStrainSystem>().Cure(person);

            Assert.That(em.GetComponent<DiseaseCarrierComponent>(person).Diseases.ContainsKey(FEVStrainSystem.Sickness), Is.False, "sickness cured");

            var blood = em.GetComponent<BloodstreamComponent>(person);
            var solutions = em.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.ResolveSolution(person, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var chems));
            Assert.That(chems!.GetTotalPrototypeQuantity("FEVMutationStrain"), Is.EqualTo(FixedPoint2.Zero), "strain flushed");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GeneMenderWorksOnTheDead()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid body = default;

        await server.WaitAssertion(() =>
        {
            body = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<DamageableSystem>().TryChangeDamage(body,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 300, ["Cellular"] = 40 } }, true);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(em.System<MobStateSystem>().IsDead(body), "body is dead first");
            Assert.That(em.System<BloodstreamSystem>().TryAddToChemicals(body, new Solution("GeneMender", 10)));
        });

        await pair.RunSeconds(6);

        await server.WaitAssertion(() =>
        {
            var cellular = em.GetComponent<DamageableComponent>(body).Damage.DamageDict.GetValueOrDefault("Cellular");
            Assert.That(cellular, Is.LessThan(FixedPoint2.New(40)), "Gene Mender healed Cellular on a dead body");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Every FEV reagent has its own 20u vial in the spawn menu, and the vial box holds one of each.</summary>
    [Test]
    public async Task EveryFEVReagentHasA20uVial()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();

        var reagents = new[]
        {
            "MagicViralBase", "FEVSuperMutantStrain", "FEVMutationStrain", "FEVCurling13", "FEVHealingStrain",
            "FEVSicknessStrain", "FEVShapeshifterStrain", "FEVDecayStrain", "FEVWeakenedVirus", "FEVCure", "GeneMender", "MagicFEVPsiSerum",
        };

        await server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            foreach (var reagent in reagents)
            {
                var vial = em.SpawnEntity($"RPVial{reagent}", map.GridCoords);
                Assert.That(solutions.TryGetSolution(vial, "beaker", out _, out var solution), reagent);
                Assert.That(solution!.MaxVolume, Is.EqualTo(FixedPoint2.New(20)), $"{reagent} vial holds 20u");
                Assert.That(solution.GetTotalPrototypeQuantity(reagent), Is.EqualTo(FixedPoint2.New(20)), $"{reagent} vial is full");
            }

            var box = em.SpawnEntity("RPFEVVialBox", map.GridCoords);
            Assert.That(em.GetComponent<Content.Shared.Storage.StorageComponent>(box).Container.ContainedEntities, Has.Count.EqualTo(reagents.Length));
        });

        await pair.CleanReturnAsync();
    }
}
