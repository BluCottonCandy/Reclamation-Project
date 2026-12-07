using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.Magic;
using Content.Server.Body.Components;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Crimson Rend (ranged cut through armour that leaves the target bleeding) and the psy katana's
/// void swings + blood splat.
/// </summary>
[TestFixture]
public sealed class MagicCrimsonRendTest
{
    [Test]
    public async Task CrimsonRendCutsThroughArmourAndBleeds()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            // The spell: Saint (Blood + Blood + Mind Push), no reading time, stays armed like a normal attack,
            // aimed at someone up to 8 tiles away, plays the blood slash effect.
            var spell = proto.Index<MagicSpellPrototype>("CrimsonRend");
            Assert.That(spell.Class, Is.EqualTo(MagicClass.Blood));
            Assert.That(spell.Rank, Is.EqualTo(MagicRank.Saint));
            Assert.That(spell.ReadSeconds, Is.EqualTo(0f), "casts instantly");
            var action = proto.Index("ActionMagicCrimsonRend");
            Assert.That(action.TryGetComponent<EntityTargetActionComponent>(out var target, em.ComponentFactory));
            Assert.That(target!.Range, Is.EqualTo(8f));
            Assert.That(target.Repeat, "stays armed after each cut");
            var ev = (MagicTouchSpellEvent) target.Event!;
            Assert.That(ev.Spawn?.Id, Is.EqualTo("MagicFxCrimsonRend"));
            Assert.That(proto.HasIndex<EntityPrototype>("MagicFxCrimsonRend"));
            Assert.That(ev.Hit.IgnoreArmor);
            Assert.That(ev.Hit.Targeted, "aimed with the targeting doll");
            Assert.That(ev.Hit.SeverAfter, Is.EqualTo(2));
            Assert.That(ev.Hit.Bleed, Is.GreaterThan(0));
            Assert.That(ev.Hit.Message?.Id, Is.EqualTo("magic-msg-crimson-rend"));

            var map = em.System<SharedMapSystem>().CreateMap();
            var coords = new EntityCoordinates(map, System.Numerics.Vector2.Zero);
            var kit = em.System<MagicSpellKitSystem>();
            var inv = em.System<Content.Shared.Inventory.InventorySystem>();
            var caster = em.SpawnEntity("MobHuman", coords);

            // Same cut, two people in armour vests: the normal cut is softened, Crimson Rend is not.
            DamageSpecifier slash = ev.Hit.Damage!;
            float Cut(bool ignoreArmor)
            {
                var victim = em.SpawnEntity("MobHuman", coords);
                var vest = em.SpawnEntity("ClothingOuterArmorBasic", coords);
                Assert.That(inv.TryEquip(victim, vest, "outerClothing", silent: true, force: true));
                kit.ApplyHit(victim, new MagicHit { Damage = slash, IgnoreArmor = ignoreArmor }, 1f, caster);
                return em.GetComponent<DamageableComponent>(victim).TotalDamage.Float();
            }
            var armoured = Cut(false);
            var rend = Cut(true);
            Assert.That(armoured, Is.LessThan(rend), "the vest softens a normal cut");
            Assert.That(rend, Is.EqualTo(50f).Within(0.5f), "Crimson Rend goes straight through");

            // The real hit opens a bleeding wound.
            var bleeder = em.SpawnEntity("MobHuman", coords);
            kit.ApplyHit(bleeder, ev.Hit, 1f, caster);
            Assert.That(em.GetComponent<BloodstreamComponent>(bleeder).BleedAmount, Is.GreaterThan(0f), "target is bleeding");

            // Aim at the left arm: two cuts and it comes off (and is lying on the floor).
            var body = em.System<Content.Shared.Body.Systems.SharedBodySystem>();
            em.EnsureComponent<Content.Shared._Shitmed.Targeting.TargetingComponent>(caster).Target = Content.Shared._Shitmed.Targeting.TargetBodyPart.LeftArm;
            var victim2 = em.SpawnEntity("MobHuman", coords);
            bool HasLeftArm() => body.GetBodyChildren(victim2).Any(p => p.Component.PartType == Content.Shared.Body.Part.BodyPartType.Arm
                && p.Component.Symmetry == Content.Shared.Body.Part.BodyPartSymmetry.Left);
            Assert.That(HasLeftArm());
            var arm = body.GetBodyChildren(victim2).First(p => p.Component.PartType == Content.Shared.Body.Part.BodyPartType.Arm
                && p.Component.Symmetry == Content.Shared.Body.Part.BodyPartSymmetry.Left).Id;
            kit.ApplyHit(victim2, ev.Hit, 1f, caster);
            kit.ApplyHit(victim2, ev.Hit, 1f, caster);
            Assert.That(HasLeftArm(), Is.False, "two cuts on the left arm cut it off");
            Assert.That(em.Deleted(arm), Is.False, "the arm is still in the world (on the floor)");

