#nullable enable
using Content.Client._ReclamationProject.Cryptids;
using System.Numerics;
using Content.Server._ReclamationProject.Cryptids;
using Content.Shared.Explosion;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Content.Server.NPC.HTN;
using Content.Server.Store.Systems;
using Content.Shared.Store.Components;
using Content.Shared.StoreDiscount.Components;
using Content.Shared.Nutrition.Components;
using Content.Server._ReclamationProject.Mobs;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Movement.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.NPC.Prototypes;
using Content.Server.Station.Systems;
using Content.Shared._ReclamationProject.Cryptids;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.PDA;
using Content.Shared.Access.Components;
using System.Linq;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class CryptidHunterTests
{
    [Test]
    public async Task UndertakerChecksEachTargetAndSpecimenBagAcceptsGeneralItems()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var hunter = Spawn("MobHuman");
            var quarry = Spawn("ReclamationCryptidSalem");
            var rifle = Spawn("CryptidUndertaker");
            var slots = em.System<Content.Shared.Containers.ItemSlots.ItemSlotsSystem>();
            var magazine = slots.GetItemOrNull(rifle, "gun_magazine")!.Value;
            var round = slots.GetItemOrNull(rifle, "gun_chamber")!.Value;
            var box = em.GetComponent<BallisticAmmoProviderComponent>(Spawn("CryptidUndertakerBox"));
            Assert.That(box.Capacity, Is.EqualTo(30));
            Assert.That(box.Proto?.Id, Is.EqualTo("CryptidUndertakerCartridge"));
            Assert.That(em.GetComponent<BallisticAmmoProviderComponent>(magazine).Proto, Is.EqualTo(box.Proto));
            var bullet = Spawn(em.GetComponent<CartridgeAmmoComponent>(round).Prototype.Id);
            var projectile = em.GetComponent<ProjectileComponent>(bullet);
            projectile.Weapon = rifle;
            Assert.That((float) projectile.Damage.GetTotal(), Is.EqualTo(50f));
            foreach (var target in new[] { hunter, quarry, Spawn("N14MobDeathclaw"), hunter })
            {
                var hit = new ProjectileHitEvent(projectile.Damage, target, hunter);
                em.EventBus.RaiseLocalEvent(bullet, ref hit);
                Assert.That(projectile.IgnoreResistances, Is.EqualTo(target == quarry));
            }

            var bag = Spawn("CryptidSpecimenSatchel");
            Assert.That(em.System<InventorySystem>().TryEquip(hunter, bag, "belt", silent: true), Is.False);
            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            foreach (var item in new[] { "N14FoodMeatRadRaw", "CryptidGatorHide", "CryptidHunterGauze" })
                Assert.That(storage.CanInsert(bag, Spawn(item), out _), Is.True, item);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterMedicalSuppliesHaveDistinctEffects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        EntityUid hunter = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var solutions = em.System<Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(Spawn("CryptidLastRites"), "pen", out _, out var pen), Is.True);
            Assert.That(pen!.Contents, Has.Count.EqualTo(1));
            Assert.That((float) pen.GetTotalPrototypeQuantity("Epinephrine"), Is.EqualTo(12f));
            Assert.That(em.System<Content.Server.Stack.StackSystem>().GetCount(Spawn("CryptidHunterBlood")), Is.EqualTo(10));

            hunter = Spawn("MobHuman");
            var dose = Spawn("CryptidDeadmansResolve");
            var injector = em.GetComponent<Content.Shared.Chemistry.Components.HyposprayComponent>(dose);
            Assert.That(solutions.TryGetSolution(dose, "pen", out _, out var contents), Is.True);
            Assert.That((float) contents!.GetTotalPrototypeQuantity("DeadmansResolve"), Is.EqualTo(20f));
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(hunter, dose), Is.True);
            var spray = em.System<Content.Server.Chemistry.EntitySystems.HypospraySystem>();
            Assert.That(spray.TryDoInject((dose, injector), hunter, hunter), Is.True);
            Assert.That((float) contents.Volume, Is.Zero);
        });
        await pair.RunTicksSync(180);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            Assert.That(em.HasComponent<DeadmansResolveComponent>(hunter), Is.True);
            var stun = em.System<Content.Shared.Stunnable.SharedStunSystem>();
            Assert.That(stun.TryKnockdown(hunter, System.TimeSpan.FromSeconds(1), true), Is.False);
            var stamina = em.GetComponent<Content.Shared.Damage.Components.StaminaComponent>(hunter);
            em.System<StaminaSystem>().TakeStaminaDamage(hunter, 500f);
            Assert.That(stamina.StaminaDamage, Is.GreaterThan(0f).And.LessThan(stamina.CritThreshold));
            Assert.That(stamina.Critical, Is.False);
            var status = em.System<Content.Shared.StatusEffect.StatusEffectsSystem>();
            Assert.That(status.TryRemoveStatusEffect(hunter, "DeadmansResolve"), Is.True);
            Assert.That(stun.TryKnockdown(hunter, System.TimeSpan.FromSeconds(1), true), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TentUsesCanvasAndBedroll()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var maps = em.System<SharedMapSystem>();
            for (var x = -1; x <= 2; x++)
            for (var y = 0; y <= 3; y++)
                maps.SetTile(map.Grid, new EntityCoordinates(map.Grid, x, y), map.Tile.Tile);

            var tent = em.SpawnEntity("CryptidTent", map.GridCoords);
            var parts = em.GetComponent<Content.Server._ReclamationProject.Minutemen.SettlementCabinComponent>(tent).Pieces;
            string? Id(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
            Assert.That(parts.Keys.Count(uid => Id(uid) == "N14WallTent"), Is.EqualTo(11));
            var roll = parts.Keys.Single(uid => Id(uid) == "CryptidTentBedroll");
            Assert.That(em.GetComponent<TransformComponent>(roll).Anchored, Is.True);
            Assert.That(parts.Keys.Count(uid => Id(uid) == "MilitiaCabinRoof"), Is.EqualTo(4));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ZetanPowerStaysWithVisitorAndBlasterCanBeSold()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var visitor = em.SpawnEntity("ReclamationCryptidZetan", map.GridCoords);
            var hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryGetActiveItem(visitor, out var item), Is.True);
            var gun = item!.Value;
            var cell = em.GetComponent<Content.Server.Power.Components.BatteryComponent>(gun);
            var battery = em.System<Content.Server.Power.EntitySystems.BatterySystem>();
            void Fire(EntityUid user)
            {
                battery.UseCharge(gun, 62.5f);
                var shot = new GunShotEvent(user, new());
                em.EventBus.RaiseLocalEvent(gun, ref shot);
            }

            for (var i = 0; i < 32; i++)
                Fire(visitor);
            Assert.That(cell.CurrentCharge, Is.EqualTo(cell.MaxCharge));
            em.System<MobStateSystem>().ChangeMobState(visitor, MobState.Dead);
            if (hands.IsHolding(visitor, gun))
                hands.TryDrop(visitor, gun, checkActionBlocker: false, doDropInteraction: false);
            Assert.That(hands.TryPickupAnyHand(hunter, gun), Is.True);
            var remaining = cell.CurrentCharge;
            Fire(hunter);
            Assert.That(cell.CurrentCharge, Is.EqualTo(remaining - 62.5f));
            var trade = em.System<HunterUplinkSystem>();
            trade.Issue(hunter);
            Assert.That(trade.GetOffers(hunter).Items.ContainsKey(em.GetNetEntity(gun)), Is.True);
            Assert.That(trade.Sell(hunter, gun), Is.True);
            Assert.That((float) trade.GetOffers(hunter).Points, Is.EqualTo(100f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterSellMenuShowsHeldOffers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        EntityUid implant = default;
        await pair.Server.WaitPost(() => implant = pair.Server.EntMan.SpawnAtPosition("HunterUplinkImplant", map.GridCoords));
        await pair.RunTicksSync(5);
        var owner = pair.ToClientUid(implant);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var sprites = client.System<Robust.Client.GameObjects.SpriteSystem>();
            foreach (var id in new[] { "CryptidSilverSpread", "CryptidSilverPellet" })
            {
                var pellet = client.SpawnEntity(id, MapCoordinates.Nullspace);
                Assert.That(sprites.TryGetLayer(pellet, 0, out var layer, true), Is.True, id);
                Assert.That(layer!.State.ToString(), Is.EqualTo("pellet"), id);
                client.DeleteEntity(pellet);
            }

            // Opening the menu directly skips the engine close flag.
            var windows = pair.Client.ResolveDependency<Robust.Client.UserInterface.IUserInterfaceManager>().WindowRoot;
            var open = typeof(Content.Client.Store.Ui.StoreBoundUserInterface).GetMethod("Open",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var bound = new Content.Client.Store.Ui.StoreBoundUserInterface(owner, Content.Shared.Store.StoreUiKey.Key);
                open.Invoke(bound, null);
                Assert.That(bound.IsOpened, Is.True);
                windows.Children.OfType<Content.Client.Store.Ui.StoreMenu>().Single().Close();
                Assert.That(bound.IsOpened, Is.False);
            }

            var menu = new Content.Client.Store.Ui.StoreMenu();
            menu.UpdateBalance(new() { ["HunterPoint"] = 0 });
            menu.PopulateStoreCategoryButtons(new());
            Assert.That(menu.CurrentCategory, Is.EqualTo("HunterSell"));
            menu.OpenCentered();
            menu.UpdateListing();
            menu.SetTradeOffers(new Content.Shared.Store.HunterTradeOffers
            {
                Points = 5,
                Items = { [new NetEntity(1)] = "Sell trophy" },
            });
            Assert.That((float) menu.Balance["HunterPoint"], Is.EqualTo(5f));
            var controls = new System.Collections.Generic.Stack<Robust.Client.UserInterface.Control>();
            controls.Push(menu);
            var found = false;
            while (controls.TryPop(out var control))
            {
                if (control is Robust.Client.UserInterface.Controls.Button { Text: "Sell trophy" })
                    found = true;
                foreach (var child in control.Children)
                    controls.Push(child);
            }
            menu.Close();
            Assert.That(found, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CommonwealthCryptidsTargetEveryFaction()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var factions = em.System<NpcFactionSystem>();
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(CryptidHuntSystem.Pool, Is.Unique);
            Assert.That(CryptidHuntSystem.Pool, Is.SupersetOf(new[]
            {
                "Swan", "Salem", "Mythic", "Queen", "Zetan", "Razorclaw", "Maypole", "Wendigo",
                "Gatorclaw", "BloodwormQueen", "NukalurkQueen", "GrandchesterEcho",
            }));
            foreach (var suffix in CryptidHuntSystem.Pool)
            {
                var mob = em.SpawnEntity("ReclamationCryptid" + suffix, map.GridCoords);
                Assert.That((float) em.System<MobThresholdSystem>().GetThresholdForState(mob, MobState.Dead),
                    Is.EqualTo(suffix switch { "Mythic" => 3000f, "Zetan" => 1000f, "GrandchesterEcho" => 1200f, _ => 2000f }), suffix);
                var multiplier = suffix is "Swan" or "Salem" or "Razorclaw" or "Mythic" ? 2 : 1;
                Assert.That(em.GetComponent<CryptidQuarryComponent>(mob).BountyMultiplier, Is.EqualTo(multiplier), suffix);
                Assert.That(em.HasComponent<HTNComponent>(mob), Is.True, suffix);
                Assert.That(em.GetComponent<ButcherableComponent>(mob).SpawnedEntities, Is.Not.Empty, suffix);
                var trophy = suffix switch
                {
                    "Gatorclaw" => "CryptidGatorHide",
                    "BloodwormQueen" => "CryptidBloodwormFang",
                    "NukalurkQueen" => "CryptidNukalurkShell",
                    "GrandchesterEcho" => "CryptidFrostedResidue",
                    _ => null,
                };
                if (trophy != null)
                {
                    var loot = em.GetComponent<ButcherableComponent>(mob).SpawnedEntities;
                    Assert.That(loot.Any(drop => drop.PrototypeId?.Id == trophy), Is.True, suffix);
                    var specimen = em.SpawnEntity(trophy, map.GridCoords);
                    var batch = new QuarryButcheredEvent(new[] { specimen });
                    em.EventBus.RaiseLocalEvent(mob, ref batch);
                    Assert.That(em.GetComponent<HunterBountyComponent>(specimen).Value, Is.EqualTo(25), suffix);
                    em.DeleteEntity(specimen);
                }

                if (suffix == "Zetan")
                {
                    var beam = prototypes.Index<HitscanPrototype>("CommonwealthZetanBeam").Damage!.DamageDict;
                    Assert.That((float) beam["Heat"], Is.EqualTo(25f));
                    Assert.That((float) beam["Caustic"], Is.EqualTo(5f));
                    Assert.That(beam.ContainsKey("Structural"), Is.False);
                    var inventory = em.System<InventorySystem>();
                    Assert.That(inventory.TryGetSlotEntity(mob, "head", out var head), Is.True);
                    Assert.That(inventory.TryGetSlotEntity(mob, "outerClothing", out var suit), Is.True);
                    Assert.That(em.GetComponent<MetaDataComponent>(head!.Value).EntityPrototype!.ID, Is.EqualTo("ClothingHeadHelmetEVA"));
                    Assert.That(em.GetComponent<MetaDataComponent>(suit!.Value).EntityPrototype!.ID, Is.EqualTo("ClothingOuterHardsuitEVA"));
                    Assert.That(em.System<SharedHandsSystem>().TryGetActiveItem(mob, out var held), Is.True);
                    Assert.That(em.GetComponent<MetaDataComponent>(held!.Value).EntityPrototype!.ID, Is.EqualTo("CommonwealthZetanBlaster"));
                }
                else
                {
                    var attack = em.GetComponent<MeleeWeaponComponent>(mob);
                    Assert.That(attack.Damage.DamageDict.ContainsKey("Structural"), Is.False, suffix);
                }

                if (suffix == "Mythic")
                {
                    Assert.That((float) em.System<MobThresholdSystem>().GetThresholdForState(mob, MobState.Dead), Is.EqualTo(3000f));
                    var movement = em.GetComponent<MovementSpeedModifierComponent>(mob);
                    var normal = movement.CurrentSprintSpeed;
                    var charge = em.GetComponent<MirelurkQueenChargeComponent>(mob);
                    var claws = em.GetComponent<MeleeWeaponComponent>(mob);
                    void CheckAttack(float bluntDamage, float slashDamage, float impact)
                    {
                        Assert.That((float) claws.Damage.DamageDict["Blunt"], Is.EqualTo(bluntDamage));
                        Assert.That((float) claws.Damage.DamageDict["Slash"], Is.EqualTo(slashDamage));
                        Assert.That((float) charge.ImpactDamage!.DamageDict["Slash"], Is.EqualTo(impact));
                    }

                    CheckAttack(5, 20, 50);
                    var damage = em.System<DamageableSystem>();
                    var blunt = prototypes.Index<DamageTypePrototype>("Blunt");
                    damage.TryChangeDamage(mob, new DamageSpecifier(blunt, 2998));
                    Assert.That(charge.Enraged, Is.False);
                    damage.TryChangeDamage(mob, new DamageSpecifier(blunt, 2));
                    Assert.That(charge.Enraged, Is.True);
                    CheckAttack(6, 24, 60);
                    Assert.That(movement.CurrentSprintSpeed, Is.GreaterThan(normal));
                    Assert.That(claws.Damage.DamageDict.ContainsKey("Structural"), Is.False);
                }

                foreach (var faction in prototypes.EnumeratePrototypes<NpcFactionPrototype>())
                {
                    factions.ClearFactions(target);
                    factions.AddFaction(target, faction.ID);
                    Assert.That(factions.IsEntityHostile(mob, target), Is.True, suffix + " vs " + faction.ID);
                    Assert.That(factions.IsEntityFriendly(mob, target), Is.False, suffix + " vs " + faction.ID);
                }
                em.DeleteEntity(mob);
            }
        });
        // A headless spawn alone misses the sex-specific lookups during the first rendered frame.
        await pair.Client.WaitAssertion(() =>
        {
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var sprites = prototypes.Index<HumanoidSpeciesBaseSpritesPrototype>("N14MobZetanSprites");
            foreach (var (layer, id) in sprites.Sprites)
            {
                foreach (var sex in System.Enum.GetValues<Sex>())
                {
                    var name = HumanoidVisualLayersExtension.GetSexMorph(layer, sex, id);
                    Assert.That(prototypes.HasIndex<HumanoidSpeciesSpriteLayer>(name), Is.True, name);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterDamageAndChestProtectionAreQuarrySpecific()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var wearer = Spawn("MobHuman");
            var quarry = Spawn("ReclamationCryptidSalem");
            var ordinary = Spawn("N14MobDeathclaw");
            Assert.That(em.System<InventorySystem>().TryEquip(wearer, Spawn("CryptidHunterArmor"), "outerClothing", silent: true, force: true), Is.True);
            var blade = Spawn("CryptidLongsword");
            var bullet = Spawn("CryptidBullet");
            em.GetComponent<ProjectileComponent>(bullet).Weapon = Spawn("CryptidBrushGun");
            foreach (var target in new[] { ordinary, quarry })
            {
                foreach (var id in new[] { "CryptidSilverPellet", "CryptidSilverSpread", "CryptidSilverKnife" })
                {
                    var silver = Spawn(id);
                    var original = id == "CryptidSilverKnife"
                        ? em.GetComponent<MeleeWeaponComponent>(silver).Damage
                        : em.GetComponent<ProjectileComponent>(silver).Damage;
                    var amount = (float) original.GetTotal();
                    var strike = new BeforeDamageChangedEvent(original, wearer, DamageSource: silver);
                    em.EventBus.RaiseLocalEvent(target, ref strike);
                    Assert.That((float) strike.Damage.GetTotal(), Is.EqualTo(amount * (target == quarry ? 2 : 1)), id);
                }

                var attack = new BeforeDamageChangedEvent(em.GetComponent<MeleeWeaponComponent>(blade).Damage, wearer, DamageSource: blade);
                em.EventBus.RaiseLocalEvent(target, ref attack);
                Assert.That((float) attack.Damage.GetTotal(), Is.EqualTo(target == quarry ? 80f : 48f));
                var shot = new BeforeDamageChangedEvent(em.GetComponent<ProjectileComponent>(bullet).Damage, wearer, DamageSource: bullet);
                em.EventBus.RaiseLocalEvent(target, ref shot);
                Assert.That((float) shot.Damage.DamageDict["Piercing"], Is.EqualTo(target == quarry ? 60f : 35f));
                var hit = new DamageModifyEvent(new DamageSpecifier { DamageDict = { ["Slash"] = 100 } }, target);
                em.EventBus.RaiseLocalEvent(wearer, hit);
                Assert.That((float) hit.Damage.DamageDict["Slash"], Is.EqualTo(target == quarry ? 20f : 45f).Within(0.02f));
            }
            var blast = new GetExplosionResistanceEvent("Default");
            em.EventBus.RaiseLocalEvent(wearer, ref blast);
            Assert.That(blast.DamageCoefficient, Is.EqualTo(0.60f).Within(0.001f));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HookReelsTransfersAndReleases(bool falloff)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default, target = default, gun = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            target = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(4, 0)));
            gun = em.SpawnEntity("CryptidHarpoon", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(user, gun), Is.True);
            Assert.That(em.System<WieldableSystem>().TryWield(gun, em.GetComponent<WieldableComponent>(gun), user), Is.True);
        });
        await pair.RunTicksSync(100);
        await pair.Server.WaitAssertion(() =>
        {
            var now = pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;
            em.System<SharedGunSystem>().AttemptShoot(user, gun, em.GetComponent<GunComponent>(gun), new EntityCoordinates(target, Vector2.Zero));
            Assert.That(em.GetComponent<RechargeBasicEntityAmmoComponent>(gun).NextCharge,
                Is.EqualTo(now + System.TimeSpan.FromSeconds(30)));
        });
        await pair.RunTicksSync(20);
        float limit = 0f;
        Vector2 start = default;
        await pair.Server.WaitAssertion(() =>
        {
            var winch = em.GetComponent<HunterWinchComponent>(gun);
            Assert.That(winch.Hook, Is.Not.Null);
            var hook = winch.Hook!.Value;
            var line = em.GetComponent<HunterLineComponent>(hook);
            start = em.System<SharedTransformSystem>().GetWorldPosition(target);
            Assert.That(line.Victim, Is.EqualTo(target));
            Assert.That(line.Joint, Is.Not.Null);
            limit = line.Joint!.MaxLength;
            var use = new UseInHandEvent(user);
            em.EventBus.RaiseLocalEvent(gun, use);
            Assert.That(line.Reeling, Is.True);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitAssertion(() =>
        {
            var winch = em.GetComponent<HunterWinchComponent>(gun);
            var hook = winch.Hook!.Value;
            var line = em.GetComponent<HunterLineComponent>(hook);
            var projectiles = em.System<SharedProjectileSystem>();
            var transform = em.System<SharedTransformSystem>();
            Assert.That(transform.GetWorldPosition(target).X, Is.LessThan(start.X));
            Assert.That(line.Joint!.MaxLength, Is.LessThan(limit));
            var remaining = line.Joint.MaxLength;
            var ground = new AfterInteractEvent(user, gun, null, map.GridCoords.Offset(new Vector2(1, 0)), true);
            em.EventBus.RaiseLocalEvent(gun, ground);
            Assert.That(ground.Handled, Is.True);
            Assert.That(line.Stake, Is.Not.Null);
            Assert.That(winch.Hook, Is.Null);
            Assert.That(line.Joint.MaxLength, Is.EqualTo(remaining).Within(0.001f));
            var ammo = em.GetComponent<BasicEntityAmmoProviderComponent>(gun);
            Assert.That(ammo.Count, Is.Zero);
            var center = transform.GetWorldPosition(line.Stake!.Value);
            transform.SetWorldPosition(target, center + Vector2.UnitX * (remaining + 1));
            em.System<HunterWinchSystem>().Update(0.016f);
            Assert.That(Vector2.Distance(transform.GetWorldPosition(target), center), Is.EqualTo(remaining).Within(0.002f));
            var embed = em.GetComponent<EmbeddableProjectileComponent>(hook);
            Assert.That(embed.AutoRemoveTime, Is.Not.Null);
            if (falloff)
            {
                embed.AutoRemoveTime = System.TimeSpan.Zero;
                projectiles.Update(0f);
            }
            else
                projectiles.RemoveEmbed(hook, embed, user);
            Assert.That(line.Joint, Is.Null);
            Assert.That(line.Stake, Is.Null);
            Assert.That(ammo.Count, Is.Zero);
            em.GetComponent<RechargeBasicEntityAmmoComponent>(gun).NextCharge = System.TimeSpan.Zero;
            em.System<RechargeBasicEntityAmmoSystem>().Update(0f);
            Assert.That(ammo.Count, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ButcheringQuarryYieldsSellableMeat()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid hunter = default;
        await pair.Server.WaitAssertion(() =>
        {
            hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var trade = em.System<HunterUplinkSystem>();
            trade.Issue(hunter);
            var implant = trade.Find(hunter)!.Value;
            Assert.That(em.System<SharedUserInterfaceSystem>().HasUi(implant, Content.Shared.Store.StoreUiKey.Key), Is.True);
            var ui = em.System<SharedUserInterfaceSystem>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var open = new Content.Shared.Store.OpenHunterExchangeEvent { Performer = hunter };
                em.EventBus.RaiseLocalEvent(implant, open);
                Assert.That(open.Handled, Is.True);
                Assert.That(ui.IsUiOpen(implant, Content.Shared.Store.StoreUiKey.Key, hunter), Is.True);
                ui.CloseUi(implant, Content.Shared.Store.StoreUiKey.Key, hunter);
                Assert.That(ui.IsUiOpen(implant, Content.Shared.Store.StoreUiKey.Key, hunter), Is.False);
            }
            var action = em.GetComponent<Content.Shared.Implants.Components.SubdermalImplantComponent>(implant).Action;
            Assert.That(action, Is.Not.Null);
            Assert.That(em.GetComponent<MetaDataComponent>(action!.Value).EntityPrototype!.ID, Is.EqualTo("ActionHunterExchange"));
            var quarry = em.SpawnEntity("ReclamationCryptidSalem", map.GridCoords);
            var blade = em.SpawnEntity("CryptidLongsword", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(hunter, blade), Is.True);
            em.GetComponent<ButcherableComponent>(quarry).ButcherDelay = 0.1f;
            em.System<DamageableSystem>().TryChangeDamage(quarry,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 2010 } }, ignoreResistances: true);
            Assert.That(em.System<MobStateSystem>().IsDead(quarry), Is.True);
            var cut = new AfterInteractEvent(hunter, blade, quarry, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(blade, cut);
            Assert.That(cut.Handled, Is.True);
        });
        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            var drops = em.EntityQuery<HunterBountyComponent, MetaDataComponent>().ToList();
            var meat = drops.First(d => d.Item2.EntityPrototype?.ID == "N14FoodMeatRadRaw").Item2.Owner;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(hunter, meat), Is.True);
            var trade = em.System<HunterUplinkSystem>();
            var expected = 75f + (drops.Count(d => em.HasComponent<Content.Server.Nutrition.Components.FoodComponent>(d.Item2.Owner)) > 2 ? 2f : 10f);
            var key = em.GetNetEntity(meat);
            Assert.That(trade.GetOffers(hunter).Items.ContainsKey(key), Is.True);
            Assert.That(trade.Sell(hunter, meat), Is.True);
            Assert.That(trade.GetOffers(hunter).Items.ContainsKey(key), Is.False);
            Assert.That((float) trade.GetOffers(hunter).Points, Is.EqualTo(expected));
            Assert.That((float) em.GetComponent<StoreComponent>(trade.Find(hunter)!.Value)
                .Balance[HunterUplinkSystem.Currency], Is.EqualTo(expected));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HuntersHavePersonalSalesAndCertifiedDrops()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var job = prototypes.Index<JobPrototype>("CryptidHunter");
            var guild = em.System<HunterUplinkSystem>();
            var hands = em.System<SharedHandsSystem>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var first = Spawn("MobHuman");
            var second = Spawn("MobHuman");
            foreach (var hunter in new[] { first, second })
            {
                foreach (var special in job.Special)
                    special.AfterEquip(hunter);

                var implant = guild.Find(hunter)!.Value;
                var store = em.GetComponent<StoreComponent>(implant);
                Assert.That(store.AccountOwner, Is.EqualTo(hunter));
                Assert.That((float) store.Balance[HunterUplinkSystem.Currency], Is.EqualTo(75f));
                var products = em.System<StoreSystem>().GetAvailableListings(hunter, implant, store).ToArray();
                Assert.That(products, Has.Length.EqualTo(50));
                Assert.That(products.Any(p => p.ProductEntity!.Value.Id.Contains("Wallet")), Is.False);
                Assert.That(products.All(p => p.Cost.ContainsKey(HunterUplinkSystem.Currency)), Is.True);
                Assert.That(products.Any(p => p.ProductEntity!.Value.Id == "CryptidCartridge"), Is.False);
                foreach (var (item, price) in new[] { ("CryptidSilverBox", 10), ("CryptidHunterAmmoBox", 10),
                             ("CryptidUndertakerMagazine", 5), ("CryptidHunterBedroll", 3), ("CryptidUndertaker", 50), ("CryptidUndertakerBox", 10), ("CryptidHunterBinoculars", 15),
                             ("CryptidSpecimenSatchel", 10), ("CryptidLastRites", 25), ("CryptidHunterBlood", 10),
                             ("CryptidDeadmansResolve", 15), ("CryptidTentKit", 5), ("CryptidTrailFlare", 1), ("CryptidWhiskey", 5), ("CryptidBakedBeans", 5) })
                {
                    var listing = products.Single(p => p.ProductEntity!.Value.Id == item);
                    Assert.That((float) listing.Cost[HunterUplinkSystem.Currency], Is.EqualTo((float) price), item);
                }
                foreach (var (item, price) in new[] { ("CryptidHunterGauze", 10), ("CryptidHunterSmellingSalts", 6) })
                {
                    var listing = products.Single(p => p.ProductEntity!.Value.Id == item);
                    Assert.That(listing.Categories.Contains("HunterAid"), Is.True);
                    Assert.That((float) listing.Cost[HunterUplinkSystem.Currency], Is.EqualTo((float) price));
                }
                Assert.That(em.System<Content.Server.Stack.StackSystem>().GetCount(Spawn("CryptidHunterGauze")), Is.EqualTo(10));
                var offers = em.GetComponent<StoreDiscountComponent>(implant).Discounts;
                Assert.That(offers.Select(o => o.ListingId).Distinct().Count(), Is.EqualTo(3));
                Assert.That(products.Count(p => p.Categories.Contains("DiscountedItems")), Is.EqualTo(3));
                foreach (var product in products)
                {
                    var item = Spawn(product.ProductEntity!.Value.Id);
                    var meta = em.GetComponent<MetaDataComponent>(item);
                    Assert.That(meta.EntityName + " " + meta.EntityDescription, Does.Not.Contain("NCR").IgnoreCase);
                }
            }

            Assert.That(job.Whitelisted, Is.True);
            var hunt = em.System<CryptidHuntSystem>();
            foreach (var member in new[] { first, second, first })
            {
                Assert.That(em.GetComponent<CryptidHunterComponent>(member).Action, Is.Not.Null);
                var call = new Content.Shared.Store.CallCryptidHuntEvent { Performer = member };
                em.EventBus.RaiseLocalEvent(member, call);
                Assert.That(call.Handled, Is.True);
            }

            Assert.That(hunt.Party, Is.EqualTo(new[] { first, second }));
            Assert.That(hunt.Target, Is.Null);
            var kit = Spawn("CryptidDeputyKit");
            var contents = em.GetComponent<StorageComponent>(kit).Container.ContainedEntities;
            Assert.That(contents.Select(id => em.GetComponent<MetaDataComponent>(id).EntityPrototype!.ID),
                Is.EquivalentTo(new[] { "CryptidDeputyDuster", "CryptidDeputySword", "CryptidDeputyHat",
                    "CryptidDeputyMask", "CryptidDeputyRevolver" }));

            foreach (var count in new[] { 2, 3 })
            {
                var cuts = Enumerable.Range(0, count).Select(_ => Spawn("N14FoodMeatRadRaw")).ToArray();
                var batch = new QuarryButcheredEvent(cuts);
                em.EventBus.RaiseLocalEvent(Spawn("ReclamationCryptidSalem"), ref batch);
                foreach (var cut in cuts)
                    Assert.That(em.GetComponent<HunterBountyComponent>(cut).Value, Is.EqualTo(count > 2 ? 2 : 10));
            }

            var account = guild.Find(first)!.Value;
            var other = guild.Find(second)!.Value;
            Assert.That(other, Is.Not.EqualTo(account));
            guild.Issue(first);
            Assert.That(guild.Find(first), Is.EqualTo(account));
            var meat = Spawn("N14FoodMeatRadRaw");
            var baby = Spawn("ReclamationMobBabyDeathclaw");
            Assert.That(hands.TryPickup(first, meat), Is.True);
            Assert.That(guild.Sell(first, meat), Is.False);
            var drops = new QuarryButcheredEvent(new[] { meat, baby });
            em.EventBus.RaiseLocalEvent(Spawn("N14MobDeathclaw"), ref drops);
            Assert.That(em.HasComponent<HunterBountyComponent>(meat), Is.False);
            em.EventBus.RaiseLocalEvent(Spawn("ReclamationCryptidSalem"), ref drops);
            Assert.That(em.HasComponent<HunterBountyComponent>(baby), Is.False);
            Assert.That(guild.Sell(second, meat), Is.False);
            Assert.That(guild.Sell(first, meat), Is.True);
            Assert.That(guild.Sell(first, meat), Is.False);
            Assert.That((float) em.GetComponent<StoreComponent>(account).Balance[HunterUplinkSystem.Currency], Is.EqualTo(85f));
            Assert.That((float) em.GetComponent<StoreComponent>(other).Balance[HunterUplinkSystem.Currency], Is.EqualTo(75f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterStartsWithBestiaryAndEquipment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var job = prototypes.Index<JobPrototype>("CryptidHunter");
            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<StationSpawningSystem>().EquipStartingGear(human, prototypes.Index(job.StartingGear!.Value));
            var inventory = em.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(human, "pocket1", out var book), Is.True);
            Assert.That(em.GetComponent<MetaDataComponent>(book!.Value).EntityPrototype!.ID, Is.EqualTo("CryptidBestiary"));
            Assert.That(em.System<SharedUserInterfaceSystem>().HasUi(book.Value, BestiaryUiKey.Read), Is.True);
            foreach (var (slot, name) in new[]
                     {
                         ("head", "CryptidHunterHat"), ("gloves", "CryptidHunterGloves"),
                         ("outerClothing", "CryptidHunterArmor"), ("shoes", "CryptidHunterBoots"),
                         ("mask", "CryptidHunterMask"), ("neck", "CryptidHunterDuster"),
                         ("jumpsuit", "CryptidHunterFlannel"), ("id", "CryptidHunterPipBoy"),
                         ("belt", "CryptidHunterHolster"), ("suitstorage", "CryptidBrushGun")
                     })
            {
                Assert.That(inventory.TryGetSlotEntity(human, slot, out var gear), Is.True, slot);
                Assert.That(em.GetComponent<MetaDataComponent>(gear!.Value).EntityPrototype!.ID, Is.EqualTo(name));
            }
            Assert.That(em.System<SharedHandsSystem>().TryGetActiveItem(human, out var held), Is.True);
            Assert.That(em.HasComponent<HunterWinchComponent>(held!.Value), Is.True);
            Assert.That(inventory.TryGetSlotEntity(human, "wallet", out _), Is.False);
            Assert.That(inventory.TryGetSlotEntity(human, "pocket2", out _), Is.False);
            Assert.That(inventory.TryGetSlotEntity(human, "back", out var bag), Is.True);
            string Id(EntityUid item) => em.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
            Assert.That(em.GetComponent<StorageComponent>(bag!.Value).Container.ContainedEntities.Select(Id), Does.Contain("CryptidLongsword"));
            Assert.That(inventory.TryGetSlotEntity(human, "belt", out var belt), Is.True);
            Assert.That(em.GetComponent<StorageComponent>(belt!.Value).Container.ContainedEntities.Select(Id),
                Is.EquivalentTo(new[] { "CryptidHunterWhisper", "CryptidHunterSequoia" }));
            Assert.That(inventory.TryGetSlotEntity(human, "id", out var pip), Is.True);
            var badge = em.GetComponent<PdaComponent>(pip!.Value).IdSlot.Item!.Value;
            Assert.That(Id(badge), Is.EqualTo("CryptidHunterBadge"));
            Assert.That(em.GetComponent<IdCardComponent>(badge).LocalizedJobTitle, Is.EqualTo("cryptid Hunter"));
        });
        await pair.Client.WaitAssertion(() =>
        {
            var window = new BestiaryWindow();
            window.OpenCentered();
            window.Close();
        });
        await pair.CleanReturnAsync();
    }
}
