// #Reclamation Project - the augment screen: the bio-monitor's AUGMENTS button shows the scanned body's augments,
// slots and capacity (the approved "ripperdoc screen" mock-up).
using System.Linq;
using Content.Server._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared.Bed.Sleep;
using Content.Shared.Humanoid;
using Content.Shared.Popups;
using Robust.Shared.Player;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Medical.BioMonitor;

public sealed partial class BioMonitorSystem
{
    [Dependency] private readonly CyberwareSystem _cyberware = default!;

    /// <summary>These races look human to everyone (examine, scanners): the screen says so too.</summary>
    private static readonly HashSet<string> ShowsAsHuman = new() { "AugmentedHuman", "Gen3Synth", "Courser", "InstituteHuman", "EscapedSynth", "Director" }; // #Reclamation Project - Director race (2026-12-21)

    /// <summary>How long the other person has to answer "can they scan your augments?".</summary>
    private static readonly TimeSpan ConsentTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Viewer -> the body that said yes. Lasts while that bio-monitor scan stays open.</summary>
    private readonly Dictionary<EntityUid, EntityUid> _augmentConsent = new();

    private sealed class ConsentAsk
    {
        public EntityUid Viewer;
        public EntityUid Target;
        public TimeSpan Expires;
    }

    /// <summary>Open questions, by id.</summary>
    private readonly Dictionary<int, ConsentAsk> _consentAsks = new();
    private int _nextConsentId;

    private void InitializeAugmentScreen()
    {
        SubscribeNetworkEvent<CyberAugmentScreenRequest>(OnAugmentScreenRequest);
        SubscribeNetworkEvent<CyberAugmentConsentReply>(OnConsentReply);
    }

    /// <summary>Crit, dead or asleep: they can't say yes or no, so no question is asked.</summary>
    public bool IsUnconscious(EntityUid uid) => _mobState.IsIncapacitated(uid) || HasComp<SleepingComponent>(uid);

    /// <summary>Looking at your own augments, someone who said yes, someone unconscious, or an aghosted admin.</summary>
    public bool MayScanAugments(EntityUid viewer, EntityUid target) =>
        viewer == target
        || IsUnconscious(target)
        || IsAdminGhost(viewer) // #Reclamation Project - admins in aghost never have to ask (user, 2026-12-13)
        || _augmentConsent.TryGetValue(viewer, out var allowed) && allowed == target;

    /// <summary>An admin who is aghosted (an observer ghost with admin rights).</summary>
    public bool IsAdminGhost(EntityUid viewer) =>
        HasComp<Content.Shared.Ghost.GhostComponent>(viewer) && _admin.IsAdmin(viewer);

    private void OnAugmentScreenRequest(CyberAugmentScreenRequest msg, EntitySessionEventArgs args)
    {
        // Only for the body the bio-monitor is open on, while it is still allowed to be open.
        if (args.SenderSession.AttachedEntity is not { } user
            || !_viewers.TryGetValue(user, out var view)
            || !TryGetEntity(msg.Target, out var target)
            || target != view.Target
            || !StillValid(user, view))
            return;

        // #Reclamation Project - someone else's augments: they have to say yes, unless they're unconscious.
        // Admins looking from the Admin menu are never asked.
        // A Scan Blocker comes first: there's nothing to ask for.
        if (!ScanBlocked(user, target.Value, view.Source)
            && view.Source != BioMonitorSource.Admin && !MayScanAugments(user, target.Value))
        {
            AskConsent(user, target.Value);
            return;
        }

        RaiseNetworkEvent(ScanAugments(user, target.Value, view.Source), args.SenderSession);
    }

    /// <summary>
    /// The target's Scan Blocker hides their augments from this viewer. It never hides them from the wearer or from admins
    /// (aghosted, or looking from the Admin menu). The augment chamber and table don't ask: you lie down in those yourself.
    /// </summary>
    public bool ScanBlocked(EntityUid viewer, EntityUid target, BioMonitorSource source)
    {
        if (viewer == target || source == BioMonitorSource.Admin || IsAdminGhost(viewer))
            return false;

        foreach (var (uid, aug) in _cyberware.GetAugments(target))
        {
            if (aug.Active && TryComp<CyberScanBlockerComponent>(uid, out var blocker) && blocker.Enabled)
                return true;
        }

        return false;
    }

    /// <summary>What this viewer's bio-monitor shows for the target's augments.</summary>
    public CyberAugmentScreenState ScanAugments(EntityUid viewer, EntityUid target, BioMonitorSource source)
    {
        if (ScanBlocked(viewer, target, source))
            return new CyberAugmentScreenState { Target = GetNetEntity(target), Name = Name(target), Blocked = true };

        return BuildAugmentScreen(target, source == BioMonitorSource.Admin ? null : viewer);
    }

    private void AskConsent(EntityUid viewer, EntityUid target)
    {
        var now = _timing.CurTime;
        foreach (var (key, ask) in _consentAsks.ToArray())
        {
            if (ask.Expires < now)
                _consentAsks.Remove(key);
            else if (ask.Viewer == viewer && ask.Target == target)
                return; // already waiting for an answer
        }

        if (!TryComp<ActorComponent>(target, out var targetActor))
        {
            // No player in the body (an NPC or someone who left): nobody to say yes.
            _popup.PopupEntity(Loc.GetString("augment-consent-no-answer", ("target", target)), viewer, viewer);
            return;
        }

        var id = ++_nextConsentId;
        _consentAsks[id] = new ConsentAsk { Viewer = viewer, Target = target, Expires = now + ConsentTimeout };
        RaiseNetworkEvent(new CyberAugmentConsentAsk { Id = id, Asker = Name(viewer) }, targetActor.PlayerSession);
        _popup.PopupEntity(Loc.GetString("augment-consent-asking", ("target", target)), viewer, viewer);
    }