            // Aiming at the chest never cuts anything off.
            em.GetComponent<Content.Shared._Shitmed.Targeting.TargetingComponent>(caster).Target = Content.Shared._Shitmed.Targeting.TargetBodyPart.Torso;
            var victim3 = em.SpawnEntity("MobHuman", coords);
            var parts = body.GetBodyChildren(victim3).Count();
            Assert.That(kit.CutLimb(victim3, Content.Shared._Shitmed.Targeting.TargetBodyPart.Torso, 1, caster), Is.Null);
            Assert.That(body.GetBodyChildren(victim3).Count(), Is.EqualTo(parts));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PsyKatanaVoidSwingsAndBloodSplat()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var map = em.System<SharedMapSystem>().CreateMap();
            var coords = new EntityCoordinates(map, System.Numerics.Vector2.Zero);
            var user = em.SpawnEntity("MobHuman", coords);
            var victim = em.SpawnEntity("MobHuman", coords);
            var katana = em.SpawnEntity("MagicPsyKatana", coords);
            var melee = em.GetComponent<MeleeWeaponComponent>(katana);
            var sheathedSwing = melee.Animation;
            var sheathedWide = melee.WideAnimation;
            Assert.That(sheathedSwing.Id, Is.Not.EqualTo("MagicArcVoidQuickdraw"), "sheathed: the plain swing");

            int Splats() => em.EntityQuery<MetaDataComponent>().Count(m => m.EntityPrototype?.ID == "MagicFxBloodSplat");
            void Hit() => em.EventBus.RaiseLocalEvent(katana, new MeleeHitEvent(new List<EntityUid> { victim }, user, katana, melee.Damage, null));

            // Sheathed hits leave no splat.
            Hit();
            Assert.That(Splats(), Is.EqualTo(0));

            Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().TryPickupAnyHand(user, katana));
            var interact = em.System<Content.Shared.Interaction.SharedInteractionSystem>();
            interact.UseInHandInteraction(user, katana);
            Assert.That(em.GetComponent<MagicPsyBladeComponent>(katana).Drawn);
            Assert.That(melee.Animation.Id, Is.EqualTo("MagicArcVoidQuickdraw"), "drawn: thin void cut");
            Assert.That(melee.WideAnimation.Id, Is.EqualTo("MagicArcVoidSweep"), "drawn: big void sweep");

            Hit();
            Assert.That(Splats(), Is.EqualTo(1), "drawn: blood splat on the person cut");

            interact.UseInHandInteraction(user, katana);
            Assert.That(melee.Animation, Is.EqualTo(sheathedSwing), "sheathed again: plain swing back");
            Assert.That(melee.WideAnimation, Is.EqualTo(sheathedWide));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Blood Step: a Blood teleport up to 10 tiles, blood-out where you leave, blood-in where you land.</summary>
    [Test]
    public async Task BloodStepIsABloodTeleport()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var spell = proto.Index<MagicSpellPrototype>("BloodStep");
            Assert.That(spell.Class, Is.EqualTo(MagicClass.Blood));
            Assert.That(spell.BloodCost, Is.GreaterThan(0f), "paid in blood");
            var action = proto.Index("ActionMagicBloodStep");
            Assert.That(action.TryGetComponent<WorldTargetActionComponent>(out var world, em.ComponentFactory));
            Assert.That(world!.Range, Is.EqualTo(10f));
            var ev = (MagicZoneSpellEvent) world.Event!;
            Assert.That(ev.Special, Is.EqualTo(MagicSpecial.TeleportCaster));
            Assert.That(ev.LeaveSpawn?.Id, Is.EqualTo("MagicFxBloodOut"));
            Assert.That(ev.Spawn?.Id, Is.EqualTo("MagicFxBloodIn"));
            Assert.That(proto.HasIndex<EntityPrototype>("MagicFxBloodOut") && proto.HasIndex<EntityPrototype>("MagicFxBloodIn"));
        });
        await pair.CleanReturnAsync();
    }
}
