using System.Collections.Generic;
using System.Linq;
using Content.Server._Misfits.Disease;
using Content.Server.EntityEffects.Effects;
using Content.Server.Radiation.Systems;
using Content.Shared._Misfits.Disease.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.EntityEffects;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class GlowingGhoulRadiationTest
{
    [Test]
    public async Task RadiationFromFoodWaterAndAttacks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var ghoul = em.SpawnEntity("N14MobGhoulGlowing", map.GridCoords);
            var leader = em.SpawnEntity("ReclamationExpeditionGlowingLeader", map.GridCoords);
            var damage = em.System<DamageableSystem>();
            var health = em.GetComponent<DamageableComponent>(ghoul).Damage.DamageDict;
            damage.TryChangeDamage(ghoul, new DamageSpecifier { DamageDict = { ["Blunt"] = 20 } },
                ignoreResistances: true, doPartDamage: false);
            Assert.That(health["Blunt"], Is.EqualTo(FixedPoint2.New(20)));
            var beforeExposure = new RefreshMovementSpeedModifiersEvent();
            em.EventBus.RaiseLocalEvent(ghoul, beforeExposure);
            em.System<RadiationSystem>().IrradiateEntity(ghoul, 4, 1);
            Assert.That(health["Blunt"], Is.LessThan(FixedPoint2.New(20)), "Radiation should still heal injuries.");
            Assert.That(health["Radiation"], Is.EqualTo(FixedPoint2.Zero));
            var duringExposure = new RefreshMovementSpeedModifiersEvent();
            em.EventBus.RaiseLocalEvent(ghoul, duringExposure);
            Assert.That(duringExposure.WalkSpeedModifier, Is.EqualTo(beforeExposure.WalkSpeedModifier));

            foreach (var reagent in new[] { "N14UncookedAnimalProteinsRad", "WaterIrradiated" })
            {
                var effects = prototypes.Index<ReagentPrototype>(reagent).Metabolisms!["Poison"].Effects
                    .OfType<HealthChange>()
                    .Where(effect => effect.Damage.DamageDict.GetValueOrDefault("Radiation") > FixedPoint2.Zero)
                    .ToArray();
                Assert.That(effects, Is.Not.Empty, reagent);
                var poison = health["Poison"];
                foreach (var effect in effects)
                    effect.Effect(new EntityEffectBaseArgs(ghoul, em));
                Assert.That(health["Radiation"], Is.EqualTo(FixedPoint2.Zero), reagent);
                Assert.That(health["Poison"], Is.GreaterThan(poison), reagent);
            }

            var attack = new DamageSpecifier { DamageDict = { ["Radiation"] = 4, ["Piercing"] = 10 } };
            foreach (var target in new[] { ghoul, leader })
            {
                damage.TryChangeDamage(target, attack, ignoreResistances: true, doPartDamage: false);
                var hits = em.GetComponent<DamageableComponent>(target).Damage.DamageDict;
                Assert.That(hits["Radiation"], Is.EqualTo(FixedPoint2.Zero));
                Assert.That(hits["Piercing"], Is.GreaterThan(FixedPoint2.Zero));
            }
            Assert.That(attack.DamageDict.Count, Is.EqualTo(2));
            Assert.That(attack.DamageDict["Radiation"], Is.EqualTo(FixedPoint2.New(4)));
            Assert.That(attack.DamageDict["Piercing"], Is.EqualTo(FixedPoint2.New(10)));
            em.DeleteEntity(ghoul);
            em.DeleteEntity(leader);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ImmunityFollowsSpeciesChanges()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnEntity("MobHuman", map.GridCoords);
            var species = em.System<SharedHumanoidAppearanceSystem>();
            var damage = em.System<DamageableSystem>();
            var disease = em.System<DiseaseSystem>();
            var carrier = em.EnsureComponent<DiseaseCarrierComponent>(patient);
            var dose = new DamageSpecifier { DamageDict = { ["Radiation"] = 5 } };
            var health = em.GetComponent<DamageableComponent>(patient).Damage.DamageDict;

            species.SetSpecies(patient, "GhoulGlowing");
            damage.TryChangeDamage(patient, dose, ignoreResistances: true);
            disease.AddDisease(patient, "RadFlu");
            Assert.That(health["Radiation"], Is.EqualTo(FixedPoint2.Zero));
            Assert.That(carrier.Diseases.ContainsKey("RadFlu"), Is.False);

            species.SetSpecies(patient, "Human");
            damage.TryChangeDamage(patient, dose, ignoreResistances: true, doPartDamage: false);
            disease.AddDisease(patient, "RadFlu");
            Assert.That(health["Radiation"], Is.EqualTo(FixedPoint2.New(5)));
            Assert.That(carrier.Diseases.ContainsKey("RadFlu"), Is.True);
            em.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }
}
