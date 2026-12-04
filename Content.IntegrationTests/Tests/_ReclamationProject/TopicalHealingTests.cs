using System.Linq;
using Content.Server._ReclamationProject.Medical;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Medical.Components;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class TopicalHealingTests
{
    [TestCase(0, false, 10)] // The selected arm is the only injury.
    [TestCase(3, false, 8)]  // Two applications heal the body, then the stack stops.
    [TestCase(3, true, 10)]  // Another treatment finishes before the ointment.
    public async Task OintmentIsSpentOnlyWhileItCanHeal(int bodyDamage, bool healDuringUse, int expectedCount)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var damage = em.System<DamageableSystem>();
        EntityUid patient = default, arm = default, ointment = default;
        await pair.Server.WaitAssertion(() =>
        {
            patient = em.SpawnTraumaPatient(map.GridCoords);
            var medic = em.SpawnEntity("MobHuman", map.GridCoords);
            var body = em.System<SharedBodySystem>();
            arm = body.GetBodyChildrenOfType(patient, BodyPartType.Arm, symmetry: BodyPartSymmetry.Left).First().Id;
            damage.TryChangeDamage(arm, new DamageSpecifier { DamageDict = new() { ["Blunt"] = 20 } }, true);
            em.GetComponent<TargetingComponent>(medic).Target = TargetBodyPart.LeftArm;
            if (bodyDamage > 0)
                damage.TryChangeDamage(patient, new DamageSpecifier { DamageDict = new() { ["Blunt"] = bodyDamage } }, true, doPartDamage: false);

            ointment = em.SpawnEntity("N14Ointment10", map.GridCoords);
            em.GetComponent<HealingComponent>(ointment).Delay = 0.25f;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(medic, ointment), Is.True);
            var use = new AfterInteractEvent(medic, ointment, patient, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(ointment, use);
            Assert.That(use.Handled, Is.EqualTo(bodyDamage > 0));
            if (healDuringUse)
                damage.TryChangeDamage(patient, new DamageSpecifier { DamageDict = new() { ["Blunt"] = -bodyDamage } }, true, doPartDamage: false);
        });

        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<StackComponent>(ointment).Count, Is.EqualTo(expectedCount));
            Assert.That(em.GetComponent<DamageableComponent>(patient).Damage.DamageDict["Blunt"].Float(), Is.Zero);
            Assert.That(em.GetComponent<DamageableComponent>(arm).TotalDamage.Float(), Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DirtyGauzeCannotTreatItsOwnPoisonSideEffectButCanStopBleeding()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var gauze = em.SpawnEntity("N14DirtyGauze10", map.GridCoords);
            em.GetComponent<HealingComponent>(gauze).Delay = 0;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(patient, gauze), Is.True);
            var stack = em.GetComponent<StackComponent>(gauze);
            var damage = em.GetComponent<DamageableComponent>(patient);

            var healthyUse = new UseInHandEvent(patient);
            em.EventBus.RaiseLocalEvent(gauze, healthyUse);
            Assert.That(healthyUse.Handled, Is.False);
            Assert.That(stack.Count, Is.EqualTo(10));
            Assert.That(damage.TotalDamage.Float(), Is.Zero);

            em.System<BloodstreamSystem>().TryModifyBleedAmount(patient, 3);
            em.EventBus.RaiseLocalEvent(gauze, new UseInHandEvent(patient));
            Assert.That(stack.Count, Is.EqualTo(9));
            Assert.That(em.GetComponent<BloodstreamComponent>(patient).BleedAmount, Is.Zero);
            var poison = damage.Damage.DamageDict["Poison"];
            Assert.That(poison.Float(), Is.Positive);
            var poisonOnly = new UseInHandEvent(patient);
            em.EventBus.RaiseLocalEvent(gauze, poisonOnly);
            Assert.That(poisonOnly.Handled, Is.False);
            Assert.That(stack.Count, Is.EqualTo(9));
            Assert.That(damage.Damage.DamageDict["Poison"], Is.EqualTo(poison));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BloodPackTreatsPartialBloodLossAndInternalBleedingAtFullBodyHealth()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var pack = em.SpawnEntity("Bloodpack", map.GridCoords);
            em.GetComponent<HealingComponent>(pack).Delay = 0;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(patient, pack), Is.True);
            var stack = em.GetComponent<StackComponent>(pack);
            em.System<BloodstreamSystem>().TryModifyBloodLevel(patient, -5, createPuddle: false);
            em.EventBus.RaiseLocalEvent(pack, new UseInHandEvent(patient));
            Assert.That(stack.Count, Is.EqualTo(9));
            em.EventBus.RaiseLocalEvent(pack, new UseInHandEvent(patient));
            Assert.That(stack.Count, Is.EqualTo(9), "A full bloodstream needs no refill.");

            em.System<TraumaSystem>().AddInternalBleeding(patient, 1);
            em.EventBus.RaiseLocalEvent(pack, new UseInHandEvent(patient));
            Assert.That(stack.Count, Is.EqualTo(8));
            Assert.That(em.GetComponent<TraumaBodyComponent>(patient).InternalBleeding, Is.InRange(0.01f, 0.99f));
        });
        await pair.CleanReturnAsync();
    }
}
