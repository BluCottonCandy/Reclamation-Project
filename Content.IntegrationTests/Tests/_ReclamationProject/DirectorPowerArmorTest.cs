// #Reclamation Project - what the Director can do to someone in power armour, bare handed (user, 2026-12-27).
using System.Numerics;
using Content.Server._ReclamationProject.CloseCombat;
using Content.Server._ReclamationProject.PowerArmor;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.PowerArmor;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Implants;
using Content.Shared.Inventory;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class DirectorPowerArmorTest
{
    private static readonly Vector2 Front = new(0f, -0.9f);

    private static (EntityUid Wearer, EntityUid Systems) InPowerArmor(IEntityManager em, Robust.Shared.Map.EntityCoordinates at)
    {
        var inventory = em.System<InventorySystem>();
        var wearer = em.SpawnEntity("MobHuman", at);
        var suit = em.SpawnEntity("N14ClothingOuterPowerArmorT51", at);
        var systems = em.SpawnEntity("N14ClothingPowerSystemsBack", at);
        Assert.That(inventory.TryEquip(wearer, suit, "outerClothing", silent: true, force: true));
        Assert.That(inventory.TryEquip(wearer, systems, "back", silent: true, force: true));
        return (wearer, systems);
    }

    private static EntityUid Director(IEntityManager em, Robust.Shared.Map.EntityCoordinates at)
    {
        var uid = em.SpawnEntity("MobInstituteDirector", at);
        em.System<SharedSubdermalImplantSystem>().AddImplant(uid, "RPAugDirectorMuscles");
        em.System<SharedCombatModeSystem>().SetInCombatMode(uid, true);
        return uid;
    }

    private static void KillCore(IEntityManager em, EntityUid systems)
    {
        var core = em.System<ItemSlotsSystem>().GetItemOrNull(systems, "fusion_core")!.Value;
        em.System<Content.Server.Power.EntitySystems.BatterySystem>().SetCharge(core, 0);
        em.System<FusionCorePoweredSystem>().UpdatePowered((systems, em.GetComponent<FusionCorePoweredComponent>(systems)));
    }

    /// <summary>A suit with its servos running shrugs off holds, so the Director goes for the fusion core.</summary>
    [Test]
    public async Task ARunningSuitGetsItsCorePulled()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var fight = em.System<CloseCombatSystem>();
            var pulling = em.System<PullingSystem>();
            var director = Director(em, map.GridCoords);
            var (wearer, systems) = InPowerArmor(em, map.GridCoords.Offset(Front));

            Assert.That(em.GetComponent<FusionCorePoweredComponent>(systems).Powered, "the suit is running");
            Assert.That(pulling.TryStartPull(director, wearer));
            Assert.That(fight.MoveFor((director, em.GetComponent<CloseCombatComponent>(director)), out _),
                Is.EqualTo(GrappleMove.CoreRip), "a running suit means going for the core");
            Assert.That(fight.Grapple((director, em.GetComponent<CloseCombatComponent>(director))), "the Director starts pulling it out");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A dead suit is just a heavy coat: every hold works on it again.</summary>
    [Test]
    public async Task ADeadSuitCanBeThrownAround()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var fight = em.System<CloseCombatSystem>();
            var pulling = em.System<PullingSystem>();
            var director = Director(em, map.GridCoords);
            var (wearer, systems) = InPowerArmor(em, map.GridCoords.Offset(Front));
            KillCore(em, systems);
            Assert.That(em.GetComponent<FusionCorePoweredComponent>(systems).Powered, Is.False, "the suit is dead");

            Assert.That(pulling.TryStartPull(director, wearer));
            var move = fight.MoveFor((director, em.GetComponent<CloseCombatComponent>(director)), out _);
            Assert.That(move, Is.Not.EqualTo(GrappleMove.CoreRip), "no need for the core, it is already off");
            Assert.That(move, Is.Not.EqualTo(GrappleMove.None), "the holds are back on the table");
            Assert.That(fight.Grapple((director, em.GetComponent<CloseCombatComponent>(director))));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Bare fists dent the plating instead of rattling the person inside it.</summary>
    [Test]
    public async Task PunchesDentThePlating()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var director = Director(em, map.GridCoords);
            var (wearer, _) = InPowerArmor(em, map.GridCoords.Offset(Front));
            var suit = em.System<InventorySystem>().TryGetSlotEntity(wearer, "outerClothing", out var worn) ? worn!.Value : default;
            // Aim at the chest, so the punch and the check are about the same plate.
            em.EnsureComponent<TargetingComponent>(director).Target = TargetBodyPart.Torso;
            var plate = em.System<ModularArmorDamageSystem>().ImpactPlate(suit, TargetBodyPart.Torso);
            Assert.That(plate, Is.Not.Null, "the suit has a chest plate to dent");

            var before = em.GetComponent<DamageableComponent>(plate!.Value).TotalDamage;

            // One bare-handed left click.
            var melee = em.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(director, out var fists, out var swing), "nothing to hit with");
            swing.NextAttack = TimeSpan.Zero;
            Assert.That(melee.AttemptLightAttack(director, fists, swing, wearer), "the punch didn't happen");
            Assert.That(em.GetComponent<DamageableComponent>(plate.Value).TotalDamage,
                Is.GreaterThan(before), "the punch went into the armour");
            Assert.That(em.HasComponent<KnockedDownComponent>(wearer), Is.False, "a running suit does not go down from a punch");
        });
        await pair.CleanReturnAsync();
    }
}
