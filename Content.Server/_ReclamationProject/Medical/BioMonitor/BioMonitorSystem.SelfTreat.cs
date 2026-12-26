// #Reclamation Project - self-treatment minigames from the bio-monitor:
// wrap a bandage, set a bone, pull out a bullet, pack internal bleeding.
using System.Linq;
using Content.Server.Body.Components;
using Content.Server.Chat.Systems;
using Content.Server.Medical.Components;
using Content.Server.Stack;
using Content.Shared._Misfits.ChronicPain.ChemicalEffects;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Jittering;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.StatusEffect;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Medical.BioMonitor;

public sealed partial class BioMonitorSystem
{
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly StaminaSystem _stamina = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly ChatSystem _chat = default!;

    /// <summary>Screaming from treatment pain, at most once per this long.</summary>
    private static readonly TimeSpan ScreamCooldown = TimeSpan.FromSeconds(3);
    private readonly Dictionary<EntityUid, TimeSpan> _nextScream = new();

    /// <summary>Strips needed to wrap a limb (Field Medic: one fewer).</summary>
    public const int WrapStrips = 4;
    /// <summary>Gauze packs needed for internal bleeding (Field Medic: one fewer).</summary>
    public const int PackSteps = 3;
    /// <summary>Stamina hit for a mess-up (a painkiller cuts it to a third).</summary>
    public const float MistakeStamina = 25f;
    /// <summary>Damage the slip does (painkillers don't stop this).</summary>
    public const float MistakeDamage = 3f;
    public const float PullNormalBleed = 2f;
    public const float PullHeavyBleed = 4f;

    private static readonly TimeSpan PainTick = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MistakeCooldown = TimeSpan.FromSeconds(0.75);

    private sealed class SelfTreatSession
    {
        public int Id;
        public SelfTreatKind Kind;
        public TargetBodyPart Part;
        public EntityUid? Item;
        public TimeSpan Started;
        public TimeSpan NextPain;
        public TimeSpan NextMistake;
        public int Mistakes;
    }

    private readonly Dictionary<EntityUid, SelfTreatSession> _treating = new();
    private readonly HashSet<string> _painkillers = new();
    private int _nextTreatId;

    private void InitializeSelfTreat()
    {
        SubscribeNetworkEvent<BioMonitorTreatRequest>(OnTreatRequest);
        SubscribeNetworkEvent<BioMonitorStopBleedRequest>(OnStopBleedRequest);
        SubscribeLocalEvent<TraumaBodyComponent, BioMonitorStopBleedDoAfterEvent>(OnStopBleedDoAfter);
        SubscribeNetworkEvent<SelfTreatMistakeMessage>(OnTreatMistake);
        SubscribeNetworkEvent<SelfTreatResultMessage>(OnTreatResult);

        // Painkillers: anything that already blocks chronic pain.
        foreach (var reagent in _proto.EnumeratePrototypes<ReagentPrototype>())
        {
            if (reagent.Metabolisms == null)
                continue;
            if (reagent.Metabolisms.Values.Any(m => m.Effects.Any(e => e is SuppressChronicPainReagent)))
                _painkillers.Add(reagent.ID);
        }
    }

    /// <summary>On a painkiller: Med-X / Hydra protection, or a chronic-pain blocker in the blood.</summary>
    public bool OnPainkiller(EntityUid uid)
    {
        if (_status.HasStatusEffect(uid, "MedXProtection"))
            return true;

        if (!TryComp<BloodstreamComponent>(uid, out var blood)
            || !_solutionContainer.ResolveSolution(uid, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var chems))
            return false;

        return chems.Contents.Any(r => _painkillers.Contains(r.Reagent.Prototype));
    }

    /// <summary>A health scanner anywhere on you: hands, pockets, belt, inside bags.</summary>
    public bool CarriesScanner(EntityUid user)
    {
        foreach (var item in _inventory.GetHandOrInventoryEntities(user))
        {
            if (HasComp<HealthAnalyzerComponent>(item) || ContainsScanner(item, 0))
                return true;
        }

        return false;
    }

