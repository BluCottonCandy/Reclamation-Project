// #Reclamation Project - hostage hold, the injector hand's inventory and chameleon hidden layers
using System.Linq;
using Content.Server._ReclamationProject.Hostage;
using Content.Server.Clothing.Systems;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class HostageTests
{
    private static (EntityUid holder, EntityUid target) HardGrab(IEntityManager em, EntityCoordinates at, int strength)
    {
        var holder = em.SpawnEntity("MobHuman", at);
        var target = em.SpawnEntity("MobHuman", at.Offset(new System.Numerics.Vector2(0.5f, 0f)));
        var stats = em.EnsureComponent<SpecialComponent>(holder);
        Assert.That(em.System<SharedSpecialSystem>().TrySetBase(holder, SpecialStat.Strength, strength, stats));
        Assert.That(em.System<PullingSystem>().TryStartPull(holder, target), "the holder pulls them");
        return (holder, target);
    }

    [Test]
    public async Task OnlyStrongPeopleCanTakeHostages()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var hostages = em.System<HostageSystem>();
            var (weak, weakTarget) = HardGrab(em, map.GridCoords, 9);
            Assert.That(hostages.TryTakeHostage(weak, weakTarget), Is.False, "9 Strength and no augment can't");

            var (strong, target) = HardGrab(em, map.GridCoords.Offset(new System.Numerics.Vector2(3f, 0f)), 10);
            Assert.That(em.GetComponent<HostageButtonsComponent>(strong).TakeAction, Is.Not.Null, "pulling shows the Take hostage button");
            Assert.That(em.HasComponent<HostageButtonsComponent>(weak), Is.False, "no button without the strength");
            Assert.That(hostages.TryTakeHostage(strong, target), Is.True, "10 Strength can");
            var buttons = em.GetComponent<HostageButtonsComponent>(strong);
            Assert.That(buttons.TakeAction, Is.Null);
            Assert.That(buttons.ReleaseAction, Is.Not.Null, "Release button while holding");
            Assert.That(em.GetComponent<TransformComponent>(target).ParentUid, Is.EqualTo(strong), "held right in front of you");
            Assert.That(em.GetComponent<CyberHostageComponent>(target).Holder, Is.EqualTo(strong));
            Assert.That(em.GetComponent<HostageHolderComponent>(strong).Hostage, Is.EqualTo(target));
            Assert.That(em.System<ActionBlockerSystem>().CanMove(target), Is.False, "they can't walk off");

            hostages.Release(strong, target, true);
            Assert.That(em.HasComponent<CyberHostageComponent>(target), Is.False);
            Assert.That(em.HasComponent<HostageHolderComponent>(strong), Is.False);
            Assert.That(em.System<ActionBlockerSystem>().CanMove(target), Is.True);
            Assert.That(em.GetComponent<TransformComponent>(target).ParentUid, Is.Not.EqualTo(strong), "put back down");
            Assert.That(em.GetComponent<Robust.Shared.Physics.Components.PhysicsComponent>(target).CanCollide, "collides again");
            Assert.That(em.HasComponent<HostageButtonsComponent>(strong), Is.False, "buttons gone");

            // Deleting the holder doesn't delete the hostage with them.
            var (h2, t2) = HardGrab(em, map.GridCoords.Offset(new System.Numerics.Vector2(6f, 0f)), 10);
            Assert.That(hostages.TryTakeHostage(h2, t2));
            em.DeleteEntity(h2);
            Assert.That(em.EntityExists(t2), "hostage survives the holder being deleted");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ArmHoldPinsThatHandAndCanBreakTheArm()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var hostages = em.System<HostageSystem>();
            var (holder, target) = HardGrab(em, map.GridCoords, 10);
            em.EnsureComponent<TargetingComponent>(holder).Target = TargetBodyPart.LeftArm;

            Assert.That(hostages.TryTakeHostage(holder, target));
            Assert.That(em.GetComponent<CyberHostageComponent>(target).Part, Is.EqualTo(TargetBodyPart.LeftArm));

            var hands = em.System<SharedHandsSystem>();
            var left = hands.EnumerateHands(target).First(h => h.Location == HandLocation.Left);
            Assert.That(left.HeldEntity, Is.Not.Null, "the left hand is pinned");
            Assert.That(em.GetComponent<VirtualItemComponent>(left.HeldEntity!.Value).BlockingEntity, Is.EqualTo(holder));

            Assert.That(hostages.BreakHeldLimb(holder, target), Is.True);
            var arm = em.System<SharedBodySystem>().GetBodyChildrenOfType(target, BodyPartType.Arm)
                .First(p => p.Component.Symmetry == BodyPartSymmetry.Left);
            Assert.That(em.HasComponent<FractureComponent>(arm.Id), "the held arm is broken");
            Assert.That(hostages.BreakHeldLimb(holder, target), Is.False, "only once per hold");

            hostages.Release(holder, target, true);
            Assert.That(left.HeldEntity == null || em.IsQueuedForDeletion(left.HeldEntity.Value), "the hand is free again");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HostageTakesHitsFromTheFront()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var hostages = em.System<HostageSystem>();
            var xforms = em.System<SharedTransformSystem>();
            var (holder, target) = HardGrab(em, map.GridCoords, 10);
            Assert.That(hostages.TryTakeHostage(holder, target));

            // A shooter straight in front of the holder, whichever way they face.
            var facing = xforms.GetWorldRotation(holder).ToWorldVec();
            var shooter = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, xforms.GetWorldPosition(holder) + facing * 3f));

            var damage = em.System<DamageableSystem>();
            var hit = new DamageSpecifier(protos.Index<DamageTypePrototype>("Piercing"), 20);
            var before = em.GetComponent<DamageableComponent>(target).TotalDamage;
            damage.TryChangeDamage(holder, hit, origin: shooter);
            Assert.That(em.GetComponent<DamageableComponent>(holder).TotalDamage.Float(), Is.Zero, "the holder is covered");
            Assert.That(em.GetComponent<DamageableComponent>(target).TotalDamage, Is.GreaterThan(before), "the hostage took it");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MuscleBoosterPunchesHarderAndDermalShieldsSwitchOff()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var implants = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            var melee = em.System<Content.Shared.Weapons.Melee.SharedMeleeWeaponSystem>();

            // Punches: +20% melee and +50% punch on the (only) Muscle Booster, the Advanced one.
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var before = melee.GetDamage(mob, mob).GetTotal().Float();
            implants.AddImplant(mob, "RPAugMuscleBoosterAdv");
            var after = melee.GetDamage(mob, mob).GetTotal().Float();
            Assert.That(after, Is.EqualTo(before * 1.2f * 1.5f).Within(0.05f), "punches hit harder");
            Assert.That(em.System<Content.Server._ReclamationProject.Hostage.HostageSystem>().CanTakeHostages(mob),
                "the Muscle Booster takes hostages");

            // A held weapon only gets the +20% melee bonus, not the punch bonus.
            var knife = em.SpawnEntity("CombatKnife", map.GridCoords);
            var knifeBase = melee.GetDamage(knife, em.SpawnEntity("MobHuman", map.GridCoords)).GetTotal().Float();
            Assert.That(melee.GetDamage(knife, mob).GetTotal().Float(), Is.EqualTo(knifeBase * 1.2f).Within(0.05f));

            // Dermal Shields: block from the front while on, nothing while switched off.
            var guard = em.SpawnEntity("MobHuman", map.GridCoords);
            implants.AddImplant(guard, "RPAugDermalShieldsAdv");
            var xforms = em.System<SharedTransformSystem>();
            var facing = xforms.GetWorldRotation(guard).ToWorldVec();
            var shooter = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, xforms.GetWorldPosition(guard) + facing * 3f));
            var hit = new DamageSpecifier(protos.Index<DamageTypePrototype>("Piercing"), 10);
            var damage = em.System<DamageableSystem>();

            var shield = em.EntityQuery<CyberDermalShieldComponent>().First();
            shield.Enabled = false;
            damage.TryChangeDamage(guard, hit, origin: shooter);
            Assert.That(em.GetComponent<DamageableComponent>(guard).TotalDamage.Float(), Is.GreaterThan(0f), "off: the hit lands");
            Assert.That(shield.Charges, Is.EqualTo(6), "off: no charge used");

            shield.Enabled = true;
            var hurt = em.GetComponent<DamageableComponent>(guard).TotalDamage;
            damage.TryChangeDamage(guard, hit, origin: shooter);
            Assert.That(em.GetComponent<DamageableComponent>(guard).TotalDamage, Is.EqualTo(hurt), "on: the hit is blocked");
            Assert.That(shield.Charges, Is.EqualTo(5));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AugmentsOnlyShowThroughAnOpenChest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnEntity("MobHuman", map.GridCoords);
            var surgeon = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>().AddImplant(patient, "RPAugCyberHeart");
            var examine = em.System<Content.Shared.Examine.ExamineSystemShared>();

            Assert.That(examine.GetExamineText(patient, surgeon).ToString(), Does.Not.Contain("augment"), "hidden while closed");

            var torso = em.System<SharedBodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Torso).First().Id;
            em.AddComponent<Content.Shared._Shitmed.Medical.Surgery.Steps.Parts.IncisionOpenComponent>(torso);
            Assert.That(examine.GetExamineText(patient, surgeon).ToString(), Does.Contain("an augment"), "seen through the open chest");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChameleonDisguiseShowsYourHair()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var helmet = em.SpawnEntity("ReclamationClothingModsuitHelmetInstitute", map.GridCoords);
            var hide = em.GetComponent<HideLayerClothingComponent>(helmet);
            Assert.That(hide.Slots, Does.Contain(HumanoidVisualLayers.Hair), "the real helmet hides hair");

            var chameleon = em.System<ChameleonClothingSystem>();
            chameleon.SetSelectedPrototype(helmet, "ClothingHeadHatBeret", forceUpdate: true);
            Assert.That(hide.Slots, Does.Not.Contain(HumanoidVisualLayers.Hair), "disguised as a beret, hair shows");

            chameleon.SetSelectedPrototype(helmet, "ReclamationClothingModsuitHelmetInstitute", forceUpdate: true);
            Assert.That(hide.Slots, Does.Contain(HumanoidVisualLayers.Hair), "back to its own look, hair is hidden again");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>#Reclamation Project - play-test case: a Gen 3 Synth with an Advanced Muscle Booster (and a Body
    /// Expander) pulls a human, right-clicks them, and gets "Take hostage".</summary>
    [Test]
    public async Task SynthWithAdvancedBoosterGetsTheVerb()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var implants = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            var hostages = em.System<HostageSystem>();
            var holder = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            var target = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(0.5f, 0f)));
            implants.AddImplant(holder, "RPAugMuscleBoosterAdv");
            Assert.That(hostages.HasHoldAugment(holder), "the booster counts");
            Assert.That(em.System<PullingSystem>().TryStartPull(holder, target), "pulls them");

            var verbs = em.System<Content.Shared.Verbs.SharedVerbSystem>()
                .GetLocalVerbs(target, holder, typeof(Content.Shared.Verbs.Verb));
            var take = Robust.Shared.Localization.Loc.GetString("hostage-verb-take");
            Assert.That(verbs.Any(v => v.Text == take), $"'{take}' is offered. Got: {string.Join(", ", verbs.Select(v => v.Text))}");
        });

        await pair.CleanReturnAsync();
    }

}
