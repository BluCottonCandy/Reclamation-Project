using Content.Shared.Body.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Shared._ReclamationProject.Minutemen;

public sealed class MilitiaArmorInsertSystem : EntitySystem
{
    public const string SlotId = "militia_armor_insert";
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly StaminaSystem _stamina = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, ComponentInit>((uid, comp, _) => _slots.AddItemSlot(uid, SlotId, comp.Slot));
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, ComponentRemove>((uid, comp, _) => _slots.RemoveItemSlot(uid, comp.Slot));
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, GotEquippedEvent>(OnEquip);
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, GotUnequippedEvent>(OnUnequip);
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, EntInsertedIntoContainerMessage>((uid, _, ev) => Refresh(uid, ev.Container.ID));
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, EntRemovedFromContainerMessage>((uid, _, ev) => Refresh(uid, ev.Container.ID));
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, InventoryRelayedEvent<RefreshMovementSpeedModifiersEvent>>(OnSpeed);
        SubscribeLocalEvent<MilitiaInsertWearerComponent, DamageModifyEvent>(OnDamage, before: new[] { typeof(InventorySystem), typeof(SharedBodySystem) });
        SubscribeLocalEvent<MilitiaInsertWearerComponent, BeforeExplodeEvent>(OnExplosion);
        SubscribeLocalEvent<MilitiaArmorInsertComponent, ExaminedEvent>(OnExamineInsert);
        SubscribeLocalEvent<MilitiaInsertCarrierComponent, ExaminedEvent>(OnExamineArmor);
    }

    private void OnEquip(EntityUid uid, MilitiaInsertCarrierComponent comp, GotEquippedEvent ev)
    {
        if (_net.IsServer && ev.Slot == "outerClothing")
            EnsureComp<MilitiaInsertWearerComponent>(ev.Equipee).Carrier = uid;
    }

    private void OnUnequip(EntityUid uid, MilitiaInsertCarrierComponent comp, GotUnequippedEvent ev)
    {
        if (_net.IsServer && TryComp<MilitiaInsertWearerComponent>(ev.Equipee, out var wearer) && wearer.Carrier == uid)
            RemComp<MilitiaInsertWearerComponent>(ev.Equipee);
    }

    private void Refresh(EntityUid uid, string slot)
    {
        if (slot == SlotId && _inventory.TryGetContainingEntity(uid, out var wearer))
            _movement.RefreshMovementSpeedModifiers(wearer.Value);
    }

    private void OnSpeed(EntityUid uid, MilitiaInsertCarrierComponent comp, InventoryRelayedEvent<RefreshMovementSpeedModifiersEvent> ev)
    {
        if (TryComp<MilitiaArmorInsertComponent>(_slots.GetItemOrNull(uid, SlotId), out var plate))
            ev.Args.ModifySpeed(plate.Speed, plate.Speed);
    }

    private void OnDamage(EntityUid uid, MilitiaInsertWearerComponent comp, DamageModifyEvent ev)
    {
        if (ev.Origin != null)
            ev.Damage = ApplyPlate(uid, comp.Carrier, ev.Damage);
    }

    private void OnExplosion(Entity<MilitiaInsertWearerComponent> ent, ref BeforeExplodeEvent ev)
    {
        // The explosion system already copied damage for each recipient and bypasses ordinary armor.
        var remaining = ApplyPlate(ent, ent.Comp.Carrier, ev.Damage);
        ev.Damage.DamageDict = remaining.DamageDict;
    }

    private DamageSpecifier ApplyPlate(EntityUid uid, EntityUid carrier, DamageSpecifier incoming)
    {
        if (_slots.GetItemOrNull(carrier, SlotId) is not {} id ||
            !TryComp<MilitiaArmorInsertComponent>(id, out var plate) ||
            !TryComp<DamageableComponent>(id, out var health) || health.TotalDamage >= plate.MaxDurability ||
            !incoming.AnyPositive())
            return incoming;

        var remaining = new DamageSpecifier();
        var wear = FixedPoint2.Zero;
        var stamina = 0f;
        foreach (var (type, amount) in incoming.DamageDict)
        {
            var absorbed = FixedPoint2.Zero;
            if (amount > 0)
            {
                absorbed = amount * plate.AbsorptionRatios.GetValueOrDefault(type);
                wear += amount * plate.DamageToPlate.GetValueOrDefault(type);
                if (type != "Structural")
                    stamina += amount.Float() * plate.RawStamina + Math.Max(0f, absorbed.Float()) * plate.AbsorbedStamina;
            }

            if (amount != absorbed)
                remaining.DamageDict[type] = amount - absorbed;
        }

        if (stamina > 0)
            _stamina.TakeStaminaDamage(uid, stamina);
        if (wear <= 0)
            return remaining;

        if (health.TotalDamage + wear >= plate.MaxDurability)
            _popup.PopupEntity(Loc.GetString("minutemen-armor-insert-broke", ("plate", id)), uid, uid);
        var damage = new DamageSpecifier();
        damage.DamageDict["Blunt"] = wear;
        _damage.TryChangeDamage(id, damage, ignoreResistances: true, doPartDamage: false);
        return remaining;
    }

    private void OnExamineInsert(EntityUid uid, MilitiaArmorInsertComponent comp, ExaminedEvent ev)
    {
        if (ev.IsInDetailsRange && TryComp<DamageableComponent>(uid, out var health))
            ev.PushMarkup(Loc.GetString("minutemen-armor-insert-condition",
                ("left", Math.Max(0, comp.MaxDurability - health.TotalDamage.Int())), ("max", comp.MaxDurability)));
    }

    private void OnExamineArmor(EntityUid uid, MilitiaInsertCarrierComponent comp, ExaminedEvent ev)
    {
        if (!ev.IsInDetailsRange)
            return;

        ev.PushMarkup(_slots.GetItemOrNull(uid, SlotId) is {} plate
            ? Loc.GetString("minutemen-armor-insert-fitted", ("plate", plate))
            : Loc.GetString("minutemen-armor-insert-empty"));
    }
}