    private bool ContainsScanner(EntityUid holder, int depth)
    {
        if (depth > 3 || !TryComp<ContainerManagerComponent>(holder, out var manager))
            return false;

        foreach (var container in manager.Containers.Values)
        {
            foreach (var inside in container.ContainedEntities)
            {
                if (HasComp<HealthAnalyzerComponent>(inside) || ContainsScanner(inside, depth + 1))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Who can self-treat: Pip-Boy or health scanner anywhere on you, or Field Medic / INT 10 / synth.</summary>
    public bool CanSelfTreat(EntityUid user) => HasPipBoy(user) || CarriesScanner(user) || IsSkilled(user);

    private EntityUid? FindPart(EntityUid body, TargetBodyPart target)
    {
        foreach (var (uid, part) in _body.GetBodyChildren(body))
        {
            if (_body.GetTargetBodyPart(part) == target)
                return uid;
        }

        return null;
    }

    private bool CanStartTreat(EntityUid user)
    {
        if (_treating.ContainsKey(user))
            return false;

        if (!CanSelfTreat(user))
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-no-access"), user, user, PopupType.SmallCaution);
            return false;
        }

        if (_mobState.IsIncapacitated(user) || !_blocker.CanInteract(user, null))
            return false;

        return true;
    }

    private void OnTreatRequest(BioMonitorTreatRequest msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user || !CanStartTreat(user))
            return;

        var part = (TargetBodyPart) msg.Part;
        if (FindPart(user, part) is not { } partUid)
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-limb-missing"), user, user);
            return;
        }

        var held = PickItem(user, msg.Item);

        // #Reclamation Project - gauze dropped on the torso with internal bleeding: pack it. Anyone can (user, 2026-12-25).
        if (part == TargetBodyPart.Torso && held is { } packGauze && _trauma.HasInternalBleeding(user) && IsPackGauze(packGauze))
        {
            StartPack(user, packGauze);
            return;
        }

        if (held is { } splint && HasComp<TraumaSplintComponent>(splint))
        {
            if (!HasComp<FractureComponent>(partUid))
            {
                _popup.PopupEntity(Loc.GetString("self-treat-no-fracture"), user, user);
                return;
            }

            StartTreat(user, SelfTreatKind.SetBone, part, splint, 1);
            return;
        }

        if (held is { } bandage && TryComp<HealingComponent>(bandage, out var healing) && IsWrapItem(healing))
        {
            var strips = Math.Max(2, WrapStrips - (IsSkilled(user) ? 1 : 0));
            StartTreat(user, SelfTreatKind.Wrap, part, bandage, strips);
            return;
        }

        _popup.PopupEntity(Loc.GetString("self-treat-need-item"), user, user, PopupType.SmallCaution);
    }

    /// <summary>Bandages, gauze, brute packs: things you wrap on (not ointment, not blood packs).</summary>
    private static bool IsWrapItem(HealingComponent healing) =>
        healing.ModifyBloodLevel <= 0 && (healing.BloodlossModifier < 0 || !healing.Damage.Empty);

    /// <summary>Gauze and bandages: what internal bleeding can be packed with.</summary>
    private bool IsPackGauze(EntityUid item) =>
        TryComp<HealingComponent>(item, out var healing) && healing.BloodlossModifier < 0 && healing.ModifyBloodLevel <= 0;

    private void StartPack(EntityUid user, EntityUid gauze) =>
        StartTreat(user, SelfTreatKind.Pack, TargetBodyPart.Torso, gauze, PackSteps - (IsSkilled(user) ? 1 : 0));

    /// <summary>Seconds the "Stop the bleeding" button takes. On yourself it's twice that, and skilled people are faster.</summary>
    public const float StopBleedSeconds = 4f;
    public const float SkilledStopBleedMultiplier = 0.6f;

    public float StopBleedTime(EntityUid user, EntityUid target) =>
        StopBleedSeconds * (user == target ? 2f : 1f) * (IsSkilled(user) ? SkilledStopBleedMultiplier : 1f);

    /// <summary>
    /// What the button uses: a hemostat anywhere on you (closes the bleed for good), otherwise gauze or a bandage
    /// (stops it too, but the chest stays packed until surgery).
    /// </summary>
    public EntityUid? FindBleedStopper(EntityUid user)
    {
        EntityUid? gauze = null;
        foreach (var carried in CarriedMedical(user, int.MaxValue))
        {
            var item = GetEntity(carried.Item);
            if (IsHemostat(item))
                return item;
            if (gauze == null && IsPackGauze(item))
                gauze = item;
        }

        return gauze;
    }

