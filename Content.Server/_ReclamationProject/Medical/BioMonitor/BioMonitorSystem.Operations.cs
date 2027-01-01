// #Reclamation Project - cutting limbs off, putting them back on, taking organs out and putting them in, all from the
// bio-monitor (2026-12-28). On yourself or on someone lying next to you. Ordinary surgery still works the same.
using System.Linq;
using Content.Server.Body.Components;
using Content.Server.Medical.Components;
using Content.Shared._Misfits.Surgery.Anesthesia;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Body.Events;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Administration.Logs;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.Hands.Components;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Medical.BioMonitor;

public sealed partial class BioMonitorSystem
{
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    /// <summary>Share of all your blood lost when a limb comes off without a tourniquet.</summary>
    public const float NoTourniquetBloodLoss = 0.15f;
    /// <summary>Damage a mess-up does to the organ that is being taken out.</summary>
    public const float OrganMistakeDamage = 10f;
    /// <summary>The cut that is left after taking an organ out.</summary>
    public const float TakeOutDamage = 5f;
    /// <summary>A loose limb or organ on the floor this close counts as "with you".</summary>
    public const float PieceRange = 1.5f;

    /// <summary>Every organ that can be taken out. The names are the game's own organ slots.</summary>
    private static readonly string[] OperableOrgans = { "brain", "eyes", "heart", "lungs", "liver", "kidneys", "stomach", "appendix" };

    /// <summary>What a fresh organ does to the body, from ordinary surgery.</summary>
    private static readonly Dictionary<string, string> InsertSteps = new()
    {
        ["heart"] = "SurgeryStepInsertHeart", ["lungs"] = "SurgeryStepInsertLungs", ["liver"] = "SurgeryStepInsertLiver",
    };

    public static bool IsOperation(SelfTreatKind kind) =>
        kind is SelfTreatKind.CutOff or SelfTreatKind.PutOn or SelfTreatKind.TakeOut or SelfTreatKind.PutIn;

    #region Where things go

    /// <summary>Which part a limb hangs on, and the name of its slot there.</summary>
    private static (TargetBodyPart Parent, string Slot, BodyPartType Type, BodyPartSymmetry Side)? Socket(TargetBodyPart part) => part switch
    {
        TargetBodyPart.Head => (TargetBodyPart.Torso, "head", BodyPartType.Head, BodyPartSymmetry.None),
        TargetBodyPart.LeftArm => (TargetBodyPart.Torso, "left arm", BodyPartType.Arm, BodyPartSymmetry.Left),
        TargetBodyPart.RightArm => (TargetBodyPart.Torso, "right arm", BodyPartType.Arm, BodyPartSymmetry.Right),
        TargetBodyPart.LeftLeg => (TargetBodyPart.Torso, "left leg", BodyPartType.Leg, BodyPartSymmetry.Left),
        TargetBodyPart.RightLeg => (TargetBodyPart.Torso, "right leg", BodyPartType.Leg, BodyPartSymmetry.Right),
        TargetBodyPart.LeftHand => (TargetBodyPart.LeftArm, "left hand", BodyPartType.Hand, BodyPartSymmetry.Left),
        TargetBodyPart.RightHand => (TargetBodyPart.RightArm, "right hand", BodyPartType.Hand, BodyPartSymmetry.Right),
        TargetBodyPart.LeftFoot => (TargetBodyPart.LeftLeg, "left foot", BodyPartType.Foot, BodyPartSymmetry.Left),
        TargetBodyPart.RightFoot => (TargetBodyPart.RightLeg, "right foot", BodyPartType.Foot, BodyPartSymmetry.Right),
        _ => null,
    };

    /// <summary>The hand or foot at the end of this arm or leg.</summary>
    private static TargetBodyPart? EndOf(TargetBodyPart part) => part switch
    {
        TargetBodyPart.LeftArm => TargetBodyPart.LeftHand,
        TargetBodyPart.RightArm => TargetBodyPart.RightHand,
        TargetBodyPart.LeftLeg => TargetBodyPart.LeftFoot,
        TargetBodyPart.RightLeg => TargetBodyPart.RightFoot,
        _ => null,
    };

