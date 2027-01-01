using Content.Server._Misfits.TribalHunt;
using Content.Server.Nutrition.Components;
using Content.Server.Paper;
using Content.Server.Popups;
using Content.Server.Stack;
using Content.Server.Storage.Components;
using Content.Shared._ReclamationProject.Hunting;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Lock;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Content.Shared.Tools.Components;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Hunting;

[RegisterComponent]
public sealed partial class WastelandBoardComponent : Component
{
    public TimeSpan Ready;
}

[RegisterComponent]
public sealed partial class TribalBuyerComponent : Component { }

[RegisterComponent]
public sealed partial class HuntSaleCrateComponent : Component { }

[RegisterComponent]
public sealed partial class RabbitSnareComponent : Component
{
    public TimeSpan? Ready;
}

[RegisterComponent]
public sealed partial class WastelandWarrantComponent : Component
{
    public int Offer;
    public string Location = "";
    public readonly List<EntityUid> Targets = new();
    public readonly HashSet<EntityUid> Dead = new();
    public bool Paid;
}

[RegisterComponent]
public sealed partial class BountyQuarryComponent : Component
{
    public EntityUid Paper;
}

public sealed class WastelandHuntingSystem : EntitySystem
{
    [Dependency] private readonly LegendaryCreatureSpawnerSystem _sites = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _clock = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<WastelandBoardComponent>(HuntDeskKey.Board, s => s.Event<HuntRequest>(Board));
        Subs.BuiEvents<TribalBuyerComponent>(HuntDeskKey.Buyer, s => s.Event<HuntRequest>(Sell));
        Subs.BuiEvents<RabbitSnareComponent>(HuntDeskKey.Snare, s => s.Event<HuntRequest>(Trap));
        SubscribeLocalEvent<BountyQuarryComponent, MobStateChangedEvent>(OnState);
    }

    private void Tell(EntityUid user, string message) => _popup.PopupEntity(message, user, user);

    private void Pay(EntityUid user, int amount)
    {
        foreach (var cash in _stacks.SpawnMultiple("N14CurrencyCap", amount, Transform(user).Coordinates))
            _hands.TryPickupAnyHand(user, cash);
        Tell(user, $"Paid {amount} caps.");
    }

    private void Board(EntityUid uid, WastelandBoardComponent board, HuntRequest msg)
    {
        var user = msg.Actor;
        if (!_interaction.InRangeUnobstructed(user, uid))
            return;

        if (msg.Choice == -1)
        {
            if (!_hands.TryGetActiveItem(user, out var held) || held is not { } paper ||
                !TryComp<WastelandWarrantComponent>(paper, out var job) || job.Paid ||
                EntityManager.IsQueuedForDeletion(paper) || job.Targets.Count == 0 ||
                job.Dead.Count != job.Targets.Count)
            {
                Tell(user, "Hold the completed original contract in your active hand.");
                return;
            }

            job.Paid = true;
            QueueDel(paper);
            Pay(user, HuntOffers.List[job.Offer].Reward);
            return;
        }

        if ((uint) msg.Choice >= HuntOffers.List.Length)
            return;
        if (_clock.CurTime < board.Ready)
        {
            Tell(user, "New postings appear every 30 seconds.");
            return;
        }

        var offer = HuntOffers.List[msg.Choice];
        var origin = _transform.GetMapCoordinates(uid);
        var live = 0;
        var query = EntityQueryEnumerator<BountyQuarryComponent, MobStateComponent>();
        while (query.MoveNext(out var mob, out _, out var state))
        {
            if (state.CurrentState != MobState.Dead && Transform(mob).MapID == origin.MapId)
                live++;
        }
        if (live + offer.Count > 24)
        {
            Tell(user, "Too many outstanding hunts in this area.");
            return;
        }

        var sites = _sites.BountySites(origin, offer.Count);
        if (sites.Count != offer.Count)
        {
            Tell(user, "No safe hunting grounds nearby.");
            return;
        }

        board.Ready = _clock.CurTime + TimeSpan.FromSeconds(30);
        var slip = Spawn("WastelandBountyPaper", Transform(user).Coordinates);
        var warrant = EnsureComp<WastelandWarrantComponent>(slip);
        warrant.Offer = msg.Choice;
        var pos = _transform.ToMapCoordinates(sites[0]).Position;
        var delta = pos - origin.Position;
        warrant.Location = $"Last seen at ({pos.X:F0}, {pos.Y:F0}), " +
            $"{Math.Abs(delta.X):F0} {(delta.X < 0 ? "west" : "east")}, " +
            $"{Math.Abs(delta.Y):F0} {(delta.Y < 0 ? "south" : "north")} of the board.";
        foreach (var site in sites)
        {
            var target = Spawn(offer.Id, site);
            warrant.Targets.Add(target);
            EnsureComp<BountyQuarryComponent>(target).Paper = slip;
        }
        Write(slip, warrant);
        _hands.TryPickupAnyHand(user, slip);
        Tell(user, "Check your contract for the hunting grounds.");
    }

    private void OnState(EntityUid uid, BountyQuarryComponent quarry, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead &&
            TryComp<WastelandWarrantComponent>(quarry.Paper, out var warrant) &&
            !warrant.Paid && warrant.Targets.Contains(uid) && warrant.Dead.Add(uid))
            Write(quarry.Paper, warrant);
    }

    private void Write(EntityUid uid, WastelandWarrantComponent job)
    {
        var offer = HuntOffers.List[job.Offer];
        var lines = new List<string> { $"WASTELAND BOUNTY — {offer.Reward} caps", job.Location };
        for (var i = 0; i < job.Targets.Count; i++)
            lines.Add($"{offer.Name} #{i + 1} — {(job.Dead.Contains(job.Targets[i]) ? "DEAD" : "Wanted")}");
        lines.Add(job.Dead.Count == job.Targets.Count
            ? "Complete. Return this original to a bounty board for payment."
            : "Payment to the bearer after all targets are dead.");
        _paper.SetContent(uid, string.Join("\n", lines));
    }

    private void Sell(EntityUid uid, TribalBuyerComponent buyer, HuntRequest msg)
    {
        var user = msg.Actor;
        if (!_interaction.InRangeUnobstructed(user, uid))
            return;

        var pending = new System.Collections.Generic.Stack<EntityUid>();
        if (msg.Choice == 0)
        {
            foreach (var held in _hands.EnumerateHeld(user))
                pending.Push(held);
            var slots = _inventory.GetSlotEnumerator(user);
            while (slots.NextItem(out var equipped))
                pending.Push(equipped);
        }
        else if (msg.Choice == 1)
        {
            if (!_pulling.TryGetPulledEntity(user, out var pulled) || pulled is not { } crate ||
                !HasComp<HuntSaleCrateComponent>(crate) || !TryComp<EntityStorageComponent>(crate, out var storage) ||
                !_interaction.InRangeUnobstructed(user, crate) || Sealed(crate))
            {
                Tell(user, "Pull an unlocked, unwelded crate to sell its contents.");
                return;
            }
            foreach (var child in storage.Contents.ContainedEntities)
                pending.Push(child);
        }
        else
            return;

        var amount = 0;
        var seen = new HashSet<EntityUid>();
        while (pending.TryPop(out var item))
        {
            if (!seen.Add(item) || TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) ||
                HasComp<MobStateComponent>(item) || Sealed(item))
                continue;
            if (TryComp<StorageComponent>(item, out var bag))
            {
                foreach (var child in bag.Container.ContainedEntities)
                    pending.Push(child);
                continue;
            }

            if (TryComp<StackComponent>(item, out var stack) &&
                stack.StackTypeId.Id is "Leather" or "RawLeather" or "TribalLegendaryLeather")
                amount += stack.Count * 8;
            else if (HasComp<FoodComponent>(item) && (_tags.HasTag(item, "Meat") ||
                     MetaData(item).EntityPrototype?.ID.Contains("FoodMeat") == true))
                amount += 7 * (stack?.Count ?? 1);
            else
                continue;

            QueueDel(item);
        }

        if (amount > 0)
            Pay(user, amount);
        else
            Tell(user, "No meat or leather found.");
    }

    private bool Sealed(EntityUid uid) =>
        TryComp<LockComponent>(uid, out var padlock) && padlock.Locked ||
        TryComp<WeldableComponent>(uid, out var weld) && weld.IsWelded;

    private void Trap(EntityUid uid, RabbitSnareComponent snare, HuntRequest msg)
    {
        if (msg.Choice != 0 || !_interaction.InRangeUnobstructed(msg.Actor, uid))
            return;
        if (snare.Ready is not { } ready)
        {
            snare.Ready = _clock.CurTime + TimeSpan.FromMinutes(3);
            Tell(msg.Actor, "Snare set. Check back in three minutes.");
        }
        else if (_clock.CurTime < ready)
            Tell(msg.Actor, $"Check again in {Math.Ceiling((ready - _clock.CurTime).TotalSeconds)} seconds.");
        else
        {
            snare.Ready = null;
            var meat = Spawn("N14FoodMeatRadRaw", Transform(msg.Actor).Coordinates);
            _hands.TryPickupAnyHand(msg.Actor, meat);
            Tell(msg.Actor, "You harvested a rabbit. Set the snare again to keep hunting.");
        }
    }
}