    private bool IsHemostat(EntityUid item) => HasComp<Content.Shared._Shitmed.Medical.Surgery.Tools.HemostatComponent>(item);

    private void OnStopBleedRequest(BioMonitorStopBleedRequest msg, EntitySessionEventArgs args)
    {
        // Only for the body the bio-monitor is open on, while it is still allowed to be open.
        if (args.SenderSession.AttachedEntity is { } user && _viewers.TryGetValue(user, out var view) && StillValid(user, view))
            TryStopBleed(user, view.Target);
    }

    /// <summary>The "Stop the bleeding" button. True if it started. Public so tests can run it without a client.</summary>
    public bool TryStopBleed(EntityUid user, EntityUid target)
    {
        if (_mobState.IsIncapacitated(user) || !_blocker.CanInteract(user, target))
            return false;

        if (!_trauma.HasInternalBleeding(target))
        {
            _popup.PopupEntity(Loc.GetString("stop-bleed-none"), user, user);
            return false;
        }

        if (!_interaction.InRangeUnobstructed(user, target))
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-too-far"), user, user);
            return false;
        }

        if (FindBleedStopper(user) is not { } item)
        {
            _popup.PopupEntity(Loc.GetString("stop-bleed-need-item"), user, user, PopupType.SmallCaution);
            return false;
        }

        // Gauze on yourself is the packing minigame.
        if (user == target && !IsHemostat(item))
        {
            if (!CanStartTreat(user))
                return false;
            StartPack(user, item);
            return true;
        }

