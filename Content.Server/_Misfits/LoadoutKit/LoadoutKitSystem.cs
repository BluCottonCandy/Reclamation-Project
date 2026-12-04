// #Cythisiax Added - Faction loadouts. Players pick the gear for every slot per character per role on the
// lobby sheet. Recheck stored preferences against the actual spawning role and its earned rank.

using System.Linq;
using Content.Server._Misfits.Clothing.Pins;
using Content.Server.Explosion.Components;
using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Server.Storage.Components;
using Content.Server.UndecidedLoadout.Components;
using Content.Shared._Misfits.Clothing.Pins;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared.Clothing.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Explosion.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Radio.Components; // #Cythisiax Added - keys stay with the old headset
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.UndecidedLoadout;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Misfits.LoadoutKit;

public sealed class LoadoutKitSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly ClothingPinSystem _pins = default!;

    // more than every slot filled is never a real loadout
    private const int MaxPicks = 40;

    private static readonly string[] PocketSlots = { "pocket1", "pocket2" };
    private static readonly string[] PrimarySlots = { "suitstorage", "back" };

    public void ApplyKit(EntityUid mob, string jobId, Content.Shared.Preferences.HumanoidCharacterProfile profile,
        IReadOnlyDictionary<string, TimeSpan> playtime)
    {
        if (LoadoutKitPrototype.ForJob(_proto, jobId) is not { } kit)
            return;

        var saved = profile.RoleGear(jobId);
        if (saved.Count == 0 || saved.Count > MaxPicks)
            return;

        var pin = kit.EarnedPin(_proto, jobId, playtime);
        var counts = new Dictionary<string, int>();
        var picks = new List<LoadoutKitPick>();
        foreach (var pick in saved)
        {
            if (!kit.TryGetSlot(pick.Slot, out var slot) || counts.GetValueOrDefault(pick.Slot) >= slot.Count
                || !kit.Allows(jobId, pick.Slot, pick.Item, pin, playtime))
                continue;

            counts[pick.Slot] = counts.GetValueOrDefault(pick.Slot) + 1;
            picks.Add(pick);
        }

        // worn gear first, uniform before the rest so whatever hangs off it gets put back onto the new one
        var worn = picks
            .Where(p => kit.TryGetSlot(p.Slot, out var s) && s.EquipSlot != null)
            .OrderByDescending(p => kit.TryGetSlot(p.Slot, out var s) && s.EquipSlot == "jumpsuit")
            .ToList();

        foreach (var pick in worn)
        {
            if (kit.TryGetSlot(pick.Slot, out var slot) && slot.EquipSlot is { } equipSlot
                && WearerCanUse(mob, equipSlot)) // #Cythisiax Added - no extra bag without the Pack Mule perk
                SwapWorn(mob, equipSlot, pick.Item);
        }

        var weapons = new List<(string Item, bool Primary)>();
        var misc = new List<string>();
        foreach (var pick in picks)
        {
            if (!kit.TryGetSlot(pick.Slot, out var slot) || slot.EquipSlot != null || pick.Item == LoadoutKitPick.Empty)
                continue;

            if (slot.Column == LoadoutKitColumn.Weapons || slot.Weapon != LoadoutKitWeapon.None) // #Cythisiax Edited - the slot says which weapon it holds
                weapons.Add((pick.Item, slot.Weapon == LoadoutKitWeapon.Primary));
            else
                misc.Add(pick.Item);
        }

        if (weapons.Count > 0)
        {
            RemoveRankKit(mob);
            foreach (var (item, primary) in weapons)
                PlaceWeapon(mob, item, primary);

            foreach (var supply in WeaponSupplies(weapons.Select(w => w.Item).ToList(), jobId, kit))
                Stash(mob, Spawn(supply, _transform.GetMapCoordinates(mob)));
        }

        foreach (var item in misc)
        {
            if (_proto.HasIndex<EntityPrototype>(item))
                PlaceInPocket(mob, Spawn(item, _transform.GetMapCoordinates(mob)));
        }
    }


    #region Worn gear

    // Puts the picked item on in place of whatever's in that spot. When the new one can't be worn the old
    // one stays on and the new one goes in the bag. An empty pick just takes the old one off.
    private void SwapWorn(EntityUid mob, string equipSlot, string item)
    {
        if (item != LoadoutKitPick.Empty && !_proto.HasIndex<EntityPrototype>(item))
            return;

        // #Cythisiax Edited - the swap itself moved to SwapWornWith so normal loadout clothing can use it too
        EntityUid? replacement = item == LoadoutKitPick.Empty ? null : Spawn(item, _transform.GetMapCoordinates(mob));
        if (!SwapWornWith(mob, equipSlot, replacement) && replacement != null)
            Stash(mob, replacement.Value);
    }

    // #Cythisiax Added - Puts a normal loadout clothing pick from the Loadout sheet on in place of what the role
    // wears there, the same way faction gear goes on, so nothing in the old piece is lost and the rank pin stays.
    // Only the worn spots the Loadout sheet has. False when it can't go on anywhere, the caller stashes it then.
    public bool WearInstead(EntityUid mob, EntityUid item)
    {
        if (!TryComp<ClothingComponent>(item, out var clothing)
            || !_inventory.TryGetSlots(mob, out var slots))
            return false;

        var sheetSlots = SheetEquipSlots();
        foreach (var def in slots)
        {
            if (!sheetSlots.Contains(def.Name)
                || (clothing.Slots & def.SlotFlags) == 0
                || !WearerCanUse(mob, def.Name)
                || !_inventory.CanEquip(mob, item, def.Name, out _))
                continue;

            if (SwapWornWith(mob, def.Name, item))
                return true;
        }

        return false;
    }

    // #Cythisiax Added - the worn spots on the Loadout sheet, read off the default layout
    private HashSet<string> SheetEquipSlots()
    {
        var result = new HashSet<string>();
        foreach (var layout in _proto.EnumeratePrototypes<LoadoutKitPrototype>())
        {
            if (!layout.Default)
                continue;

            foreach (var slot in layout.Slots)
            {
                if (slot.EquipSlot is { } equip)
                    result.Add(equip);
            }
        }

        return result;
    }

    // #Cythisiax Added - Swaps what's worn in this spot for the replacement, null takes it off. Whatever hung off
    // the old piece goes back on, what was inside it moves over. False when nothing changed, the old piece
    // stays on then and the replacement is left where it was.
    private bool SwapWornWith(EntityUid mob, string equipSlot, EntityUid? replacement)
    {
        if (!_inventory.TryGetSlots(mob, out var slots))
            return false;

        // what comes off along with it, worn in spots that need this one
        var hanging = new List<(string Slot, EntityUid Item)>();
        foreach (var def in slots)
        {
            if (def.DependsOn == equipSlot && _inventory.TryGetSlotEntity(mob, def.Name, out var dependent))
                hanging.Add((def.Name, dependent.Value));
        }

        EntityUid? old = null;
        if (_inventory.TryGetSlotEntity(mob, equipSlot, out var current))
        {
            // Nothing on the neck never takes the rank pin off
            if (replacement == null && IsRankPin(current.Value))
                return false;

            if (!_inventory.TryUnequip(mob, equipSlot, out old, silent: true, force: true))
                return false;
        }

        if (replacement != null && !_inventory.TryEquip(mob, replacement.Value, equipSlot, silent: true))
        {
            if (old != null)
                _inventory.TryEquip(mob, old.Value, equipSlot, silent: true, force: true);
            PutBack(mob, hanging);
            return false;
        }

        PutBack(mob, hanging);

        if (old == null)
            return true;

        // a rank pin that was on the neck goes onto their armor or uniform instead
        if (IsRankPin(old.Value))
        {
            Stash(mob, old.Value);
            return true;
        }

        MoveContents(mob, old.Value, replacement);
        Del(old.Value);
        return true;
    }

    private bool IsRankPin(EntityUid item)
    {
        return HasComp<ClothingPinComponent>(item);
    }

    private void PutBack(EntityUid mob, List<(string Slot, EntityUid Item)> hanging)
    {
        foreach (var (slot, item) in hanging)
        {
            if (TerminatingOrDeleted(item) || _inventory.TryGetSlotEntity(mob, slot, out _))
                continue;

            if (!_inventory.TryEquip(mob, item, slot, silent: true, force: true))
                Stash(mob, item);
        }
    }

    // Whatever was inside the old piece goes into the new one, or the bag, or their hands. Pins move over
    // to the new piece, a rank pin that won't fit there goes wherever a rank pin can go.
    private void MoveContents(EntityUid mob, EntityUid from, EntityUid? to)
    {
        if (!TryComp<ContainerManagerComponent>(from, out var manager))
            return;

        foreach (var container in manager.Containers.Values.ToList())
        {
            foreach (var inside in container.ContainedEntities.ToList())
            {
                // power armor helmets and the like belong to the old piece and go with it
                if (HasComp<AttachedClothingComponent>(inside))
                    continue;

                // #Cythisiax Fixed - encryption keys stay in the old headset and go with it. The new headset comes
                // with its own faction keys, and the unremovable (UR) ones ended up stuck in the player's hand.
                if (container.ID == EncryptionKeyHolderComponent.KeyContainerName || HasComp<EncryptionKeyComponent>(inside))
                    continue;

                if (!_container.Remove(inside, container, force: true))
                    continue;

                if (TryComp<ClothingPinComponent>(inside, out var pin))
                {
                    if (to != null && TryComp<ClothingComponent>(to, out var clothing)
                        && _pins.TryAttachPin(inside, pin, (to.Value, clothing), mob))
                        continue;

                    if (IsRankPin(inside))
                    {
                        Stash(mob, inside);
                        continue;
                    }
                }

                if (to == null || !_storage.Insert(to.Value, inside, out _, playSound: false))
                    Stash(mob, inside);
            }
        }
    }

    #endregion

    #region Weapons and misc

    private void PlaceWeapon(EntityUid mob, string item, bool primary)
    {
        if (!_proto.HasIndex<EntityPrototype>(item))
            return;

        var weapon = Spawn(item, _transform.GetMapCoordinates(mob));
        if (primary)
        {
            foreach (var slot in PrimarySlots)
            {
                if (!_inventory.TryGetSlotEntity(mob, slot, out _)
                    && _inventory.TryEquip(mob, weapon, slot, silent: true))
                    return;
            }
        }
        else if (_inventory.TryGetSlotEntity(mob, "belt", out var belt)
                 && _storage.Insert(belt.Value, weapon, out _, playSound: false))
        {
            return;
        }

        PlaceInPocket(mob, weapon);
    }

    private void PlaceInPocket(EntityUid mob, EntityUid item)
    {
        foreach (var slot in PocketSlots)
        {
            if (!_inventory.TryGetSlotEntity(mob, slot, out _)
                && _inventory.TryEquip(mob, item, slot, silent: true))
                return;
        }

        Stash(mob, item);
    }

    // into the bag, then their hands, then the floor at their feet
    private void Stash(EntityUid mob, EntityUid item)
    {
        if (_inventory.TryGetSlotEntity(mob, "back", out var bag) && _storage.Insert(bag.Value, item, out _, playSound: false))
            return;

        if (!_hands.TryPickupAnyHand(mob, item))
            _transform.DropNextTo(item, mob);
    }

    // #Cythisiax Added - whether the wearer has what the slot asks of them, like Pack Mule for the extra bag
    private bool WearerCanUse(EntityUid mob, string equipSlot)
    {
        return _inventory.TryGetSlot(mob, equipSlot, out _);
    }

    private void RemoveRankKit(EntityUid mob)
    {
        foreach (var slot in PocketSlots)
        {
            // #Cythisiax Edited - only kits that hand out weapons go, clothing only kits stay
            if (_inventory.TryGetSlotEntity(mob, slot, out var item)
                && TryComp<UndecidedLoadoutBackpackComponent>(item, out var rankKit)
                && KitHasWeapon(rankKit))
                Del(item.Value);
        }
    }

    // #Cythisiax Added - whether any set in a pocket kit hands out a gun or melee weapon
    private bool KitHasWeapon(UndecidedLoadoutBackpackComponent rankKit)
    {
        foreach (var setId in rankKit.PossibleSets)
        {
            if (!_proto.TryIndex<UndecidedLoadoutBackpackSetPrototype>(setId, out var set))
                continue;

            foreach (var content in set.Content)
            {
                if (!_proto.TryIndex<EntityPrototype>(content, out var crate)
                    || !crate.TryComp<SpawnItemsOnUseComponent>(out var spawns, _factory))
                    continue;

                foreach (var entry in spawns.Items)
                {
                    if (entry.PrototypeId is { } id && _proto.TryIndex<EntityPrototype>(id, out var proto) && IsWeapon(proto))
                        return true;
                }
            }
        }

        return false;
    }

    // The ammo and supplies that come with each picked weapon in its usual rank kit set. Looks in the
    // faction's rank kits first. A weapon none of them carry falls back to any set in the game, ammo only.
    private List<EntProtoId> WeaponSupplies(List<string> weapons, string job, LoadoutKitPrototype kit)
    {
        var sets = RankKitSets(job);
        foreach (var other in kit.JobTiers.Keys)
        {
            foreach (var set in RankKitSets(other))
            {
                if (!sets.Contains(set))
                    sets.Add(set);
            }
        }

        var allSets = _proto.EnumeratePrototypes<UndecidedLoadoutBackpackSetPrototype>().Select(s => s.ID).ToList();
        var result = new List<EntProtoId>();
        var first = true;
        foreach (var weapon in weapons)
        {
            var own = true;
            var kitItems = FindSetKit(weapon, sets);
            if (kitItems == null)
            {
                own = false;

                // #Cythisiax Added - no rank kit of the faction carries it, two spares of what it comes loaded with
                if (SpareMagazine(weapon) is { } spare)
                {
                    result.Add(spare);
                    result.Add(spare);
                    first = false;
                    continue;
                }

                kitItems = FindSetKit(weapon, allSets);
                if (kitItems == null)
                    continue;
            }

            foreach (var entry in kitItems)
            {
                if (entry.PrototypeId is not { } id || !_proto.TryIndex<EntityPrototype>(id, out var proto)
                    || IsWeapon(proto) || !IsAmmo(proto) && (!first || !own || !IsSupply(proto)))
                    continue;

                for (var i = 0; i < Math.Max(1, entry.Amount); i++)
                    result.Add(id);
            }

            first = false;
        }

        return result;
    }

    // the weapon sets the role's rank kit offers, read off its starting gear
    private List<string> RankKitSets(string job)
    {
        var result = new List<string>();
        if (!_proto.TryIndex<JobPrototype>(job, out var jobProto)
            || jobProto.StartingGear is not { } gearId
            || !_proto.TryIndex(gearId, out var gear))
            return result;

        foreach (var item in gear.Equipment.Values)
        {
            if (!_proto.TryIndex<EntityPrototype>(item, out var proto)
                || !proto.TryComp<UndecidedLoadoutBackpackComponent>(out var rankKit, _factory))
                continue;

            foreach (var set in rankKit.PossibleSets)
                result.Add(set.Id);
        }

        return result;
    }

    // #Cythisiax Added - the magazine or cell the weapon comes loaded with, when it takes one
    private EntProtoId? SpareMagazine(string weapon)
    {
        if (!_proto.TryIndex<EntityPrototype>(weapon, out var proto)
            || !proto.TryComp<ItemSlotsComponent>(out var slotsComp, _factory))
            return null;

        // read the slot list once, the prototype copy is only looked at, never changed
        var slots = slotsComp.Slots;
        if (!slots.TryGetValue("gun_magazine", out var magazine)
            || magazine.StartingItem is not { } item
            || !_proto.HasIndex<EntityPrototype>(item))
            return null;

        return item;
    }

    private List<EntitySpawnEntry>? FindSetKit(string weapon, List<string> sets)
    {
        foreach (var setId in sets)
        {
            if (!_proto.TryIndex<UndecidedLoadoutBackpackSetPrototype>(setId, out var set))
                continue;

            foreach (var content in set.Content)
            {
                if (_proto.TryIndex<EntityPrototype>(content, out var crate)
                    && crate.TryComp<SpawnItemsOnUseComponent>(out var spawns, _factory)
                    && spawns.Items.Any(e => e.PrototypeId == weapon))
                    return spawns.Items;
            }
        }

        return null;
    }

    private bool IsWeapon(EntityPrototype proto)
    {
        return proto.TryComp<GunComponent>(out _, _factory)
            || proto.TryComp<MeleeWeaponComponent>(out _, _factory);
    }

    // the everyday stuff in a set, anything that isn't worn and doesn't blow up
    private bool IsSupply(EntityPrototype proto)
    {
        return !proto.TryComp<ClothingComponent>(out _, _factory)
            && !proto.TryComp<OnUseTimerTriggerComponent>(out _, _factory)
            && !proto.TryComp<ExplosiveComponent>(out _, _factory);
    }

    private bool IsAmmo(EntityPrototype proto)
    {
        return proto.TryComp<BallisticAmmoProviderComponent>(out _, _factory)
            || proto.TryComp<CartridgeAmmoComponent>(out _, _factory)
            || proto.TryComp<BatteryComponent>(out _, _factory);
    }

    #endregion
}
