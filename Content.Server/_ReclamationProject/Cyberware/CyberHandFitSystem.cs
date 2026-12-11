// #Reclamation Project - fitting a bare augment by hand: hold the augment, click the person, wait.
// Same slot and limit checks as an implanter, and the same infection risk as any hand install
// (only the Augment chamber is clean).
using Content.Server.Popups;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Body.Components;
using Content.Shared.DoAfter;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction;
using Content.Shared.Popups;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberHandFitSystem : EntitySystem
{
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _subdermal = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    /// <summary>Seconds to fit an augment by hand.</summary>
    public static readonly TimeSpan FitTime = TimeSpan.FromSeconds(10);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberAugmentComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<CyberAugmentComponent, CyberHandFitDoAfterEvent>(OnDoAfter);
    }

    private void OnAfterInteract(Entity<CyberAugmentComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<BodyComponent>(target))
            return;

        args.Handled = true;
        if (!CheckFit(ent, target, args.User))
            return;

        _popup.PopupEntity(Loc.GetString("cyber-hand-fit-start", ("augment", ent.Owner), ("target", target)), target, args.User);
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, FitTime, new CyberHandFitDoAfterEvent(), ent, target: target, used: ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BreakOnHandChange = true,
        });
    }

    private bool CheckFit(Entity<CyberAugmentComponent> ent, EntityUid target, EntityUid user)
    {
        if (ent.Comp.Body != null)
            return false; // already in someone

        if (_cyber.CanFit(target, ent, ent.Comp, out var reason))
            return true;

        _popup.PopupEntity(Loc.GetString(reason), target, user, PopupType.MediumCaution);
        return false;
    }

    private void OnDoAfter(Entity<CyberAugmentComponent> ent, ref CyberHandFitDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target
            || !TryComp<SubdermalImplantComponent>(ent, out var implant))
            return;

        args.Handled = true;
        if (!CheckFit(ent, target, args.User))
            return;

        // No CyberCleanInstall here: a hand install can get infected (see CyberwareSystem.OnImplanted).
        _subdermal.ForceImplant(target, ent, implant);
        _popup.PopupEntity(Loc.GetString("cyber-hand-fit-done", ("augment", ent.Owner), ("target", target)), target, args.User);
    }

    /// <summary>For tests and admin tools: fit it right now, as if the hand install finished.</summary>
    public bool FitNow(EntityUid augment, EntityUid target, EntityUid user)
    {
        if (!TryComp<CyberAugmentComponent>(augment, out var aug) || !TryComp<SubdermalImplantComponent>(augment, out var implant)
            || !CheckFit((augment, aug), target, user))
            return false;

        _subdermal.ForceImplant(target, augment, implant);
        return true;
    }
}
