using Content.Server._NC.Trade;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind.Components;
using Content.Shared.Roles.Jobs;
using Content.Shared.Stacks;
using Content.Shared.Verbs;

namespace Content.Server._ReclamationProject.Supplies;

[RegisterComponent]
public sealed partial class CapRegisterComponent : Component
{
    [DataField] public int Proceeds;

    // Preserve tenths across sales and withdrawals at this machine.
    [DataField] public int SaleRemainder;

    public int RecordSale(int gross)
    {
        var tenths = (long) gross + SaleRemainder;
        var fee = (int) (tenths / 10);
        SaleRemainder = (int) (tenths % 10);
        Proceeds += fee;
        return fee;
    }
}

public sealed class CapRegisterSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;
    [Dependency] private readonly SharedJobSystem _jobs = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CapRegisterComponent, GetVerbsEvent<AlternativeVerb>>(GetWithdrawVerb);
    }

    private IEnumerable<EntityUid> HeldCaps(EntityUid user)
    {
        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (!TerminatingOrDeleted(item) && TryComp<StackComponent>(item, out var stack) &&
                stack.StackTypeId == "Caps" && !stack.Unlimited && stack.Count > 0)
                yield return item;
        }
    }

    public int Balance(EntityUid user) =>
        (int) Math.Min(int.MaxValue, HeldCaps(user).Sum(item => (long) Comp<StackComponent>(item).Count));

    public bool TryPay(EntityUid user, CapRegisterComponent register, int amount)
    {
        if (amount <= 0 || register.Proceeds > int.MaxValue - amount || Balance(user) < amount)
            return false;

        var remaining = amount;
        foreach (var item in HeldCaps(user).ToArray())
        {
            if (!TryComp<StackComponent>(item, out var stack))
                continue;

            var take = Math.Min(remaining, stack.Count);
            if (!_stacks.Use(item, take, stack))
                break;

            remaining -= take;
            if (remaining == 0)
                return true;
        }

        Refund(user, amount - remaining);
        return false;
    }

    public void Refund(EntityUid user, int amount)
    {
        if (amount > 0)
            EntityManager.System<NcStoreLogicSystem>().GiveCurrency(user, "Caps", amount);
    }

    private bool IsRailroad(EntityUid user) =>
        TryComp<MindContainerComponent>(user, out var mind) &&
        _jobs.MindTryGetJob(mind.Mind, out _, out var job) &&
        job.ID.StartsWith("Railroad", StringComparison.Ordinal);

    private void GetWithdrawVerb(Entity<CapRegisterComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Proceeds <= 0 || !IsRailroad(user))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("reclamation-withdraw-caps", ("amount", ent.Comp.Proceeds)),
            Act = () =>
            {
                if (!IsRailroad(user) || !TryComp<CapRegisterComponent>(ent.Owner, out var register))
                    return;

                var amount = register.Proceeds;
                register.Proceeds = 0;
                Refund(user, amount);
            },
        });
    }
}