    /// <summary>The body part with a place for this organ, and the organ if it is there.</summary>
    private (EntityUid Part, EntityUid? Organ)? OrganPlace(EntityUid body, string organ)
    {
        foreach (var (uid, part) in _body.GetBodyChildren(body))
        {
            if (!part.Organs.ContainsKey(organ))
                continue;
            foreach (var (found, comp) in _body.GetPartOrgans(uid, part))
                if (comp.SlotId == organ)
                    return (uid, found);
            return (uid, null);
        }

        return null;
    }

    #endregion

    #region What you have with you

    /// <summary>Everything in the hands, clothes and bags, but not what is inside a loose head or torso.</summary>
    private IEnumerable<EntityUid> Carried(EntityUid user)
    {
        IEnumerable<EntityUid> Inside(EntityUid holder, int depth)
        {
            if (depth > 3 || HasComp<BodyPartComponent>(holder) || !TryComp<ContainerManagerComponent>(holder, out var manager))
                yield break;
            foreach (var item in manager.Containers.Values.SelectMany(c => c.ContainedEntities).ToList())
            {
                yield return item;
                foreach (var deeper in Inside(item, depth + 1))
                    yield return deeper;
            }
        }

        foreach (var item in _inventory.GetHandOrInventoryEntities(user).ToList())
        {
            yield return item;
            foreach (var inside in Inside(item, 0))
                yield return inside;
        }
    }

    /// <summary>Carried, or loose on the floor right next to you.</summary>
    private bool InReach(EntityUid user, EntityUid item) =>
        IsCarried(user, item)
        || !_container.IsEntityInContainer(item) && _interaction.InRangeUnobstructed(user, item, PieceRange);

    /// <summary>The healthiest matching limb or organ with you.</summary>
    private EntityUid? FindPiece(EntityUid user, TargetBodyPart part, string organ)
    {
        bool Fits(EntityUid uid)
        {
            if (organ != string.Empty)
                return TryComp<OrganComponent>(uid, out var o) && o.SlotId == organ && o.Body == null;
            return Socket(part) is { } socket && TryComp<BodyPartComponent>(uid, out var p) && p.Body == null
                   && p.PartType == socket.Type && p.Symmetry == socket.Side;
        }

        float Health(EntityUid uid) =>
            TryComp<TraumaOrganComponent>(uid, out var injured) ? injured.CurrentHealth
            : TryComp<DamageableComponent>(uid, out var damage) ? -damage.TotalDamage.Float() : 0f;

        return Carried(user)
            .Concat(_lookup.GetEntitiesInRange(user, PieceRange).Where(e => !_container.IsEntityInContainer(e) && Fits(e) && InReach(user, e)))
            .Where(Fits).OrderByDescending(Health).Select(e => (EntityUid?) e).FirstOrDefault();
    }

    /// <summary>Scalpels and knives count as bad saws in ordinary surgery. Here you need a saw, an axe or a chainsaw.</summary>
    private bool IsRealSaw(EntityUid item) =>
        TryComp<BoneSawComponent>(item, out var saw) && (saw.Speed >= RealScalpelSpeed || !TryComp<ScalpelComponent>(item, out var blade) || saw.Speed > blade.Speed);

    private bool IsTourniquet(EntityUid item) => TryComp<SelfTreatItemComponent>(item, out var marker) && marker.Kind == SelfTreatKind.Tourniquet;

    #endregion

    #region Can it be done

