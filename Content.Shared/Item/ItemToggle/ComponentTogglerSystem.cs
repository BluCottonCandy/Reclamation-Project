using Content.Shared._Reclamation.Bunkers;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle.Components;

namespace Content.Shared.Item.ItemToggle;

/// <summary>
/// Handles <see cref="ComponentTogglerComponent"/> component manipulation.
/// </summary>
public sealed class ComponentTogglerSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;

    [Dependency] private readonly ToggleableClothingSystem _clothing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ComponentTogglerComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<ComponentTogglerComponent, ToggleClothingCheckEvent>(OnCheckAction);
        SubscribeLocalEvent<ComponentTogglerComponent, ItemToggleActivateAttemptEvent>(OnActivateAttempt);
    }

    public bool AppliesToParent(ComponentTogglerComponent toggler, string componentName)
        => toggler.Parent && toggler.Components.ContainsKey(componentName);

    private bool CanUseAttachment(EntityUid item, EntityUid wearer, string slot)
        => !HasComp<BunkerDisplayArmorComponent>(item)
           && _inventory.TryGetSlotEntity(wearer, slot, out var equipped) && equipped == item
           && _inventory.TryGetSlotEntity(wearer, "outerClothing", out var suit)
           // Bunker display suits can spawn a fresh helmet without its own display marker.
           && !HasComp<BunkerDisplayArmorComponent>(suit.Value)
           && TryComp<ToggleableClothingComponent>(suit, out var clothing)
           && _clothing.GetAttachedClothingsList(suit.Value, clothing)?.Contains(item) == true;

    private void OnCheckAction(Entity<ComponentTogglerComponent> ent, ref ToggleClothingCheckEvent args)
    {
        if (ent.Comp.RequiredSuitAttachmentSlot is { } slot && !CanUseAttachment(ent.Owner, args.User, slot))
            args.Cancelled = true;
    }

    private void OnActivateAttempt(Entity<ComponentTogglerComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        if (ent.Comp.RequiredSuitAttachmentSlot is not { } slot)
            return;

        if (args.User is not { } user || !CanUseAttachment(ent.Owner, user, slot))
        {
            args.Cancelled = true;
            return;
        }

        // Never take ownership of an effect from another source.
        foreach (var entry in ent.Comp.Components.Values)
        {
            if (EntityManager.HasComponent(user, entry.Component.GetType()))
                args.Cancelled = true;
        }
    }

    private void OnToggled(Entity<ComponentTogglerComponent> ent, ref ItemToggledEvent args)
    {
        ToggleComponent(ent, args.Activated);
    }

    // Goobstation - Make this system more flexible
    public void ToggleComponent(EntityUid uid, bool activate)
    {
        if (!TryComp<ComponentTogglerComponent>(uid, out var component))
            return;

        var target = component.Parent ? Transform(uid).ParentUid : uid;

        if (component.RequiredSuitAttachmentSlot is { } slot)
        {
            if (activate)
            {
                if (!CanUseAttachment(uid, target, slot))
                    return;

                component.EffectWearer = target;
            }
            else
            {
                if (component.EffectWearer is not { } wearer)
                    return;

                component.EffectWearer = null;
                if (Deleted(wearer))
                    return;

                target = wearer;
            }
        }

        if (activate)
            EntityManager.AddComponents(target, component.Components);
        else
            EntityManager.RemoveComponents(target, component.RemoveComponents ?? component.Components);
    }
}
