using Content.Shared._ReclamationProject.PowerArmor;
using Content.Server._ReclamationProject.Supplies;
using Content.Shared._Misfits.Crafting;
using Content.Server.Mail.Components;
using Content.Shared.Access.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Armor;
using Content.Shared.Clothing.Components;
using Content.Shared._Misfits.PowerArmor;
using Content.Shared._Reclamation.Bunkers;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.PowerCell.Components;
using Content.Shared.PowerCell;
using Content.Shared.Tag;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Reclamation.Bunkers;

/// <summary>Display conversion is permanent, including when prototype components are recreated by loading.</summary>
public sealed class BunkerDisplayWeaponSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    private static readonly string[] Disabled =
    {
        "Gun", "BallisticAmmoProvider", "ChamberMagazineAmmoProvider", "MagazineAmmoProvider",
        "RevolverAmmoProvider", "BasicEntityAmmoProvider", "ContainerAmmoProvider", "ClothingSlotAmmoProvider",
        "HitscanBatteryAmmoProvider", "ProjectileBatteryAmmoProvider", "SolutionAmmoProvider",
        "BatterySelfRecharger", "BatteryWeaponFireModes", "ItemToggleMeleeWeapon", "ItemToggle",
        "BonusMeleeDamage", "DamageOtherOnHit", "StaminaDamageOnHit", "MeleeThrowOnHit",
        "Sharp", "EmbeddableProjectile", "MeleeChemicalInjector", "MeleeStaminaCost",
        "UseDelay", "Projectile", "Explosive", "OnUseTimerTrigger", "TriggerOnUse"
    };
    // Removing Sharp also removes native surgical capabilities through its shutdown handler.
    private static readonly string[] RestoreOnTool = ["Scalpel", "BoneSaw", .. Disabled];
    // Armor on mannequins and inside nested containers uses the same departure/save path as weapons.
    private static readonly string[] ArmorProtection =
    {
        "Armor", "PowerArmorIntegrity", "PowerArmorBrace", "Reflect", "ExplosionResistance",
        "StaminaDamageResistance", "FireProtection", "TemperatureProtection", "PressureProtection",
        "EyeProtection", "GloveHeatResistance", "Insulated", "DiseaseProtection",
        "ClothingModifyStunTime", "SpearBlock"
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<BunkerDisplayItemComponent, MapInitEvent>(OnItemMapInit);
        SubscribeLocalEvent<BunkerDisplayItemComponent, ContainerIsInsertingAttemptEvent>(OnItemInsert);
        SubscribeLocalEvent<BunkerDisplayWeaponComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BunkerDisplayArmorComponent, MapInitEvent>(OnArmorMapInit);
        SubscribeLocalEvent<BunkerDisplayArmorComponent, ContainerIsInsertingAttemptEvent>(OnArmorInsert);
        SubscribeLocalEvent<BunkerDisplayArmorComponent, ExaminedEvent>(OnArmorExamine);
        SubscribeLocalEvent<BunkerDisplayWeaponComponent, ShotAttemptedEvent>(OnShoot);
        SubscribeLocalEvent<BunkerDisplayWeaponComponent, ContainerIsInsertingAttemptEvent>(OnInsert);
        SubscribeLocalEvent<BunkerDisplayWeaponComponent, MeleeHitEvent>(OnMelee);
        SubscribeLocalEvent<BunkerDisplayWeaponComponent, ExaminedEvent>(OnExamine);
    }
    private void OnMapInit(Entity<BunkerDisplayWeaponComponent> ent, ref MapInitEvent args) => Decommission(ent);
    private void OnArmorMapInit(Entity<BunkerDisplayArmorComponent> ent, ref MapInitEvent args) => DecommissionArmor(ent);
    private void OnArmorInsert(Entity<BunkerDisplayArmorComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        var containerId = args.Container.ID;
        if (containerId.StartsWith("plate-", StringComparison.Ordinal))
            args.Cancel();
    }

    private void OnArmorExamine(Entity<BunkerDisplayArmorComponent> ent, ref ExaminedEvent args)
        => args.PushMarkup(Loc.GetString("bunker-display-armor-examine"));

    /// <summary>Keep the original clothing visuals and slots, but permanently strip its protection.</summary>
    public void DecommissionArmor(EntityUid uid)
    {
        if (HasComp<MobStateComponent>(uid)) return;
        var protective = HasComp<ArmorComponent>(uid) || HasComp<PowerArmorIntegrityComponent>(uid)
            || HasComp<ModularPowerArmorComponent>(uid) || HasComp<PowerArmorPlateComponent>(uid)
            || HasComp<BunkerDisplayPlateComponent>(uid) || HasComp<BunkerDisplayArmorComponent>(uid);
        if (!protective && HasComp<ClothingComponent>(uid))
            foreach (var name in ArmorProtection)
                if (_factory.TryGetRegistration(name, out var registration)
                    && EntityManager.HasComponent(uid, registration.Type)) protective = true;
        if (!protective) return;
        EnsureComp<BunkerDisplayArmorComponent>(uid);
        RemoveComponents(uid, "InstituteCloak");

        // Stop frame recalculation before stripping protection or touching fitted pieces.
        if (HasComp<ModularPowerArmorComponent>(uid))
        {
            RemComp<ModularPowerArmorComponent>(uid);
            foreach (var slot in PowerArmorPlates.Slots)
            {
                if (!_containers.TryGetContainer(uid, PowerArmorPlates.Container(slot), out var container))
                    continue;

                foreach (var piece in container.ContainedEntities)
                    if (HasComp<PowerArmorPlateComponent>(piece))
                        DecommissionArmor(piece);
            }
        }

        // Reloading a prototype must never overwrite a saved paint job with its defaults.
        if (TryComp<PowerArmorPlateComponent>(uid, out var plate) && !HasComp<BunkerDisplayPlateComponent>(uid))
        {
            var display = EnsureComp<BunkerDisplayPlateComponent>(uid);
            display.Model = plate.Model;
            display.Slot = plate.Slot;
            display.PaintFinish = plate.PaintFinish;
            display.FittedMod = plate.FittedMod;
            Dirty(uid, display);
        }

        if (TryComp<BunkerDisplayPlateComponent>(uid, out var decoration))
        {
            RemComp<PowerArmorPlateComponent>(uid);
            _tags.RemoveTag(uid, "PowerArmorPlate" + decoration.Slot);
            RemoveComponents(uid, "Repairable");
        }

        foreach (var name in ArmorProtection)
            if (_factory.TryGetRegistration(name, out var registration))
                EntityManager.RemoveComponent(uid, registration.Type);
    }

    private void OnShoot(Entity<BunkerDisplayWeaponComponent> ent, ref ShotAttemptedEvent args) => args.Cancel();
    private void OnInsert(Entity<BunkerDisplayWeaponComponent> ent, ref ContainerIsInsertingAttemptEvent args) => args.Cancel();
    private void OnExamine(Entity<BunkerDisplayWeaponComponent> ent, ref ExaminedEvent args)
        => args.PushMarkup("[color=yellow]Permanently decommissioned display weapon. Cannot fire; melee deals 1 blunt.[/color]");
    private void OnMelee(Entity<BunkerDisplayWeaponComponent> ent, ref MeleeHitEvent args)
    {
        args.BaseDamage.DamageDict.Clear();
        args.BaseDamage.DamageDict["Blunt"] = FixedPoint2.New(1);
        args.BonusDamage = new DamageSpecifier();
        args.ModifiersList.Clear();
    }

    private void OnItemMapInit(Entity<BunkerDisplayItemComponent> ent, ref MapInitEvent args) => DecommissionItem(ent);
    private void OnItemInsert(Entity<BunkerDisplayItemComponent> ent, ref ContainerIsInsertingAttemptEvent args) => args.Cancel();

    private void RemoveComponents(EntityUid uid, params string[] names)
    {
        foreach (var name in names)
            if (_factory.TryGetRegistration(name, out var registration))
                EntityManager.RemoveComponent(uid, registration.Type);
    }

    private void DecommissionItem(EntityUid uid)
    {
        var ammo = !HasComp<GunComponent>(uid) && HasComp<BallisticAmmoProviderComponent>(uid);
        var id = HasComp<IdCardComponent>(uid);
        var operatorGoggles = MetaData(uid).EntityPrototype?.ID == "OperatorsNightVisionGoggles";
        if (!ammo && !id && !operatorGoggles && !HasComp<BunkerDisplayItemComponent>(uid)) return;
        var display = EnsureComp<BunkerDisplayItemComponent>(uid);
        if (display.OriginalName.Length == 0) display.OriginalName = Name(uid);
        // Reapply on map initialization too, even if the prototype restored its equipment components.
        if (operatorGoggles)
        {
            RemoveComponents(uid, "NightVision", "ShowOperatorIcons", "IdentityBlocker");
            _metadata.SetEntityName(uid, $"decommissioned {display.OriginalName}");
            _metadata.SetEntityDescription(uid, "A display pair with dead optics. No night vision, job display or identity masking.");
            return;
        }
        display.Ammo |= ammo;
        display.Id |= id;
        if (display.Ammo)
        {
            var children = Transform(uid).ChildEnumerator;
            var cartridges = new List<EntityUid>();
            while (children.MoveNext(out var child))
                if (HasComp<AmmoComponent>(child)) cartridges.Add(child);
            foreach (var child in cartridges) Del(child);
            RemoveComponents(uid, "BallisticAmmoProvider", "MagazineAmmoProvider", "ContainerAmmoProvider", "BasicEntityAmmoProvider", "StorageFill");
            _appearance.SetData(uid, AmmoVisuals.AmmoCount, 1);
            _appearance.SetData(uid, AmmoVisuals.AmmoMax, 1);
            _appearance.SetData(uid, AmmoVisuals.HasAmmo, true);
            _appearance.SetData(uid, AmmoVisuals.MagLoaded, true);
        }
        if (display.Id)
            RemoveComponents(uid, "IdCard", "Access", "PresetIdCard", "NanoChatCard", "StationRecordKeyStorage", "AgentIDCard");
        _metadata.SetEntityName(uid, $"decorative {display.OriginalName}");
        _metadata.SetEntityDescription(uid, display.Id
            ? "A decommissioned ID kept for display. It provides no identification, access or messaging."
            : "An inert ammunition display. It cannot hold or supply ammunition.");
    }

    private void NormalizeStims(EntityUid uid)
    {
        if (!TryComp<SolutionComponent>(uid, out var component)) return;
        var solution = component.Solution;
        var canReact = solution.CanReact;
        solution.CanReact = false;
        try
        {
            foreach (var reagent in solution.Contents.ToArray())
            {
                if (reagent.Reagent.Prototype != "RobustHealingMixture" && reagent.Reagent.Prototype != "UltraRobustHealingMixture") continue;
                _solutions.RemoveReagent((uid, component), reagent);
                _solutions.TryAddReagent((uid, component), "HealingMixture", reagent.Quantity);
            }
        }
        finally { solution.CanReact = canReact; }
    }

    private void DecommissionPipBoy(EntityUid uid)
    {
        var display = SpawnNextToOrDrop("ReclamationDecommissionedPipBoy", uid);
        _containers.TryGetContainingContainer(uid, out var outerContainer);

        // Return removable items to the room before deleting the device and its built-in programs.
        foreach (var slot in new[] { "PDA-id", "PDA-pen", "PDA-pai", "Cartridge-Slot" })
        {
            if (!_containers.TryGetContainer(uid, slot, out var container))
                continue;

            foreach (var item in container.ContainedEntities.ToArray())
                _containers.RemoveEntity(uid, item, force: true);
        }

        Del(uid);
        if (outerContainer != null)
            _containers.Insert(display, outerContainer);
    }

    public void Decommission(EntityUid uid)
    {
        if (HasComp<BlueprintComponent>(uid)) { Del(uid); return; }
        if (HasComp<FactionSupplyCrateComponent>(uid)) { Del(uid); return; }
        // Delete parcels without opening them; the mail teleporter machine is deliberately retained.
        if (HasComp<MailComponent>(uid)) { Del(uid); return; }
        if (_tags.HasTag(uid, "MisfitsPipBoy"))
        {
            DecommissionPipBoy(uid);
            return;
        }
        NormalizeStims(uid);
        DecommissionItem(uid);
        if (PreserveToolOrPlushie(uid))
            return;
        DecommissionArmor(uid);
        if (HasComp<MobStateComponent>(uid) || (!HasComp<GunComponent>(uid) && !HasComp<MeleeWeaponComponent>(uid)
            && !HasComp<BunkerDisplayWeaponComponent>(uid))) return;
        EnsureComp<BunkerDisplayWeaponComponent>(uid);
        // Loaded magazines, cartridges and power cells cannot be recovered from a display firearm.
        var children = Transform(uid).ChildEnumerator;
        var contents = new List<EntityUid>();
        while (children.MoveNext(out var child)) contents.Add(child);
        foreach (var child in contents)
        {
            if (HasComp<GunComponent>(child) || HasComp<MeleeWeaponComponent>(child)) Decommission(child);
            else if (HasComp<BallisticAmmoProviderComponent>(child)) DecommissionItem(child);
            else if (HasComp<AmmoComponent>(child) || HasComp<PowerCellComponent>(child)) Del(child);
        }
        foreach (var name in Disabled)
            if (_factory.TryGetRegistration(name, out var registration))
                EntityManager.RemoveComponent(uid, registration.Type);
        if (TryComp<MeleeWeaponComponent>(uid, out var melee))
        {
            melee.Damage = new DamageSpecifier { DamageDict = new() { ["Blunt"] = FixedPoint2.New(1) } };
            melee.BluntStaminaDamageFactor = FixedPoint2.Zero;
            melee.ClickDamageModifier = FixedPoint2.New(1);
            melee.HeavyDamageBaseModifier = 1;
            melee.DisableHeavy = true;
            melee.ResistanceBypass = false;
            Dirty(uid, melee);
        }
    }

    // Plushies inherit a melee attack for their squeak. Other toys also derive from
    // BasePlushie, so check the item family as well as the actual prototype ancestry.
    private bool IsPlushie(EntityUid uid)
    {
        if (MetaData(uid).EntityPrototype is not { } prototype ||
            !prototype.ID.StartsWith("Plushie", StringComparison.Ordinal) ||
            HasComp<GunComponent>(uid) || prototype.Components.ContainsKey("Gun") ||
            prototype.Components.ContainsKey("Explosive"))
            return false;

        foreach (var (id, _) in _prototypes.EnumerateAllParents<EntityPrototype>(prototype.ID, includeSelf: true))
        {
            if (id == "BasePlushie")
                return true;
        }

        return false;
    }

    /// <summary>Keep tools and plushies functional and repair old display conversions.</summary>
    internal bool PreserveToolOrPlushie(EntityUid uid)
    {
        if (!HasComp<BunkerPreservedToolComponent>(uid) && !_tags.HasTag(uid, "Toolbox") && !IsPlushie(uid))
            return false;

        if (!RemComp<BunkerDisplayWeaponComponent>(uid) || MetaData(uid).EntityPrototype is not { } prototype)
            return true;

        // Only these overrides were written by display conversion. Keep other per-item state.
        if (TryComp<MeleeWeaponComponent>(uid, out var melee)
            && prototype.Components.TryGetValue("MeleeWeapon", out var entry)
            && _factory.GetComponent(entry) is MeleeWeaponComponent original)
        {
            melee.Damage = original.Damage;
            melee.BluntStaminaDamageFactor = original.BluntStaminaDamageFactor;
            melee.ClickDamageModifier = original.ClickDamageModifier;
            melee.HeavyDamageBaseModifier = original.HeavyDamageBaseModifier;
            melee.DisableHeavy = original.DisableHeavy;
            melee.ResistanceBypass = original.ResistanceBypass;
            Dirty(uid, melee);
        }
        foreach (var name in RestoreOnTool)
            if (prototype.Components.TryGetValue(name, out var component)
                && _factory.TryGetRegistration(name, out var registration)
                && !EntityManager.HasComponent(uid, registration.Type))
                EntityManager.AddComponent(uid, component);
        return true;
    }
}