    /// <summary>The operations that make sense on this body right now, and what is still missing for each.</summary>
    private void AddOperations(EntityUid viewer, EntityUid patient, BioMonitorStateMessage msg)
    {
        if (!TryComp<SurgeryTargetComponent>(patient, out var operable) || !operable.CanOperate)
            return;

        void Add(SelfTreatKind kind, TargetBodyPart part, string organ = "")
        {
            if (NeedsFor(viewer, patient, kind, part, organ) is { } needs)
                msg.Operations.Add(new BioMonitorOperation { Kind = kind, Part = (ushort) part, Organ = organ, Needs = needs });
        }

        var self = viewer == patient;
        foreach (var part in AllParts)
        {
            if (Socket(part) is not { } socket)
                continue;
            if (FindPart(patient, part) != null)
            {
                if (!self || part != TargetBodyPart.Head)
                    Add(SelfTreatKind.CutOff, part);
            }
            else if (FindPart(patient, socket.Parent) != null)
                Add(SelfTreatKind.PutOn, part);
        }

        foreach (var organ in OperableOrgans)
        {
            if (OrganPlace(patient, organ) is not { } place || !TryComp<BodyPartComponent>(place.Part, out var home)
                || _body.GetTargetBodyPart(home) is not { } part)
                continue;
            if (place.Organ == null)
                Add(SelfTreatKind.PutIn, part, organ);
            else if (!self || organ is not ("brain" or "heart"))
                Add(SelfTreatKind.TakeOut, part, organ);
        }

        // On yourself, repairing an organ is in the HEAL YOURSELF list.
        if (self)
            return;
        foreach (var part in new[] { TargetBodyPart.Head, TargetBodyPart.Torso })
            if (FindPart(patient, part) is { } uid && (WorstOrgan(patient, uid) is { Damage: >= FixMinimum } || NeedsChestSurgery(patient, part)))
                Add(SelfTreatKind.Surgery, part);
    }

    /// <summary>What is still missing for this operation (text keys). Empty: go ahead. Null: it makes no sense on this body.</summary>
    public List<string>? NeedsFor(EntityUid user, EntityUid patient, SelfTreatKind kind, TargetBodyPart part, string organ, EntityUid? piece = null)
    {
        if (!TryComp<SurgeryTargetComponent>(patient, out var operable) || !operable.CanOperate)
            return null;

        // Where the knife goes in.
        var self = user == patient;
        EntityUid site;
        switch (kind)
        {
            case SelfTreatKind.CutOff:
                if (Socket(part) == null || self && part == TargetBodyPart.Head || FindPart(patient, part) is not { } limb)
                    return null;
                site = limb;
                break;
            case SelfTreatKind.PutOn:
                if (Socket(part) is not { } socket || FindPart(patient, part) != null || FindPart(patient, socket.Parent) is not { } parent
                    || !_body.CanAttachToSlot(parent, socket.Slot))
                    return null;
                site = parent;
                break;
            case SelfTreatKind.TakeOut:
                if (!OperableOrgans.Contains(organ) || self && organ is ("brain" or "heart") || OrganPlace(patient, organ) is not { Organ: not null } full)
                    return null;
                site = full.Part;
                break;
            case SelfTreatKind.PutIn:
                if (!OperableOrgans.Contains(organ) || OrganPlace(patient, organ) is not { Organ: null } empty)
                    return null;
                site = empty.Part;
                break;
            case SelfTreatKind.Surgery:
                if (self || FindPart(patient, part) is not { } open || WorstOrgan(patient, open) == null && !NeedsChestSurgery(patient, part))
                    return null;
                site = open;
                break;
            default:
                return null;
        }

        var needs = new List<string>();
        // Cutting pieces off yourself takes the same know-how as ordinary surgery on yourself. Putting them back doesn't.
        if (self && kind is (SelfTreatKind.CutOff or SelfTreatKind.TakeOut) && !IsSkilled(user))
            needs.Add("skill");
        if (!LiesDown(patient))
            needs.Add(self ? "lie-down" : "patient-down");
        // A hand can't cut itself off.
        var hands = CompOrNull<HandsComponent>(user)?.Count ?? 0;
        if (self && kind == SelfTreatKind.CutOff && FindPart(patient, EndOf(part) ?? part) is { } end
            && TryComp<BodyPartComponent>(end, out var endComp) && endComp.PartType == BodyPartType.Hand && endComp.Enabled)
            hands--;
        if (hands < 1)
            needs.Add("hand");
        if (_surgery.GetSingleton("SurgeryStepSealWounds") is { } step
            && !_surgery.CanPerformStep(user, patient, site, step, false, out _, out var reason, out _) && reason == StepInvalidReason.Armor)
            needs.Add("bare");

        if (kind is SelfTreatKind.PutOn or SelfTreatKind.PutIn
            && (piece is { } chosen ? Deleted(chosen) || !InReach(user, chosen) : FindPiece(user, part, organ) == null))
            needs.Add("piece");

        var carried = Carried(user).ToList();
        void Tool(string key, Func<EntityUid, bool> wanted)
        {
            if (!carried.Any(wanted))
                needs.Add(key);
        }

        if (kind != SelfTreatKind.PutOn)
            Tool("scalpel", IsRealScalpel);
        if (kind == SelfTreatKind.CutOff)
            Tool("saw", IsRealSaw);
        Tool("hemostat", HasComp<HemostatComponent>);
        if (kind is SelfTreatKind.TakeOut or SelfTreatKind.PutIn or SelfTreatKind.Surgery)
            Tool("retractor", HasComp<RetractorComponent>);
        Tool("cautery", HasComp<CauteryComponent>);
        return needs;
    }

