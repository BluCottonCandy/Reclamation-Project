// #Reclamation Project - advanced changelings can tell who else is a changeling (user, 2026-12-24).
// Examining somebody tells them, and Sense changelings marks everyone in view. Disguises, borrowed bodies, creature
// shapes and slugs don't hide it. Everything is decided on the server, so nobody else's game knows who is one.
using Content.Server._ReclamationProject.FEV;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Polymorph.Components;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;

namespace Content.Server._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingCellsSystem
{
    [Dependency] private readonly ExamineSystemShared _examine = default!;

    public const float SenseRange = 12f;

    private void InitializeSense()
    {
        SubscribeLocalEvent<SkinWalkerPredatorComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<ChangelingCellsComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<ChangelingSlugComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<PolymorphedEntityComponent, ExaminedEvent>(OnExaminedShape);

        SubscribeLocalEvent<SkinWalkerPredatorComponent, ChangelingSenseEvent>(OnSense);
        SubscribeLocalEvent<ChangelingCellsComponent, ChangelingSenseEvent>(OnSense);
    }

    /// <summary>Whether this is a changeling in any shape, and if so, whether it is an advanced one.</summary>
    public bool IsChangeling(EntityUid uid, out bool advanced)
    {
        advanced = false;
        if (EntityManager.System<ShapeshifterStrainSystem>().OwnBody(uid) is not { } own)
            return false;
        advanced = TryComp<ChangelingSlugComponent>(own, out var slug) ? !slug.State.Weak : IsAdvanced(own);
        return true;
    }

    public bool CanSense(EntityUid user, EntityUid target, out bool advanced)
    {
        advanced = false;
        var strain = EntityManager.System<ShapeshifterStrainSystem>();
        return user != target && IsChangeling(user, out var able) && able &&
               IsChangeling(target, out advanced) && strain.OwnBody(user) != strain.OwnBody(target);
    }

    private void OnExamined<T>(Entity<T> ent, ref ExaminedEvent args) where T : IComponent
    {
        if (CanSense(args.Examiner, ent, out var advanced))
            args.PushMarkup(Loc.GetString(advanced ? "changeling-sense-examine-advanced" : "changeling-sense-examine"), -10);
    }

    private void OnExaminedShape(Entity<PolymorphedEntityComponent> ent, ref ExaminedEvent args)
    {
        // The ones above already answer for these.
        if (!HasComp<SkinWalkerPredatorComponent>(ent) && !HasComp<ChangelingCellsComponent>(ent) &&
            !HasComp<ChangelingSlugComponent>(ent) && !HasComp<SkinWalkerCentaurComponent>(ent))
            OnExamined(ent, ref args);
    }

    private void OnSense<T>(Entity<T> ent, ref ChangelingSenseEvent args) where T : IComponent
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;
        args.Handled = true;
        var found = SenseNearby(ent);
        foreach (var (target, advanced) in found)
        {
            _popup.PopupEntity(Loc.GetString(advanced ? "changeling-sense-mark-advanced" : "changeling-sense-mark"), target, ent, PopupType.LargeCaution);
        }
        if (found.Count == 0)
            _popup.PopupEntity(Loc.GetString("changeling-sense-nobody"), ent, ent);
    }

    /// <summary>Every other changeling they can see from here.</summary>
    public List<(EntityUid Target, bool Advanced)> SenseNearby(EntityUid user)
    {
        var found = new List<(EntityUid, bool)>();
        foreach (var (target, _) in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(user).Coordinates, SenseRange, LookupFlags.Uncontained))
        {
            // A slug that just moved into a body is about to vanish. The body it is in counts.
            if (!EntityManager.IsQueuedForDeletion(target) && CanSense(user, target, out var advanced) && _examine.InRangeUnOccluded(user, target, SenseRange))
                found.Add((target, advanced));
        }
        return found;
    }
}
