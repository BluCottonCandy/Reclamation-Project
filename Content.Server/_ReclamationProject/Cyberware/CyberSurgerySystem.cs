// #Reclamation Project - "Remove an augment" surgery step: takes one augment out per step.
// A working augment comes back out loaded in its implanter (ready to fit again); a broken one is lost.
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;
using Content.Shared._Shitmed.Medical.Surgery;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberSurgerySystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SurgeryStepRemoveAugmentComponent, SurgeryStepEvent>(OnStep);
    }

    private void OnStep(Entity<SurgeryStepRemoveAugmentComponent> ent, ref SurgeryStepEvent args)
    {
        RemoveOne(args.Body, args.User);
    }

    /// <summary>Takes one augment out of <paramref name="body"/>. Returns what came out (the implanter), if anything.</summary>
    public EntityUid? RemoveOne(EntityUid body, EntityUid? user)
    {
        foreach (var (augment, _) in _cyber.GetAugments(body))
        {
            var result = TakeOut(body, augment, out var broken);
            if (result != null && user != null)
                _hands.TryPickupAnyHand(user.Value, result.Value);

            if (user != null)
                _popup.PopupEntity(Loc.GetString(broken ? "cyber-surgery-removed-broken" : "cyber-surgery-removed"), body, user.Value);
            return result;
        }

        return null;
    }

    /// <summary>
    /// #Reclamation Project - takes this one augment out of <paramref name="body"/> (surgery and the augment chamber).
    /// A working one comes back loaded in its implanter, on the floor by the body; a broken one is lost.
    /// </summary>
    public EntityUid? TakeOut(EntityUid body, EntityUid augment, out bool broken)
    {
        broken = TryComp<CyberAugmentComponent>(augment, out var aug) && aug.Broken;
        var proto = MetaData(augment).EntityPrototype?.ID;
        // Augments are permanent so a plain implanter can't draw them; lift that first.
        if (TryComp<Content.Shared.Implants.Components.SubdermalImplantComponent>(augment, out var implant))
            implant.Permanent = false;
        _implants.ForceRemove(body, augment);
        _cyber.Recalculate(body);

        if (broken || proto == null || !_proto.HasIndex<EntityPrototype>(proto + "Implanter"))
            return null;

        return Spawn(proto + "Implanter", Transform(body).Coordinates);
    }
}