        // Losing blood hurts you every few seconds: that mustn't stop you from fixing exactly that.
        var started = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, StopBleedTime(user, target),
            new BioMonitorStopBleedDoAfterEvent { Item = GetNetEntity(item) }, eventTarget: target, target: target)
        {
            DistanceThreshold = SharedInteractionSystem.InteractionRange,
            BreakOnMove = true,
            BreakOnDamage = user != target,
            NeedHand = true,
        });

        if (started && user != target)
            _popup.PopupEntity(Loc.GetString("stop-bleed-other", ("user", Content.Shared.IdentityManagement.Identity.Entity(user, EntityManager))), target, target, PopupType.Medium);

        return started;
    }

    private void OnStopBleedDoAfter(Entity<TraumaBodyComponent> ent, ref BioMonitorStopBleedDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryGetEntity(args.Item, out var item) || !IsCarried(args.User, item.Value)
            || !_trauma.HasInternalBleeding(ent))
            return;

        args.Handled = true;
        if (IsHemostat(item.Value))
        {
            if (FindPart(ent, TargetBodyPart.Torso) is not { } torso)
                return;
            _trauma.Repair(ent, torso, TraumaKind.InternalBleeding, surgical: true);
            if (_trauma.HasInternalBleeding(ent))
                return;
            _popup.PopupEntity(Loc.GetString("stop-bleed-done"), ent, args.User, PopupType.Medium);
        }
        else
            FinishPack(ent, item.Value, args.User);

        if (_viewers.TryGetValue(args.User, out var view) && TryComp<ActorComponent>(args.User, out var actor))
            RaiseNetworkEvent(BuildState(args.User, view.Target, view.Source), actor.PlayerSession);
    }

    /// <summary>Pulling something out of yourself through the bio-monitor uses the pull minigame.</summary>
    private void StartPull(EntityUid user, EntityUid item, bool deep)
    {
        if (!CanStartTreat(user))
            return;

        var part = TargetBodyPart.Torso;
        if (TryComp<BulletFragmentComponent>(item, out var fragment) && fragment.Part is { } p)
            part = p;
        else if (TryComp<Content.Shared.Projectiles.EmbeddableProjectileComponent>(item, out var embed) && embed.TargetBodyPart is { } e)
            part = e;

        StartTreat(user, SelfTreatKind.Pull, part, item, 1, MetaData(item).EntityPrototype?.ID, deep);
    }

    private void StartTreat(EntityUid user, SelfTreatKind kind, TargetBodyPart part, EntityUid? item, int steps,
        string? prototype = null, bool deep = false)
    {
        if (!TryComp<ActorComponent>(user, out var actor))
            return;

        var session = new SelfTreatSession
        {
            Id = ++_nextTreatId,
            Kind = kind,
            Part = part,
            Item = item,
            Started = _timing.CurTime,
            NextPain = _timing.CurTime + PainTick,
        };
        _treating[user] = session;

        RaiseNetworkEvent(new SelfTreatStartMessage
        {
            Id = session.Id,
            Kind = kind,
            Part = (ushort) part,
            Easy = IsSkilled(user),
            Steps = steps,
            Prototype = prototype,
            Deep = deep,
            InstituteStyle = IsInstituteViewer(user),
        }, actor.PlayerSession);
    }

    private void CancelTreat(EntityUid user, bool tellClient)
    {
        if (!_treating.Remove(user, out var session))
            return;

        if (tellClient && TryComp<ActorComponent>(user, out var actor))
            RaiseNetworkEvent(new SelfTreatCancelMessage { Id = session.Id }, actor.PlayerSession);
    }

    /// <summary>The item is still there and still in reach (in hand, or stuck in you for a pull).</summary>
    private bool TreatStillValid(EntityUid user, SelfTreatSession session)
    {
        if (Deleted(user) || _mobState.IsIncapacitated(user) || !CanSelfTreat(user))
            return false;

        if (session.Item is not { } item || Deleted(item))
            return false;

        if (session.Kind == SelfTreatKind.Pull)
            return IsStuckIn(item, user, out _, out _);

        return IsCarried(user, item);
    }

    /// <summary>#Reclamation Project - the item dragged from the bar (if the user really carries it), else the active hand.</summary>
    private EntityUid? PickItem(EntityUid user, NetEntity? dragged)
    {
        if (dragged is { } net && TryGetEntity(net, out var item) && IsCarried(user, item.Value))
            return item;

        return _hands.GetActiveItem(user);
    }

    /// <summary>In a hand, or anywhere in the user's clothes, belt, pockets or bags (up to 4 containers deep).</summary>
    public bool IsCarried(EntityUid user, EntityUid item)
    {
        var current = item;
        for (var i = 0; i < 5; i++)
        {
            if (!_container.TryGetContainingContainer(current, out var container))
                return false;
            if (container.Owner == user)
                return true;
            current = container.Owner;
        }

        return false;
    }

    /// <summary>Medical items the user carries, for the bio-monitor hands/belt bar. Hands first.</summary>
    public List<BioMonitorCarriedItem> CarriedMedical(EntityUid user, int max = 12)
    {
        var list = new List<BioMonitorCarriedItem>();
        var seen = new HashSet<EntityUid>();
        foreach (var held in _hands.EnumerateHeld(user))
            AddCarried(list, seen, held, true, 0, max);
        foreach (var item in _inventory.GetHandOrInventoryEntities(user))
            AddCarried(list, seen, item, false, 0, max);
        return list;
    }

    private void AddCarried(List<BioMonitorCarriedItem> list, HashSet<EntityUid> seen, EntityUid item, bool inHand, int depth, int max)
    {
        if (list.Count >= max || !seen.Add(item))
            return;

        if (HasComp<HealingComponent>(item) || HasComp<TraumaSplintComponent>(item) || HasComp<Content.Shared._Shitmed.Medical.Surgery.Tools.HemostatComponent>(item))
        {
            list.Add(new BioMonitorCarriedItem
            {
                Item = GetNetEntity(item),
                Name = Name(item),
                Prototype = MetaData(item).EntityPrototype?.ID,
                InHand = inHand,
            });
        }

        if (depth >= 3 || !TryComp<ContainerManagerComponent>(item, out var manager))
            return;

        foreach (var container in manager.Containers.Values)
        {
            foreach (var inside in container.ContainedEntities)
                AddCarried(list, seen, inside, false, depth + 1, max);
        }
    }

    private void UpdateSelfTreat()
    {
        if (_treating.Count == 0)
            return;

        var now = _timing.CurTime;
        foreach (var (user, session) in _treating.ToArray())
        {
            if (!TreatStillValid(user, session))
            {
                CancelTreat(user, true);
                continue;
            }

            // A little pain the whole time, unless on a painkiller.
            if (now < session.NextPain)
                continue;
            session.NextPain = now + PainTick;
            if (!OnPainkiller(user))
                _popup.PopupEntity(Loc.GetString("self-treat-pain-small"), user, user, PopupType.SmallCaution);
        }
    }

    private void OnTreatMistake(SelfTreatMistakeMessage msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !_treating.TryGetValue(user, out var session)
            || session.Id != msg.Id
            || _timing.CurTime < session.NextMistake
            || session.Mistakes >= 10)
            return;

        session.NextMistake = _timing.CurTime + MistakeCooldown;
        session.Mistakes++;
        MistakePain(user, session.Part);
    }

    /// <summary>A lot of pain for a short while (a painkiller dulls it). The slip itself still does a little damage.</summary>
    private void MistakePain(EntityUid user, TargetBodyPart part)
    {
        var dulled = OnPainkiller(user);
        if (!dulled)
            PainScream(user);
        _stamina.TakeStaminaDamage(user, dulled ? MistakeStamina / 3f : MistakeStamina);
        if (!dulled)
            _jitter.DoJitter(user, TimeSpan.FromSeconds(2), true, 8f, 6f);
        _popup.PopupEntity(Loc.GetString(dulled ? "self-treat-pain-dulled" : "self-treat-pain-big"), user, user,
            dulled ? PopupType.SmallCaution : PopupType.MediumCaution);

        _damageable.TryChangeDamage(user, new DamageSpecifier { DamageDict = { ["Blunt"] = MistakeDamage } },
            true, interruptsDoAfters: false, origin: user, canSever: false, targetPart: part);
    }

    /// <summary>A scream from treatment pain (a mess-up or yanking a bullet out fast).</summary>
    private void PainScream(EntityUid user)
    {
        var now = _timing.CurTime;
        if (_nextScream.TryGetValue(user, out var next) && now < next)
            return;
        if (_nextScream.Count > 128)
        {
            foreach (var old in _nextScream.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
                _nextScream.Remove(old);
        }
        _nextScream[user] = now + ScreamCooldown;
        _chat.TryEmoteWithChat(user, "Scream");
    }

    private static float MinSeconds(SelfTreatKind kind) => kind switch
    {
        SelfTreatKind.Wrap => 2f,
        SelfTreatKind.SetBone => 1.5f,
        SelfTreatKind.Pull => 0.3f,
        SelfTreatKind.Pack => 3f,
        _ => 1f,
    };

    private void OnTreatResult(SelfTreatResultMessage msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !_treating.TryGetValue(user, out var session)
            || session.Id != msg.Id)
            return;

        _treating.Remove(user);
        if (!msg.Finished || !TreatStillValid(user, session))
            return;

        // Too fast to be real: ignore it.
        if ((_timing.CurTime - session.Started).TotalSeconds < MinSeconds(session.Kind))
            return;

        FinishTreat(user, session.Kind, session.Part, session.Item!.Value, session.Mistakes, Math.Clamp(msg.Rough, 0f, 1f));

        if (_viewers.TryGetValue(user, out var view) && TryComp<ActorComponent>(user, out var actor))
            RaiseNetworkEvent(BuildState(user, view.Target, view.Source), actor.PlayerSession);
    }

    /// <summary>Applies a finished minigame. Public so tests can run it without a client.</summary>
    public void FinishTreat(EntityUid user, SelfTreatKind kind, TargetBodyPart part, EntityUid item, int mistakes, float rough = 0f)
    {
        switch (kind)
        {
            case SelfTreatKind.Wrap:
                FinishWrap(user, part, item, mistakes);
                break;
            case SelfTreatKind.SetBone:
                FinishBone(user, part, item);
                break;
            case SelfTreatKind.Pull:
                FinishPull(user, item, rough);
                break;
            case SelfTreatKind.Pack:
                FinishPack(user, item, user);
                break;
        }
    }

    /// <summary>Wrap quality: clean wrap does a bit more than a normal bandage, each loose strip less.</summary>
    public static float WrapQuality(int mistakes) => mistakes <= 0 ? 1.25f : Math.Max(0.5f, 1f - 0.2f * mistakes);

    private void FinishWrap(EntityUid user, TargetBodyPart part, EntityUid item, int mistakes)
    {
        if (!TryComp<HealingComponent>(item, out var healing))
            return;

        var quality = WrapQuality(mistakes);
        if (healing.BloodlossModifier < 0 && TryComp<BloodstreamComponent>(user, out var blood))
        {
            _bloodstream.TryModifyBleedAmount(user, healing.BloodlossModifier * quality, blood);
            if (mistakes == 0 && blood.BleedAmount > 0 && blood.BleedAmount < 1f)
                _bloodstream.TryModifyBleedAmount(user, -blood.BleedAmount, blood);
        }

        if (!healing.Damage.Empty)
            _damageable.TryChangeDamage(user, healing.Damage * quality, true, origin: user, canSever: false, targetPart: part);

        if (healing.LimbHealingFraction > 0)
            _trauma.HealInjuredLimbs(user, healing.LimbHealingFraction * quality);

        UseOne(item);
        _popup.PopupEntity(Loc.GetString(mistakes == 0 ? "self-treat-wrap-good" : "self-treat-wrap-loose"), user, user);
    }

    private void FinishBone(EntityUid user, TargetBodyPart part, EntityUid splint)
    {
        if (FindPart(user, part) is not { } partUid || !HasComp<FractureComponent>(partUid))
            return;

        _trauma.ApplySplint(user, partUid, splint);
        _popup.PopupEntity(Loc.GetString("self-treat-bone-set"), user, user);
    }

    /// <summary>Extra bleeding from pulling fast: none / normal / heavy (+ a bit of damage when ripped out).</summary>
    public static float PullBleed(float rough) => rough < 0.34f ? 0f : rough < 0.7f ? PullNormalBleed : PullHeavyBleed;

    private void FinishPull(EntityUid user, EntityUid item, float rough)
    {
        if (!IsStuckIn(item, user, out _, out _))
            return;

        var part = TargetBodyPart.Torso;
        if (TryComp<BulletFragmentComponent>(item, out var fragment))
        {
            part = fragment.Part ?? part;
            RemoveFragment((item, fragment), user);
        }
        else if (TryComp<Content.Shared.Projectiles.EmbeddableProjectileComponent>(item, out var embed))
        {
            part = embed.TargetBodyPart ?? part;
            _projectile.RemoveEmbed(item, embed, user);
        }

        var bleed = PullBleed(rough);
        if (bleed > 0f && HoldsHemostat(user))
            bleed *= HemostatBleedMultiplier;

        if (bleed > 0f)
            _bloodstream.TryModifyBleedAmount(user, bleed);

        // Yanking it out fast hurts: you scream (a painkiller stops that). A full rip also does MistakePain below.
        if (rough >= 0.34f && rough < 0.7f && !OnPainkiller(user))
            PainScream(user);

        if (rough >= 0.7f)
        {
            _damageable.TryChangeDamage(user, new DamageSpecifier { DamageDict = { ["Slash"] = 4 } },
                true, interruptsDoAfters: false, origin: user, canSever: false, targetPart: part);
            MistakePain(user, part);
        }

        var key = bleed <= 0f ? "self-treat-pull-clean" : rough >= 0.7f ? "self-treat-pull-heavy" : "self-treat-pull-rough";
        _popup.PopupEntity(Loc.GetString(key, ("item", item)), user, user, bleed > 0f ? PopupType.SmallCaution : PopupType.Small);
    }

    private void FinishPack(EntityUid patient, EntityUid gauze, EntityUid user)
    {
        if (!_trauma.HasInternalBleeding(patient))
            return;

        _trauma.ReduceInternalBleeding(patient, 100f);
        EnsureComp<PackedWoundComponent>(patient);
        UseOne(gauze);
        _popup.PopupEntity(Loc.GetString("self-treat-pack-done"), patient, user, PopupType.Medium);
    }

    private void UseOne(EntityUid item)
    {
        if (TryComp<StackComponent>(item, out var stack))
            _stack.Use(item, 1, stack);
        else
            QueueDel(item);
    }
}