    private void OnOperateRequest(BioMonitorOperateRequest msg, EntitySessionEventArgs args)
    {
        // Only for the body the bio-monitor is open on, while it is still allowed to be open.
        if (args.SenderSession.AttachedEntity is { } user && _viewers.TryGetValue(user, out var view) && StillValid(user, view))
            TryStartOperation(user, view.Target, msg.Kind, (TargetBodyPart) msg.Part, msg.Organ);
    }

    /// <summary>Checks everything and opens the minigame. Public so tests can run it without a client.</summary>
    public bool TryStartOperation(EntityUid user, EntityUid patient, SelfTreatKind kind, TargetBodyPart part, string organ = "")
    {
        if (!CanStartTreat(user, user != patient) || NeedsFor(user, patient, kind, part, organ) is not { } needs)
            return false;

        if (needs.Count > 0)
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-op-need", ("items", string.Join(", ", needs.Select(n => Loc.GetString($"bio-monitor-op-need-{n}"))))),
                user, user, PopupType.SmallCaution);
            return false;
        }

        if (user != patient && !_interaction.InRangeUnobstructed(user, patient))
            return Refuse(user, "bio-monitor-too-far");

        var item = kind is SelfTreatKind.PutOn or SelfTreatKind.PutIn ? FindPiece(user, part, organ) : Carried(user).First(IsRealScalpel);

        // The same message in chat as ordinary surgery, so everyone around can see what's going on.
        if (user != patient)
        {
            _chat.TrySendInGameICMessage(user, Loc.GetString("misfits-chat-surgery-start", ("target", Identity.Entity(patient, EntityManager))),
                InGameICChatType.Emote, ChatTransmitRange.Normal, ignoreActionBlocker: true);
            _chat.TrySendInGameICMessage(patient, Loc.GetString("misfits-chat-surgery-victim", ("user", Identity.Entity(user, EntityManager))),
                InGameICChatType.Emote, ChatTransmitRange.Normal, ignoreActionBlocker: true);
        }

        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(user):user} started operating on {ToPrettyString(patient):target} with the bio-monitor: {kind} {part} {organ}");

        StartTreat(user, kind, part, item, 1, patient: patient, organ: organ, tweak: msg =>
        {
            msg.Look = kind == SelfTreatKind.Surgery ? WorstOrgan(patient, FindPart(patient, part)!.Value)?.Kind.ToString().ToLowerInvariant() ?? "stomach" : organ;
            msg.Packed = kind == SelfTreatKind.Surgery && part == TargetBodyPart.Torso && HasComp<PackedWoundComponent>(patient);
            msg.Tourniquet = kind == SelfTreatKind.CutOff && part != TargetBodyPart.Head && Carried(user).Any(IsTourniquet);
            msg.NormalWay = false; // the ordinary way is ordinary surgery
        });
        return true;
    }

    /// <summary>Still next to each other, still lying down, still everything there.</summary>
    private bool OperationStillValid(EntityUid user, SelfTreatSession session)
    {
        var patient = session.Patient;
        return !Deleted(user) && !Deleted(patient) && !_mobState.IsIncapacitated(user) && _blocker.CanInteract(user, patient)
               && (user == patient || _interaction.InRangeUnobstructed(user, patient))
               && NeedsFor(user, patient, session.Kind, session.Part, session.Organ,
                   session.Kind is SelfTreatKind.PutOn or SelfTreatKind.PutIn ? session.Item : null) is { Count: 0 };
    }

    #endregion

    #region Doing it

    /// <summary>Applies a finished operation. Public so tests can run it without a client.</summary>
    public bool FinishOperation(EntityUid user, EntityUid patient, SelfTreatKind kind, TargetBodyPart part, string organ, EntityUid item, int mistakes)
    {
        var done = kind switch
        {
            SelfTreatKind.CutOff => CutOff(user, patient, part),
            SelfTreatKind.PutOn => PutOn(user, patient, part, item, mistakes, true),
            SelfTreatKind.TakeOut => TakeOut(user, patient, organ, mistakes),
            SelfTreatKind.PutIn => PutIn(user, patient, organ, item),
            _ => false,
        };
        if (!done)
            return Refuse(user, "self-treat-op-failed");

        _adminLog.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(user):user} finished operating on {ToPrettyString(patient):target} with the bio-monitor: {kind} {part} {organ}");

        OperationPain(patient);
        var name = Loc.GetString(organ == string.Empty ? $"wound-infection-part-{part.ToString().ToLowerInvariant()}" : $"bio-monitor-organ-{organ}").ToLowerInvariant();
        var key = $"self-treat-op-done-{kind.ToString().ToLowerInvariant()}";
        _popup.PopupEntity(Loc.GetString(key, ("piece", name)), patient, user, PopupType.Medium);
        if (user != patient)
            _popup.PopupEntity(Loc.GetString($"{key}-patient", ("piece", name)), patient, patient, PopupType.MediumCaution);
        return true;
    }

    private bool CutOff(EntityUid user, EntityUid patient, TargetBodyPart part)
    {
        if (FindPart(patient, part) is not { } limb || !TryComp<BodyPartComponent>(limb, out var comp))
            return false;

        var pieces = new List<(TargetBodyPart Part, EntityUid Uid)> { (part, limb) };
        if (EndOf(part) is { } end && FindPart(patient, end) is { } hand)
            pieces.Add((end, hand));

        // Bullets in the piece go with it, and so does the infection.
        var ev = new AmputateAttemptEvent(limb);
        RaiseLocalEvent(limb, ref ev);
        if (comp.Body == patient)
            return false; // rage keeps limbs on

        if (_container.TryGetContainer(patient, FragmentContainer, out var inside))
        {
            foreach (var fragment in inside.ContainedEntities.ToList())
                if (TryComp<BulletFragmentComponent>(fragment, out var stuck) && pieces.Any(p => p.Part == stuck.Part))
                    RemoveFragment((fragment, stuck), null);
        }

        foreach (var (where, _) in pieces)
            _infection.Clean(patient, where, 100f);

        // An operation that someone began the ordinary way ends here too.
        RemComp<IncisionOpenComponent>(limb);
        RemComp<SkinRetractedComponent>(limb);
        RemComp<BleedersClampedComponent>(limb);
        RemComp<InternalBleedersClampedComponent>(limb);
        RemComp<BodyPartSawedComponent>(limb);

        var tourniquet = part == TargetBodyPart.Head ? null : Carried(user).Where(IsTourniquet).Select(t => (EntityUid?) t).FirstOrDefault();
        if (tourniquet is { } strap)
            UseOne(strap);
        else if (TryComp<BloodstreamComponent>(patient, out var blood))
            _bloodstream.TryModifyBloodLevel(patient, -blood.BloodMaxVolume * NoTourniquetBloodLoss, blood);

        foreach (var (_, piece) in pieces)
            _hands.TryPickupAnyHand(user, piece);
        return true;
    }

    private bool PutOn(EntityUid user, EntityUid patient, TargetBodyPart part, EntityUid piece, int mistakes, bool withEnd)
    {
        if (Socket(part) is not { } socket || FindPart(patient, part) != null || FindPart(patient, socket.Parent) is not { } parent
            || !TryComp<BodyPartComponent>(piece, out var comp) || comp.PartType != socket.Type || comp.Symmetry != socket.Side)
            return false;

        // The same as the "Insert part" and "Seal wounds" steps of ordinary surgery.
        _body.TryCreatePartSlot(parent, socket.Slot, socket.Type, out _);
        if (!_body.AttachPart(parent, socket.Slot, piece) || comp.Body != patient)
            return false;

        EnsureComp<BodyPartReattachedComponent>(piece);
        var attached = new BodyPartAttachedEvent((piece, comp));
        RaiseLocalEvent(patient, ref attached);
        var enable = new BodyPartEnableChangedEvent(true);
        RaiseLocalEvent(piece, ref enable);
        _damageable.TryChangeDamage(patient, _body.GetHealingSpecifier(comp) * 2, canSever: false, targetPart: part);
        RemComp<BodyPartReattachedComponent>(piece);

        // A limb that came off is at zero health, so the next bump would switch it off again. Like every minigame, this heals the limb
        // itself. Its lowered maximum stays, like after ordinary surgery: that takes Stimpaks or a doctor's bag.
        HealLimb(patient, part, new DamageSpecifier { DamageDict = { ["Blunt"] = -LimbHealing * WrapQuality(mistakes) } });

        // The matching hand or foot goes on in one go, if it is there too.
        if (withEnd && EndOf(part) is { } end && FindPart(patient, end) == null && FindPiece(user, end, string.Empty) is { } hand)
            PutOn(user, patient, end, hand, mistakes, false);
        return true;
    }

    private bool TakeOut(EntityUid user, EntityUid patient, string organ, int mistakes)
    {
        if (OrganPlace(patient, organ) is not { Organ: { } piece } place || !_body.RemoveOrgan(piece))
            return false;

        if (mistakes > 0 && TryComp<TraumaOrganComponent>(piece, out var injury))
            _trauma.SetOrganDamage(piece, injury.Damage + mistakes * OrganMistakeDamage);

        CutDamage(user, patient, place.Part);
        _hands.TryPickupAnyHand(user, piece);
        if (TryComp<TraumaBodyComponent>(patient, out var trauma))
            _trauma.Refresh(patient, trauma);
        return true;
    }

    private bool PutIn(EntityUid user, EntityUid patient, string organ, EntityUid piece)
    {
        if (OrganPlace(patient, organ) is not { Organ: null } place || !TryComp<OrganComponent>(piece, out var comp) || comp.SlotId != organ)
            return false;

        // What a fresh organ does (new lungs = you can breathe again) only works once per organ, like in ordinary surgery.
        var original = comp.OriginalBody;
        if (!_body.InsertOrgan(place.Part, piece, organ, organ: comp))
            return false;

        if (_body.TrySetOrganUsed(piece, true, comp) && original != patient
            && InsertSteps.TryGetValue(organ, out var id) && _surgery.GetSingleton(id) is { } step)
        {
            var ev = new SurgeryStepDamageChangeEvent(user, patient, place.Part, step);
            RaiseLocalEvent(step, ref ev);
        }

        if (TryComp<TraumaBodyComponent>(patient, out var trauma))
            _trauma.Refresh(patient, trauma);
        return true;
    }

    /// <summary>The cut itself. It can't break bones or hurt other organs.</summary>
    private void CutDamage(EntityUid user, EntityUid patient, EntityUid part)
    {
        if (!TryComp<BodyPartComponent>(part, out var comp))
            return;
        var trauma = CompOrNull<TraumaBodyComponent>(patient);
        var before = trauma?.SuppressInjuryRolls ?? false;
        if (trauma != null)
            trauma.SuppressInjuryRolls = true;
        try
        {
            _damageable.TryChangeDamage(patient, new DamageSpecifier { DamageDict = { ["Slash"] = TakeOutDamage } }, true,
                interruptsDoAfters: false, origin: user, canSever: false, targetPart: _body.GetTargetBodyPart(comp));
        }
        finally
        {
            if (trauma != null)
                trauma.SuppressInjuryRolls = before;
        }
    }

    /// <summary>Awake and alive, so it hurts.</summary>
    private bool Feels(EntityUid uid) =>
        !_mobState.IsDead(uid) && !HasComp<ForcedSleepingComponent>(uid) && !HasComp<AnesthesiaComponent>(uid);

    private void OperationPain(EntityUid patient)
    {
        if (!Feels(patient) || OnPainkiller(patient))
            return;
        PainScream(patient);
        _stamina.TakeStaminaDamage(patient, SurgeryStamina);
    }

    #endregion
}