    private void OnConsentReply(CyberAugmentConsentReply msg, EntitySessionEventArgs args)
    {
        if (!_consentAsks.Remove(msg.Id, out var ask)
            || args.SenderSession.AttachedEntity != ask.Target
            || ask.Expires < _timing.CurTime
            || Deleted(ask.Viewer))
            return;

        if (!msg.Yes)
        {
            _popup.PopupEntity(Loc.GetString("augment-consent-no", ("target", ask.Target)), ask.Viewer, ask.Viewer, PopupType.SmallCaution);
            return;
        }

        _augmentConsent[ask.Viewer] = ask.Target;
        _popup.PopupEntity(Loc.GetString("augment-consent-yes", ("target", ask.Target)), ask.Viewer, ask.Viewer);

        // Still looking at them: show the screen straight away.
        if (_viewers.TryGetValue(ask.Viewer, out var view) && view.Target == ask.Target
            && TryComp<ActorComponent>(ask.Viewer, out var actor))
            RaiseNetworkEvent(ScanAugments(ask.Viewer, ask.Target, view.Source), actor.PlayerSession);
    }

    /// <param name="viewer">Who is looking. Null shows everything.</param>
    /// <param name="outsiders">Whoever is looking isn't Institute (the wasteland augment table).</param>
    public CyberAugmentScreenState BuildAugmentScreen(EntityUid target, EntityUid? viewer = null, bool outsiders = false)
    {
        // #Reclamation Project - advanced augments are beyond anyone who isn't Institute (user, 2026-12-25): they read "???",
        // even in their own body. That also keeps a disguised Director's muscles secret. Admins in aghost see the real thing.
        var plain = outsiders || viewer is { } v && !IsAdminGhost(v)
                    && !Content.Shared._ReclamationProject.Institute.Tech.InstituteTechSystem.KnowsTech(v, EntityManager);

        var state = new CyberAugmentScreenState
        {
            Target = GetNetEntity(target),
            Name = Name(target),
            CanHaveAugments = _cyberware.CanHaveAugments(target) || _cyberware.GetAugments(target).Any(),
        };

        if (TryComp<HumanoidAppearanceComponent>(target, out var humanoid))
        {
            var species = ShowsAsHuman.Contains(humanoid.Species.Id) ? "Human" : humanoid.Species.Id;
            state.Species = _proto.TryIndex<SpeciesPrototype>(species, out var speciesProto)
                ? Loc.GetString(speciesProto.Name)
                : species;
        }

        if (TryComp<CyberBodyComponent>(target, out var body))
        {
            state.Used = body.Used;
            state.Capacity = body.Capacity;
            state.BaseCapacity = body.BaseCapacity;
            state.NeuralBonus = body.AugmentCapacityBonus;
            state.ExpanderBonus = body.ExpanderDoses * CyberBodyComponent.ExpanderCapacityPerDose;
            state.Overloaded = body.Overloaded;
        }
        else
        {
            state.BaseCapacity = _cyberware.StartingCapacity(target);
            state.Capacity = state.BaseCapacity;
        }

        state.SecondSlots = _cyberware.HasSecondSlots(target, body);

        // "Arm" augments fit whichever arm is free: fill the right arm, then the left (2 each).
        var right = 0;
        var left = 0;
        var pending = new List<CyberScreenAugment>();
        foreach (var (uid, aug) in _cyberware.GetAugments(target))
        {
            var meta = MetaData(uid);
            var entry = new CyberScreenAugment
            {
                Entity = GetNetEntity(uid),
                Prototype = meta.EntityPrototype?.ID ?? string.Empty,
                Name = meta.EntityName,
                Description = meta.EntityDescription,
                Slot = aug.Slot,
                Advanced = aug.Tier == CyberTier.Advanced,
                Cost = aug.Cost,
                Active = aug.Active,
                Broken = aug.Broken,
                ShutDown = aug.ShutDown,
            };

            // No prototype either: the picture would give it away.
            if (plain && entry.Advanced)
                (entry.Prototype, entry.Name, entry.Description) = (string.Empty, "???", Loc.GetString("augment-screen-beyond"));

            if (entry.Prototype == "RPAugBrainLink" && aug.Active)
                state.BrainLinkOnline = true;

            switch (aug.Slot)
            {
                case CyberSlot.RightArm:
                    right++;
                    break;
                case CyberSlot.LeftArm:
                    left++;
                    break;
                case CyberSlot.Arm:
                    pending.Add(entry);
                    continue;
            }

            state.Augments.Add(entry);
        }

        foreach (var entry in pending)
        {
            if (right <= left && right < 2 || left >= 2)
            {
                entry.Slot = CyberSlot.RightArm;
                right++;
            }
            else
            {
                entry.Slot = CyberSlot.LeftArm;
                left++;
            }

            state.Augments.Add(entry);
        }

        // #Reclamation Project - flag the 2nd-slot augments fitted without a Body Expander (same rule as
        // CyberwareSystem.Recalculate: 1 free per slot, 2 free across both arms), so the screen can say why you're over.
        if (!state.SecondSlots)
        {
            var seen = new Dictionary<CyberSlot, int>();
            foreach (var entry in state.Augments)
            {
                var group = entry.Slot is CyberSlot.LeftArm or CyberSlot.RightArm or CyberSlot.Arm ? CyberSlot.Arm : entry.Slot;
                seen[group] = seen.GetValueOrDefault(group) + 1;
                entry.NeedsExpander = seen[group] > CyberwareSystem.FreeLimit(group);
            }
        }

        return state;
    }
}
