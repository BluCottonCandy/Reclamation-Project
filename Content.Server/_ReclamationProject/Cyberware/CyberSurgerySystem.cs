// #Reclamation Project - "Remove an augment" surgery step: takes one augment out per step.
// A working augment comes back out loaded in its implanter (ready to fit again); a broken one is lost.
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server.Chat.Systems;
using Content.Server.Electrocution;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Surgery.Anesthesia;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared.Bed.Sleep;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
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
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly BioMonitorSystem _bioMonitor = default!;
    [Dependency] private readonly ElectrocutionSystem _electrocution = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly StaminaSystem _stamina = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly MobStateSystem _mob = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    /// <summary>Intelligence needed to take a normal augment out cleanly without the Cyberneticist trait.</summary>
    public const int CleanRemovalIntelligence = 7;
    /// <summary>What a botched removal does to the patient.</summary>
    public const float BotchDamage = 8f;
    public const float BotchStamina = 40f;
    /// <summary>Chance a botched removal shocks whoever is doing it. Insulated gloves stop it.</summary>
    public const float BotchShockChance = 0.5f;
    public const int BotchShockDamage = 10;
    private static readonly TimeSpan BotchShockTime = TimeSpan.FromSeconds(3);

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

    /// <summary>Has the Cyberneticist trait or is from the Institute.</summary>
    private bool KnowsAugments(EntityUid user) => HasComp<CyberneticistComponent>(user) || InstituteTechSystem.KnowsTech(user, EntityManager);

    /// <summary>
    /// Advanced augments: only a Cyberneticist or someone from the Institute can take them out. Normal ones: anyone,
    /// but see <see cref="RemovesCleanly"/> (user, 2026-12-26). Surgery, the augment table and the chamber all ask here.
    /// </summary>
    public bool MayRemove(EntityUid user, EntityUid augment) =>
        !TryComp<CyberAugmentComponent>(augment, out var aug) || aug.Tier != CyberTier.Advanced || KnowsAugments(user);

    /// <summary>Knows augments, or has the Intelligence for it. Anyone else hurts the patient and can get shocked.</summary>
    public bool RemovesCleanly(EntityUid user) =>
        KnowsAugments(user)
        || _special.UsesSpecialStats(user) && _special.GetEffective(user, SpecialStat.Intelligence) >= CleanRemovalIntelligence;

    private void OnCanPerform(Entity<SurgeryStepRemoveAugmentComponent> ent, ref SurgeryCanPerformStepEvent args)
    {
        // Only blocked when everything left in there is Advanced and they don't know augments.
        var any = false;
        foreach (var (augment, _) in _cyber.GetAugments(args.Body))
        {
            if (MayRemove(args.User, augment))
                return;
            any = true;
        }

        if (!any)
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
            if (user != null && !MayRemove(user.Value, augment))
                continue;

            var result = TakeOut(body, augment, out var broken);
            if (user != null)
                Botch(body, user.Value);

            if (result != null && user != null)
                _hands.TryPickupAnyHand(user.Value, result.Value);

            if (user != null)
                _popup.PopupEntity(Loc.GetString(broken ? "cyber-surgery-removed-broken" : "cyber-surgery-removed"), body, user.Value);
            return result;
        }

        return null;
    }

    /// <summary>
    /// Someone who doesn't know what they're doing pulled an augment out: it hurts the patient, who screams, and the
    /// live wires can shock whoever did it. Does nothing if <paramref name="user"/> is skilled enough.
    /// </summary>
    public void Botch(EntityUid patient, EntityUid user)
    {
        if (RemovesCleanly(user))
            return;

        // The damage is always real; anesthesia and death stop them feeling it, a painkiller dulls it.
        _damageable.TryChangeDamage(patient, new DamageSpecifier { DamageDict = { ["Shock"] = BotchDamage } },
            true, interruptsDoAfters: false, origin: user, canSever: false);

        if (!_mob.IsDead(patient) && !HasComp<ForcedSleepingComponent>(patient) && !HasComp<AnesthesiaComponent>(patient))
        {
            var dulled = _bioMonitor.OnPainkiller(patient);
            if (!dulled)
            {
                _chat.TryEmoteWithChat(patient, "Scream");
                _jitter.DoJitter(patient, TimeSpan.FromSeconds(3), true, 8f, 6f);
            }

            _stamina.TakeStaminaDamage(patient, dulled ? BotchStamina / 3f : BotchStamina);
            _popup.PopupEntity(Loc.GetString(dulled ? "cyber-remove-pain-dulled" : "cyber-remove-pain"), patient, patient,
                dulled ? PopupType.SmallCaution : PopupType.LargeCaution);
        }

        if (_random.Prob(BotchShockChance)
            && _electrocution.TryDoElectrocution(user, null, BotchShockDamage, BotchShockTime, true))
        {
            _popup.PopupEntity(Loc.GetString("cyber-remove-shocked"), user, user, PopupType.MediumCaution);
        }
    }

    /// <summary>
    /// #Reclamation Project - takes this one augment out of <paramref name="body"/> (surgery and the augment chamber).
    /// A working one comes out as the loose augment, on the floor by the body; a broken one is lost.
    /// </summary>
    public EntityUid? TakeOut(EntityUid body, EntityUid augment, out bool broken)
    {
        // The Director's muscles never come out in one piece: spawning them is the only way to get them (user, 2026-12-30).
        broken = TryComp<CyberAugmentComponent>(augment, out var aug) && aug.Broken || HasComp<CyberDirectorPowersComponent>(augment);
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
