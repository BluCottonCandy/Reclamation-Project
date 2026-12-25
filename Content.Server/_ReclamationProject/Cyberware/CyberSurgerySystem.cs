// #Reclamation Project - "Remove an augment" surgery step: takes one augment out per step.
// A working augment comes back out loaded in its implanter (ready to fit again); a broken one is lost.
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Examine;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberSurgerySystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly Robust.Shared.Containers.SharedContainerSystem _containers = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SurgeryStepRemoveAugmentComponent, SurgeryStepEvent>(OnStep);
        SubscribeLocalEvent<SurgeryStepRemoveAugmentComponent, SurgeryCanPerformStepEvent>(OnCanPerform);
        SubscribeLocalEvent<Content.Shared.Implants.Components.ImplantedComponent, ExaminedEvent>(OnExamined);
    }

    /// <summary>
    /// #Reclamation Project - augments stay hidden, except to someone standing over a patient whose chest is
    /// cut open (a surgeon mid-operation): they can see how many augments are wired in.
    /// </summary>
    private void OnExamined(Entity<Content.Shared.Implants.Components.ImplantedComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || args.Examiner == ent.Owner)
            return;

        var open = false;
        foreach (var (part, _) in _body.GetBodyChildrenOfType(ent, BodyPartType.Torso))
        {
            if (HasComp<IncisionOpenComponent>(part))
                open = true;
        }

        if (!open)
            return;

        var count = 0;
        foreach (var _ in _cyber.GetAugments(ent))
            count++;

        if (count > 0)
            args.PushMarkup(Loc.GetString("cyber-surgery-examine-augments", ("count", count)));
    }

    /// <summary>
    /// Only someone with the Cyberneticist trait or someone from the Institute can take augments out
    /// (user, 2026-12-25). Surgery, the augment table and the Institute chamber all ask here.
    /// </summary>
    public bool MayRemove(EntityUid user) => HasComp<CyberneticistComponent>(user) || InstituteTechSystem.KnowsTech(user, EntityManager);

    private void OnCanPerform(Entity<SurgeryStepRemoveAugmentComponent> ent, ref SurgeryCanPerformStepEvent args)
    {
        if (MayRemove(args.User))
            return;

        args.Invalid = StepInvalidReason.MissingSkills;
        args.Popup = Loc.GetString("cyber-remove-no-trait");
    }

    private void OnStep(Entity<SurgeryStepRemoveAugmentComponent> ent, ref SurgeryStepEvent args)
    {
        RemoveOne(args.Body, args.User);
    }

    /// <summary>Takes one augment out of <paramref name="body"/>. Returns what came out (the loose augment), if anything.</summary>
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
    /// A working one comes out as the loose augment, on the floor by the body; a broken one is lost.
    /// </summary>
    public EntityUid? TakeOut(EntityUid body, EntityUid augment, out bool broken)
    {
        broken = TryComp<CyberAugmentComponent>(augment, out var aug) && aug.Broken;
        // Augments are permanent so a plain implanter can't draw them; lift that first.
        TryComp<Content.Shared.Implants.Components.SubdermalImplantComponent>(augment, out var implant);
        if (implant != null)
            implant.Permanent = false;

        // A broken one is scrapped.
        if (broken || !TryComp<Content.Shared.Implants.Components.ImplantedComponent>(body, out var implanted)
            || implanted.ImplantContainer == null)
        {
            _implants.ForceRemove(body, augment);
            _cyber.Recalculate(body);
            return null;
        }

        // #Reclamation Project - a working one comes out as the same loose augment (it keeps its state, so a
        // backdoor cut out of it stays cut), on the floor by the body.
        _containers.Remove(augment, implanted.ImplantContainer, force: true, destination: Transform(body).Coordinates);
        if (implant != null)
        {
            implant.Permanent = true;
            implant.ImplantedEntity = null;
        }

        _cyber.Recalculate(body);
        return augment;
    }
}
