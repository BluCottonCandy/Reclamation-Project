using Content.Server.Ghost.Roles.Components;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared._ReclamationProject.Pack;
using Content.Shared.Interaction;
using Content.Shared._Misfits.NPC;

namespace Content.Server.NPC.Systems;

[RegisterComponent]
public sealed partial class BrotherhoodHoundComponent : Component
{
    public bool Waiting;
}

[RegisterComponent]
public sealed partial class BrotherhoodHoundCrateComponent : Component;

public sealed partial class NPCSystem
{
    private void OnHoundmasterStartup(Entity<BrotherhoodHoundmasterComponent> ent, ref ComponentStartup args)
    {
        for (var i = 0; i < ent.Comp.Hounds.Length; i++)
            TryIssueHound(ent, i);
    }

    // Keep ownership independent of follow orders. A dismissed, contained or
    // critically wounded dog still occupies its slot.
    private bool FreeHoundSlot(EntityUid? hound) =>
        hound is not { } uid || TerminatingOrDeleted(uid) || _mobState.IsDead(uid);

    public bool CanIssueHound(EntityUid user) =>
        TryComp<BrotherhoodHoundmasterComponent>(user, out var handler) &&
        Array.Exists(handler.Hounds, FreeHoundSlot);

    private void OnOpenHoundCrate(Entity<BrotherhoodHoundCrateComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || TerminatingOrDeleted(ent.Owner))
            return;

        args.Handled = true;
        if (!TryComp<BrotherhoodHoundmasterComponent>(args.User, out var handler))
        {
            _popup.PopupEntity(Loc.GetString("bos-hound-handler-only"), ent.Owner, args.User);
            return;
        }

        var slot = Array.FindIndex(handler.Hounds, FreeHoundSlot);
        if (slot < 0)
        {
            _popup.PopupEntity(Loc.GetString("bos-hound-full"), ent.Owner, args.User);
            return;
        }

        if (TryIssueHound((args.User, handler), slot, ent.Owner))
            QueueDel(ent.Owner);
    }

    private void CallWaitingHound(EntityUid user, EntityUid dog)
    {
        if (TryComp<BrotherhoodHoundComponent>(dog, out var hound) && hound.Waiting &&
            TryComp<RecruitedFollowerComponent>(dog, out var recruited) && recruited.Commander == user &&
            TryComp<HTNComponent>(dog, out var htn) && _mobState.IsAlive(dog))
            ApplyFollowerOrder(dog, user, htn, recruited, FollowerOrderType.Follow);
    }

    private bool TryIssueHound(Entity<BrotherhoodHoundmasterComponent> handler, int slot, EntityUid? crate = null)
    {
        var previous = handler.Comp.Hounds[slot];
        if (!FreeHoundSlot(previous))
            return false;

        var dog = Spawn("BrotherhoodWarhound", Transform(crate ?? handler.Owner).Coordinates);
        // The ordinary Brotherhood pet prototype also offers a ghost role.
        RemComp<GhostTakeoverAvailableComponent>(dog);
        RemComp<GhostRoleComponent>(dog);
        Comp<BrotherhoodHoundComponent>(dog).Waiting = crate != null;
        handler.Comp.Hounds[slot] = dog;
        AddComp(dog, new FollowerAutoRecruitComponent { Commander = handler.Owner });
        if (!HasComp<RecruitedFollowerComponent>(dog))
        {
            handler.Comp.Hounds[slot] = previous;
            QueueDel(dog);
            return false;
        }

        // A revived predecessor must not become a third follower.
        if (previous is { } old && !TerminatingOrDeleted(old) && TryComp<HTNComponent>(old, out var htn))
            StopFollowingUser(old, handler.Owner, htn, showPopup: false);

        return true;
    }
}
