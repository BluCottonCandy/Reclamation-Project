using Content.Server._Misfits.TribalHunt;
using Content.Server._ReclamationProject.Supplies;
using Content.Server.Stack;
using Content.Server.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared._ReclamationProject.Pack;
using Content.Shared.Body.Organ;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Stacks;

namespace Content.Server._ReclamationProject.Pack;

[RegisterComponent]
public sealed partial class PackHuntHarvestComponent : Component
{
    [DataField] public int Points;
}

public sealed class PackHuntTrophySystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly FactionSupplySystem _supplies = default!;
    [Dependency] private readonly StackSystem _stacks = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PackHuntTrophyComponent, ExaminedEvent>((uid, comp, args) =>
            args.PushMarkup(Loc.GetString("pack-hunt-trophy-examine", ("points", comp.Points))));
        SubscribeLocalEvent<PackHuntTrophyComponent, StackSplitEvent>(OnSplit);
        SubscribeLocalEvent<MinorHuntCreatureComponent, BeingGibbedEvent>(OnHuntGibbed);
    }

    private void OnHuntGibbed(EntityUid uid, MinorHuntCreatureComponent source, ref BeingGibbedEvent args)
    {
        if (source.TrophyPoints <= 0)
            return;
        foreach (var part in args.GibbedParts)
            if (HasComp<BodyPartComponent>(part))
                MarkItem(part, source.TrophyPoints);
    }

    private void OnSplit(EntityUid uid, PackHuntTrophyComponent comp, ref StackSplitEvent args)
        => MarkItem(args.NewId, comp.Points);

    public int YieldValue(EntityUid source)
    {
        if (TryComp<MinorHuntCreatureComponent>(source, out var prey))
            return prey.TrophyPoints;
        return HasComp<BodyPartComponent>(source) ? CompOrNull<PackHuntTrophyComponent>(source)?.Points ?? 0 : 0;
    }

    public void MarkStartingEquipment(EntityUid mob, int points)
    {
        var slots = _inventory.GetSlotEnumerator(mob);
        while (slots.MoveNext(out var slot))
            if (slot.ContainedEntity is {} item)
                MarkItem(item, points);
        foreach (var held in _hands.EnumerateHeld(mob))
            MarkItem(held, points);
    }

    public void MarkItem(EntityUid item, int points)
    {
        if (points <= 0 || !HasComp<ItemComponent>(item) || HasComp<OrganComponent>(item) || HasComp<MobStateComponent>(item))
            return;
        var trophy = EnsureComp<PackHuntTrophyComponent>(item);
        trophy.Points = points;
        Dirty(item, trophy);
    }

    public static int OfferValue(string product) => product switch
    {
        "PackHuntEasyOffer" => 10,
        "PackHuntMediumOffer" => 30,
        "PackHuntHardOffer" => 50,
        _ => 0,
    };

    public EntityUid? HeldTrophy(EntityUid hunter, int points)
    {
        foreach (var item in _hands.EnumerateHeld(hunter))
            if (!TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item) &&
                CompOrNull<PackHuntTrophyComponent>(item)?.Points == points)
                return item;
        return null;
    }

    public bool TrySell(EntityUid vendor, EntityUid hunter, string currency, int points)
    {
        if (currency != "Supply points: Pack" || points <= 0 || !_supplies.CanUseVendor(vendor, hunter) ||
            _supplies.Balance(currency) + points > FactionSupplySystem.Capacity || HeldTrophy(hunter, points) is not {} item)
            return false;
        if (TryComp<StackComponent>(item, out var stack) && stack.Count > 1)
            _stacks.SetCount(item, stack.Count - 1, stack);
        else
            Del(item);
        return _supplies.Credit(currency, points);
    }
}
