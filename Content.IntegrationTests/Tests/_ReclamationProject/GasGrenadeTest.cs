// #Reclamation Project - the FEV decay strain and the refillable gas grenade (user, 2026-12-27).
using System.Collections.Generic;
using System.Numerics;
using Content.Server._ReclamationProject.FEV;
using Content.Server.Body.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._ReclamationProject.Letters;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Damage;
using Content.Shared.Explosion.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Content.Server._ReclamationProject.Bombs;
using Content.Shared._ReclamationProject.Bombs;
using Robust.Shared.Map.Components;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class GasGrenadeTest
{
    private const string Strain = "FEVDecayStrain";

    [Test]
    public async Task OnlyTheBioLabMakesIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            foreach (var inLab in new[] { false, true })
            {
                var beaker = em.SpawnEntity("LargeBeaker", map.GridCoords);
                Assert.That(solutions.TryGetSolution(beaker, "beaker", out var ent, out var solution));
                foreach (var (reagent, amount) in new[] { ("Uranium", 1), ("Plasma", 1), ("MagicViralBase", 4), ("UnstableMutagen", 4), ("Radium", 1) })
                    solutions.TryAddReagent(ent!.Value, reagent, amount, out _);
                solutions.SetTemperature(ent!.Value, 395);
                if (inLab)
                    solutions.UpdateChemicals(ent.Value, true, em.GetComponent<ReactionMixerComponent>(em.SpawnEntity("RPInstituteBioLab", map.GridCoords)));
                Assert.That(solution!.GetTotalPrototypeQuantity(Strain), Is.EqualTo(FixedPoint2.New(inLab ? 3 : 0)), $"in the lab: {inLab}");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Poured from vials, thrown from the hand or hidden in a parcel: whoever breathes it takes genetic damage.</summary>
    [TestCase("ground")]
    [TestCase("ReclamationLetter")]
    [TestCase("ReclamationParcel")]
    public async Task TheGasDoesGeneticDamage(string where)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid person = default, masked = default, grenade = default, far = default;
        await pair.Server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            person = em.SpawnEntity("MobHuman", map.GridCoords);
            masked = em.SpawnEntity("MobHuman", map.GridCoords);
            far = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(50, 0)));
            Assert.That(em.System<InventorySystem>().TryEquip(masked, em.SpawnEntity("ClothingMaskGas", map.GridCoords), "mask", true, true));
            Assert.That(em.System<SmokeSystem>().IsInhalationBlocked(masked));

            grenade = em.SpawnEntity("ReclamationGasGrenade", map.GridCoords);
            Assert.That(solutions.TryGetRefillableSolution(grenade, out var gas, out var solution));
            foreach (var _ in new[] { 1, 2, 3 })
            {
                var vial = em.SpawnEntity("RPVialFEVDecayStrain", map.GridCoords);
                Assert.That(solutions.TryGetSolution(vial, "beaker", out var from, out var content));
                Assert.That(solutions.TryAddSolution(gas!.Value, solutions.SplitSolution(from!.Value, content!.Volume)));
            }

            Assert.That(solution!.Volume, Is.EqualTo(FixedPoint2.New(60)), "three vials fill it");
            em.System<TriggerSystem>().StartTimer((grenade, em.GetComponent<OnUseTimerTriggerComponent>(grenade)), person);
            if (where == "ground")
                return;
            var box = em.SpawnEntity(where, map.GridCoords);
            Assert.That(em.System<SharedStorageSystem>().Insert(box, grenade, out _, playSound: false));

            // Sealed it holds the fuse, so it can be posted; tearing it open sets it off (user, 2026-12-27).
            var letter = (box, em.GetComponent<LetterComponent>(box));
            em.System<LetterSystem>().SetState(letter, LetterState.Sealed);
            Assert.That(em.HasComponent<HeldFuseComponent>(grenade), "sealed: the fuse waits");
            em.System<LetterSystem>().SetState(letter, LetterState.Torn);
            Assert.That(em.HasComponent<HeldFuseComponent>(grenade), Is.False, "torn open: it runs again");
        });

        await pair.RunSeconds(5);
        Assert.That(em.EntityExists(grenade), Is.False, "it went off");
        Assert.That(em.Count<SmokeComponent>(), Is.GreaterThan(0), "there is a cloud");
        await pair.RunSeconds(8);
        await pair.Server.WaitAssertion(() =>
        {
            FixedPoint2 Genetic(EntityUid uid) => em.GetComponent<DamageableComponent>(uid).Damage.DamageDict.GetValueOrDefault("Cellular");
            TestContext.Out.WriteLine($"genetic damage after 8 seconds: {Genetic(person)}");
            Assert.Multiple(() =>
            {
                Assert.That(Genetic(person), Is.GreaterThan(FixedPoint2.New(5)), "breathed it");
                Assert.That(Genetic(masked), Is.EqualTo(FixedPoint2.Zero), "the gas mask stops it");
                Assert.That(Genetic(far), Is.EqualTo(FixedPoint2.Zero), "too far away");
            });

            em.System<FEVStrainSystem>().Cure(person);
            var blood = em.GetComponent<BloodstreamComponent>(person);
            Assert.That(em.System<SharedSolutionContainerSystem>().ResolveSolution(person, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var chems));
            Assert.That(chems!.GetTotalPrototypeQuantity(Strain), Is.EqualTo(FixedPoint2.Zero), "the FEV Cure flushes it");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The grenades made with two beakers can spread it too. Smoke grenades work from inside a letter as well.</summary>
    [Test]
    public async Task ItSurvivesHomemadeSmoke()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            var beaker = em.SpawnEntity("LargeBeaker", map.GridCoords);
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out var ent, out _));
            var mix = new Solution();
            foreach (var reagent in new[] { Strain, "Phosphorus", "Potassium", "Sugar" })
                mix.AddReagent(reagent, 20);
            solutions.TryAddSolution(ent!.Value, mix);
        });
        await pair.RunTicksSync(3);
        await pair.Server.WaitAssertion(() =>
        {
            var found = false;
            var query = em.EntityQueryEnumerator<SmokeComponent>();
            while (query.MoveNext(out var uid, out var smoke))
                found |= em.System<SharedSolutionContainerSystem>().TryGetSolution(uid, SmokeComponent.SolutionName, out _, out var gas)
                         && gas.GetTotalPrototypeQuantity(Strain) > FixedPoint2.Zero;
            Assert.That(found, "the strain is in the cloud");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SmokeGrenadesWorkInsideALetter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var letter = em.SpawnEntity("ReclamationLetter", map.GridCoords);
            var smoke = em.SpawnEntity("SmokeGrenade", map.GridCoords);
            Assert.That(em.System<SharedStorageSystem>().Insert(letter, smoke, out _, playSound: false));
            em.System<TriggerSystem>().Trigger(smoke);
        });
        await pair.RunTicksSync(3);
        Assert.That(em.Count<SmokeComponent>(), Is.GreaterThan(0));
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Institute gas creeps under a closed door; ordinary smoke does not (user, 2026-12-27). Walls still stop it.
    /// </summary>
    [Test]
    public async Task TheGasGetsPastClosedDoors()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                    maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            }

            // A shut airlock one tile east, and a solid wall one tile west.
            em.SpawnEntity("AirlockGlass", map.GridCoords.Offset(new Vector2(1, 0)));
            em.SpawnEntity("WallSolid", map.GridCoords.Offset(new Vector2(-1, 0)));

            var spreader = em.System<Content.Server.Spreader.SpreaderSystem>();
            int Reach(string proto)
            {
                var cloud = em.SpawnEntity(proto, map.GridCoords);
                spreader.GetNeighbors(cloud, em.GetComponent<TransformComponent>(cloud), "Smoke",
                    out var free, out _, out _,
                    em.HasComponent<SeepsThroughDoorsComponent>(cloud));
                var reach = free.Count;
                em.DeleteEntity(cloud);
                return reach;
            }

            var plain = Reach("Smoke");
            var ours = Reach(FissionChargeSystem.InstituteGas);
            TestContext.Out.WriteLine($"plain smoke reaches {plain} tiles, Institute gas {ours}");
            Assert.That(ours, Is.GreaterThan(plain), "the gas gets past the door, plain smoke does not");
        });
        await pair.CleanReturnAsync();
    }
}
