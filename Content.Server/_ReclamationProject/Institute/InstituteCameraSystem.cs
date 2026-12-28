// #Reclamation Project - Institute cameras (user, 2026-12-27): they can hide themselves, and an Institute member can
// splice somebody else's camera into Overwatch with a multitool. Only the Institute can do either.
using Content.Server.SurveillanceCamera;
using Content.Shared._ReclamationProject.Institute;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Tools.Components;
using Content.Shared.Verbs;

namespace Content.Server._ReclamationProject.Institute;

public sealed class InstituteCameraSystem : EntitySystem
{
    /// <summary>How visible a hidden camera is. -1 is gone, 1 is plain to see.</summary>
    public const float Hidden = -0.85f;

    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<InstituteWatchedComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<SurveillanceCameraComponent, InteractUsingEvent>(OnSplice);
        SubscribeLocalEvent<SurveillanceCameraComponent, CameraSpliceDoAfterEvent>(OnSpliced);
    }

    /// <summary>Hide it or show it again. Outsiders cannot work the thing at all.</summary>
    private void OnVerbs(Entity<InstituteWatchedComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || ent.Comp.Kind != InstituteWatchKind.Camera
            || !_tech.KnowsTech(args.User) || !HasComp<StealthComponent>(ent))
            return;

        var user = args.User;
        var hiding = IsHidden(ent.Owner);
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(hiding ? "institute-camera-show" : "institute-camera-hide"),
            Priority = 4,
            Act = () => SetHidden(ent.Owner, !hiding, user),
        });
    }

    public bool IsHidden(EntityUid uid)
        => TryComp<StealthComponent>(uid, out var stealth) && stealth.Enabled;

    public void SetHidden(EntityUid uid, bool hidden, EntityUid? user = null)
    {
        if (!TryComp<StealthComponent>(uid, out var stealth))
            return;

        _stealth.SetVisibility(uid, hidden ? Hidden : 1f, stealth);
        _stealth.SetEnabled(uid, hidden, stealth);
        if (user != null)
            _popup.PopupEntity(Loc.GetString(hidden ? "institute-camera-hidden" : "institute-camera-shown"), uid, user.Value);
    }

    /// <summary>A multitool on anybody else's camera splices it into Overwatch.</summary>
    private void OnSplice(Entity<SurveillanceCameraComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || HasComp<InstituteWatchedComponent>(ent) || !HasComp<ToolComponent>(args.Used)
            || !_tech.KnowsTech(args.User))
            return;

        args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, 8f,
            new CameraSpliceDoAfterEvent(), ent, ent, args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });

        if (args.Handled)
            _popup.PopupEntity(Loc.GetString("institute-camera-splicing"), ent, args.User);
    }

    private void OnSpliced(Entity<SurveillanceCameraComponent> ent, ref CameraSpliceDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || HasComp<InstituteWatchedComponent>(ent))
            return;
        args.Handled = true;

        EnsureComp<EyeComponent>(ent);
        var watched = EnsureComp<InstituteWatchedComponent>(ent);
        watched.Kind = InstituteWatchKind.Camera;
        watched.Spliced = true;
        Dirty(ent.Owner, watched);

        _popup.PopupEntity(Loc.GetString("institute-camera-spliced"), ent, args.User);
        _log.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.User):user} spliced {ToPrettyString(ent.Owner):camera} into Institute Overwatch");
    }
}
