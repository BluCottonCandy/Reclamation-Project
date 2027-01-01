// #Reclamation Project - Pip-Boy bio-monitor + bullet embedding
using System.Linq;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Medical.Components;
using Content.Server.Popups;
using Content.Server._ReclamationProject.Medical;
using Content.Server.Radiation.Components;
using Content.Server.Temperature.Components;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Armor;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Content.Server.GameTicking;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Medical.BioMonitor;

/// <summary>
/// The Pip-Boy bio-monitor: a body-doll health screen.
/// A Pip-Boy can read its wearer. Skilled medics and handheld scanners can also assess other patients.
/// Also rolls bullet fragments into limbs and handles pulling them out.
/// </summary>
public sealed partial class BioMonitorSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly Content.Server.Administration.Managers.IAdminManager _admin = default!; // #Reclamation Project - admin view
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly BloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedProjectileSystem _projectile = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly TagSystem _tag = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly TraumaSystem _trauma = default!;
    [Dependency] private readonly Content.Shared.Containers.ItemSlots.ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem _solutionContainer = default!;

    public const string ActionProto = "ActionReclamationBioMonitor";
    /// <summary>Shrapnel left in a body by explosions.</summary>
    public const string ShrapnelProto = "ReclamationShrapnelFragment";
    /// <summary>One roll per this much blast damage (at least one, at most <see cref="MaxShrapnelRolls"/>).</summary>
    public const float ShrapnelDamagePerRoll = 25f;
    public const int MaxShrapnelRolls = 3;
    public const float ShrapnelChance = 0.5f;

    /// <summary>Blasts that don't throw metal: fire, cold, energy and the like.</summary>
    private static readonly HashSet<string> NoShrapnelExplosions = new()
    {
        "Cryo", "FireBomb", "IncineratorExplosion", "Misfits40mmIncendiary", "MisfitsPulse",
        "MisfitsPlasma", "MisfitsNukaPlasma", "PowerSink", "Supermatter",
    };

    /// <summary>Hidden container on the body that holds bullet fragments.</summary>
    public const string FragmentContainer = "bio_monitor_fragments";
    private static readonly ProtoId<TagPrototype> PipBoyTag = "MisfitsPipBoy";

    /// <summary>Synths that know their own bodies: they self-med like INT 10.</summary>
    private static readonly HashSet<string> SelfMedicSpecies = new() { "Gen3Synth", "Courser" };

    /// <summary>INT needed to read your own body without a device, and to count as "using tools" when removing objects.</summary>
    public const int SkilledIntelligence = 10;
    /// <summary>Bare hands take this much longer than a tool.</summary>
    public const float HandsOnlyMultiplier = 2f;
    /// <summary>INT needed to pull things out without the extra-bleeding penalty.</summary>
    public const int CarefulIntelligence = 7;
    /// <summary>No perk and INT under 7: rough hands.</summary>
    public const float UnskilledBleedChance = 0.5f;
    /// <summary>INT 7-9.</summary>
    public const float CarefulBleedChance = 0.3f;
    /// <summary>Field Medic / INT 10 / synth working on their own body.</summary>
    public const float SelfMedBleedChance = 0.25f;
    public const float NormalBleedAmount = 2f;
    public const float HeavyBleedAmount = 4f;
    /// <summary>A hemostat in hand halves any bleed chance.</summary>
    public const float HemostatBleedMultiplier = 0.5f;
    public const float ScannerRange = 2.5f;
    /// <summary>How much a stuck fragment hurts a Gen 3 synth / Courser compared to a human.</summary>
    public const float SynthEmbedDamageMultiplier = 0.2f;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    private static readonly TargetBodyPart[] AllParts =
    {
        TargetBodyPart.Head, TargetBodyPart.Torso,
        TargetBodyPart.LeftArm, TargetBodyPart.LeftHand, TargetBodyPart.RightArm, TargetBodyPart.RightHand,
        TargetBodyPart.LeftLeg, TargetBodyPart.LeftFoot, TargetBodyPart.RightLeg, TargetBodyPart.RightFoot,
    };

    private sealed class Viewing
    {
        public EntityUid Target;
        public BioMonitorSource Source;
    }

    /// <summary>Viewer entity -> what they are looking at.</summary>
    private readonly Dictionary<EntityUid, Viewing> _viewers = new();
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawn);
        // #Reclamation Project - admin-spawned / taken-over bodies never get PlayerSpawnComplete: give them the button too.
        SubscribeLocalEvent<BodyComponent, PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<BioMonitorUserComponent, OpenBioMonitorActionEvent>(OnAction);
        SubscribeLocalEvent<BodyComponent, GetVerbsEvent<Verb>>(OnGetAssessmentVerb);
        SubscribeLocalEvent<BulletEmbedChanceComponent, ProjectileHitEvent>(OnBulletHit);
        SubscribeLocalEvent<BodyComponent, BeforeExplodeEvent>(OnExploded);
        // #Reclamation Project - admin rejuvenate also takes out every bullet fragment and bit of shrapnel.
        SubscribeLocalEvent<MobStateComponent, Content.Shared.Rejuvenate.RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<EmbeddableProjectileComponent, BioMonitorRemoveDoAfterEvent>(OnRemoveEmbedDoAfter);
        SubscribeLocalEvent<BulletFragmentComponent, BioMonitorRemoveDoAfterEvent>(OnRemoveFragmentDoAfter);

        SubscribeNetworkEvent<BioMonitorCloseMessage>(OnClientClose);
        SubscribeNetworkEvent<BioMonitorRemoveRequest>(OnRemoveRequest);
        InitializeSelfTreat(); // #Reclamation Project - self-treatment minigames
        InitializeAugmentScreen(); // #Reclamation Project - AUGMENTS button
    }

    #region Access

    private void OnPlayerSpawn(PlayerSpawnCompleteEvent args)
    {
        if (!HasComp<BodyComponent>(args.Mob))
            return;

        // The button itself only shows up while they can use it (see RefreshActions).
        EnsureComp<BioMonitorUserComponent>(args.Mob);
    }

    private void OnPlayerAttached(EntityUid uid, BodyComponent component, PlayerAttachedEvent args)
    {
        EnsureComp<BioMonitorUserComponent>(uid);
    }

    /// <summary>Has a Pip-Boy on or in hand, a med scanner in hand, or can self-med.</summary>
    // #Reclamation Project - a health scanner works from anywhere on you (pocket, belt, bag) when looking at yourself.
    public bool CanSelfScan(EntityUid user) => HasPipBoy(user) || CarriesScanner(user) || IsSkilled(user);

    private bool IsAssessmentAvailable(EntityUid user, EntityUid patient) =>
        user != patient && HasComp<BodyComponent>(patient) && HasComp<MobStateComponent>(patient) && IsSkilled(user);

    private void OnGetAssessmentVerb(EntityUid patient, BodyComponent component, GetVerbsEvent<Verb> args)
    {
        OnGetAdminVerb(patient, component, args); // #Reclamation Project - one subscription per event, so it rides along here
        if (!args.CanAccess || !args.CanInteract || !IsAssessmentAvailable(args.User, patient))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("bio-monitor-assess-health"),
            Act = () => Open(args.User, patient, BioMonitorSource.Intelligence),
        });
    }

    // #Reclamation Project - admins (a ghost too) can open anyone's bio-monitor and augment screen from the
    // right-click Admin menu. Nobody is asked and nobody is told.
    private void OnGetAdminVerb(EntityUid patient, BodyComponent component, GetVerbsEvent<Verb> args)
    {
        if (!HasComp<MobStateComponent>(patient) || !_admin.IsAdmin(args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("bio-monitor-admin-verb"),
            Category = VerbCategory.Admin,
            Act = () => Open(user, patient, BioMonitorSource.Admin),
        });
    }

    /// <summary>
    /// Show the Bio-monitor button only while it works: picking up / wearing a Pip-Boy or scanner adds it,
    /// dropping it removes it. INT 10, the Field Medic perk and synths always have it.
    /// </summary>
    private void RefreshActions()
    {
        var query = EntityQueryEnumerator<BioMonitorUserComponent>();
        while (query.MoveNext(out var uid, out var user))
        {
            var want = CanSelfScan(uid);
            if (want && user.Action == null)
            {
                _actions.AddAction(uid, ref user.Action, ActionProto);
            }
            else if (!want && user.Action != null)
            {
                _actions.RemoveAction(uid, user.Action);
                user.Action = null;
            }
        }
    }

    /// <summary>Gen 3 synth or Courser body.</summary>
    public bool IsSynth(EntityUid uid) =>
        TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && SelfMedicSpecies.Contains(humanoid.Species.Id);

    /// <summary>Institute staff and synths get the Institute-styled screen instead of the Pip-Boy one.</summary>
    public bool IsInstituteViewer(EntityUid viewer) =>
        IsSynth(viewer)
        || _mind.TryGetMind(viewer, out var mindId, out _) && HasComp<InstituteMemberComponent>(mindId);

    public bool HasPipBoy(EntityUid user)
    {
        foreach (var item in _inventory.GetHandOrInventoryEntities(user))
        {
            if (_tag.HasTag(item, PipBoyTag))
                return true;
        }

        return false;
    }

    /// <summary>
    /// "Can self-med": INT 10, the Field Medic perk, or being a Gen 3 synth / Courser.
    /// Lets you assess yourself or another patient without a device and counts as using tools when pulling things out.
    /// </summary>
    public bool IsSkilled(EntityUid user)
    {
        if (HasComp<SelfMedicComponent>(user))
            return true;

        if (IsSynth(user))
            return true;

        return _special.UsesSpecialStats(user)
               && _special.GetEffective(user, SpecialStat.Intelligence) >= SkilledIntelligence;
    }

    private int Intelligence(EntityUid user) =>
        _special.UsesSpecialStats(user) ? _special.GetEffective(user, SpecialStat.Intelligence) : 0;

    /// <summary>
    /// Chance (and how much) a wound starts bleeding when <paramref name="user"/> pulls something out of <paramref name="patient"/>.
    /// Skilled medics (Field Medic / INT 10 / synth) don't cause bleeding on others, but have a 25% chance on themselves.
    /// INT 7-9: 30% normal bleed. Anyone else: 50% heavy bleed. A hemostat halves the chance.
    /// </summary>
    public (float Chance, float Amount) BleedRisk(EntityUid user, EntityUid patient)
    {
        float chance, amount = NormalBleedAmount;
        if (IsSkilled(user))
            chance = user == patient ? SelfMedBleedChance : 0f;
        else if (Intelligence(user) >= CarefulIntelligence)
            chance = CarefulBleedChance;
        else
        {
            chance = UnskilledBleedChance;
            amount = HeavyBleedAmount;
        }

        if (HoldsHemostat(user))
            chance *= HemostatBleedMultiplier;

        return (chance, amount);
    }

    private bool HoldsScanner(EntityUid user) =>
        _hands.EnumerateHeld(user).Any(HasComp<HealthAnalyzerComponent>);

    private bool HoldsHemostat(EntityUid user) =>
        _hands.EnumerateHeld(user).Any(HasComp<HemostatComponent>);

    private void OnAction(Entity<BioMonitorUserComponent> ent, ref OpenBioMonitorActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        // Toggle: pressing the button again closes it.
        if (_viewers.ContainsKey(ent))
        {
            Close(ent, true);
            return;
        }

        BioMonitorSource source;
        if (HasPipBoy(ent))
            source = BioMonitorSource.PipBoy;
        else if (IsSkilled(ent))
            source = BioMonitorSource.Intelligence;
        else if (CarriesScanner(ent))
            source = BioMonitorSource.Scanner;
        else
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-no-access"), ent, ent, PopupType.SmallCaution);
            return;
        }

        Open(ent, ent, source);
    }

    private bool StillValid(EntityUid viewer, Viewing view)
    {
        if (Deleted(view.Target) || Deleted(viewer))
            return false;

        if (view.Target == viewer)
        {
            return view.Source switch
            {
                _ => CanSelfScan(viewer),
            };
        }

        if (view.Source == BioMonitorSource.Admin) // #Reclamation Project
            return _admin.IsAdmin(viewer);

        if (view.Source == BioMonitorSource.Intelligence)
            return IsAssessmentAvailable(viewer, view.Target) && _blocker.CanInteract(viewer, view.Target)
                && _interaction.InRangeAndAccessible(viewer, view.Target);

        return HoldsScanner(viewer)
               && _transform.InRange(Transform(viewer).Coordinates, Transform(view.Target).Coordinates, ScannerRange);
    }

    #endregion

    #region Window

    public void Open(EntityUid viewer, EntityUid target, BioMonitorSource source)
    {
        if (!TryComp<ActorComponent>(viewer, out var actor))
            return;

        var view = new Viewing { Target = target, Source = source };
        if (source == BioMonitorSource.Intelligence && viewer != target && !StillValid(viewer, view))
            return;

        // #Reclamation Project - a new scan (closed before, or someone else) asks for augment-scan permission again.
        if (!_viewers.TryGetValue(viewer, out var old) || old.Target != target)
            _augmentConsent.Remove(viewer);

        _viewers[viewer] = view;
        RaiseNetworkEvent(BuildState(viewer, target, source), actor.PlayerSession);
    }

    private void Close(EntityUid viewer, bool tellClient)
    {
        if (!_viewers.Remove(viewer))
            return;

        if (tellClient && TryComp<ActorComponent>(viewer, out var actor))
            RaiseNetworkEvent(new BioMonitorCloseMessage(), actor.PlayerSession);
    }

    private void OnClientClose(BioMonitorCloseMessage msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } viewer)
            _viewers.Remove(viewer);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextUpdate)
            return;

        _nextUpdate = _timing.CurTime + UpdateInterval;
        RefreshActions();
        UpdateSelfTreat(); // #Reclamation Project

        foreach (var (viewer, view) in _viewers.ToArray())
        {
            if (!TryComp<ActorComponent>(viewer, out var actor))
            {
                _viewers.Remove(viewer);
                continue;
            }

            if (!StillValid(viewer, view))
            {
                Close(viewer, true);
                continue;
            }

            RaiseNetworkEvent(BuildState(viewer, view.Target, view.Source), actor.PlayerSession);
        }
    }

    public BioMonitorStateMessage BuildState(EntityUid viewer, EntityUid target, BioMonitorSource source)
    {
        // On yourself a hemostat in a bag counts: the button takes it out for you.
        var hasTool = HoldsHemostat(viewer) || viewer == target && CanGrabHemostat(viewer);
        var skilled = IsSkilled(viewer);
        var (bleedChance, bleedAmount) = BleedRisk(viewer, target);

        var msg = new BioMonitorStateMessage
        {
            Target = GetNetEntity(target),
            TargetName = Name(target),
            Source = source,
            Self = viewer == target,
            Dead = _mobState.IsDead(target),
            Critical = _mobState.IsCritical(target),
            ViewerHasTool = hasTool,
            ViewerSkilled = skilled,
            InstituteStyle = IsInstituteViewer(viewer),
            // #Reclamation Project - only the Institute can tell a synth from a human on a scan.
            SyntheticPatient = IsSynth(target) && IsInstituteViewer(viewer),
        };

        // Overall health against the crit threshold.
        if (TryComp<DamageableComponent>(target, out var damageable))
        {
            if (_thresholds.TryGetThresholdForState(target, MobState.Critical, out var crit) && crit > 0)
                msg.Overall = Math.Clamp(100f - damageable.TotalDamage.Float() / crit.Value.Float() * 100f, 0f, 100f);

            msg.Radiation = damageable.Damage.DamageDict.GetValueOrDefault("Radiation").Float();
            msg.Suffocation = damageable.Damage.DamageDict.GetValueOrDefault("Asphyxiation").Float();
            msg.PoisonDamage = damageable.Damage.DamageDict.GetValueOrDefault("Poison").Float();

            msg.TotalDamage = damageable.TotalDamage.Float();
            foreach (var (type, amount) in damageable.Damage.DamageDict)
                if (amount > 0)
                    msg.BodyDamage[type] = amount.Float();
        }

        if (msg.Dead)
            msg.Overall = 0f;

        if (TryComp<BloodstreamComponent>(target, out var blood))
        {
            msg.Blood = Math.Clamp(_bloodstream.GetBloodLevelPercentage(target, blood) * 100f, 0f, 100f);
            msg.BleedRate = blood.BleedAmount;

            if (blood.ChemicalSolution is { } chems)
            {
                foreach (var reagent in chems.Comp.Solution.Contents)
                {
                    string id = reagent.Reagent.Prototype;
                    if (id.StartsWith("RadAway"))
                        msg.RadAway = true;
                    else if (id == "RadX")
                        msg.RadX = true;

                    var chem = new BioMonitorChem { Name = id, Quantity = MathF.Round(reagent.Quantity.Float(), 1) };
                    if (_proto.TryIndex<ReagentPrototype>(id, out var proto))
                    {
                        chem.Name = proto.LocalizedName;
                        chem.Kind = proto.Group switch
                        {
                            "Toxins" => BioMonitorChemKind.Poison,
                            "Medicine" => BioMonitorChemKind.Medicine,
                            "Narcotics" or "Chems" or "N14Alcohol" => BioMonitorChemKind.Drug,
                            _ => BioMonitorChemKind.Other,
                        };
                    }

                    msg.Chemicals.Add(chem);
                }

                // Worst first: poisons, then drugs, then medicine.
                msg.Chemicals = msg.Chemicals.OrderByDescending(c => c.Kind).ThenByDescending(c => c.Quantity).ToList();
            }
        }

        if (TryComp<RadiationReceiverComponent>(target, out var radiation))
            msg.RadExposure = radiation.CurrentRadiation;

        if (TryComp<TraumaBodyComponent>(target, out var trauma))
        {
            msg.InternalBleeding = trauma.InternalBleeding > 0f;
            msg.Packed = HasComp<PackedWoundComponent>(target);
            _trauma.AppendOrganFindings(target, trauma, msg.OrganFindings);
        }

        // #Reclamation Project - organ scan for the organ view.
        msg.Organs = OrganScan(target, ScanBlocked(viewer, target, source));

        if (TryComp<TemperatureComponent>(target, out var temp))
            msg.TemperatureC = temp.CurrentTemperature - 273.15f;

        if (TryComp<HungerComponent>(target, out var hunger))
        {
            HungerThreshold hungerLevel = hunger.CurrentThreshold;
            msg.Hunger = Loc.GetString($"bio-monitor-hunger-{hungerLevel.ToString().ToLowerInvariant()}");
        }

        if (TryComp<ThirstComponent>(target, out var thirst))
        {
            ThirstThreshold thirstLevel = thirst.CurrentThirstThreshold;
            msg.Thirst = Loc.GetString($"bio-monitor-thirst-{thirstLevel.ToString().ToLowerInvariant()}");
        }

        msg.Pulse = msg.Dead ? 0 : (int) MathF.Round(70f + (100f - msg.Overall) * 0.9f + (100f - msg.Blood) * 0.6f);

        // Limbs.
        var parts = new Dictionary<TargetBodyPart, BioMonitorPartState>();
        foreach (var part in AllParts)
            parts[part] = new BioMonitorPartState { Part = (ushort) part, Missing = true, Health = 0f };

        foreach (var (partUid, partComp) in _body.GetBodyChildren(target))
        {
            if (_body.GetTargetBodyPart(partComp) is not { } targetPart || !parts.TryGetValue(targetPart, out var state))
                continue;

            state.Missing = false;
            state.Health = 100f;

            if (TryComp<DamageableComponent>(partUid, out var partDamage))
            {
                if (TryComp<TraumaLimbComponent>(partUid, out var health) && health.OriginalFailureThreshold > 0f)
                    state.Health = _trauma.GetScannedLimbHealth(partUid, health).Current;
                else
                {
                    var max = partComp.IntegrityThresholds.GetValueOrDefault(TargetIntegrity.CriticallyWounded, 100f);
                    state.Health = Math.Clamp(100f - partDamage.TotalDamage.Float() / (max > 0f ? max : 100f) * 100f, 0f, 100f);
                }

                foreach (var (type, amount) in partDamage.Damage.DamageDict)
                {
                    if (amount > FixedPoint2.Zero)
                        state.Damage[type] = MathF.Round(amount.Float(), 1);
                }
            }

            if (TryComp<FractureComponent>(partUid, out var fracture))
            {
                state.Fracture = true;
                state.Splinted = fracture.Splinted;
                state.FractureHealing = MathF.Round(fracture.HealingProgress);
                // Bones knit on their own: 1% a minute normally, faster with regeneration or asleep on a medical bed.
                var perMinute = MathF.Max(0.01f, _trauma.RecoveryPerMinute(target));
                state.FractureMinutesLeft = (int) MathF.Ceiling((100f - fracture.HealingProgress) / perMinute);
            }
        }

        // Thrown knives, arrows etc. stuck on the outside of the body (vanilla embedding).
        var children = Transform(target).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!TryComp<EmbeddableProjectileComponent>(child, out var embed) || embed.Target != target)
                continue;

            AddStuck(parts, child, embed.TargetBodyPart, false, embed.RemovalTime ?? 3f, hasTool, skilled, bleedChance, bleedAmount);
        }

        // Bullet and shrapnel fragments: inside the body (hidden container), only reachable through the bio-monitor.
        if (_container.TryGetContainer(target, FragmentContainer, out var inside))
        {
            foreach (var frag in inside.ContainedEntities)
            {
                if (TryComp<BulletFragmentComponent>(frag, out var fragment))
                    AddStuck(parts, frag, fragment.Part, fragment.Deep, fragment.RemovalTime, hasTool, skilled, bleedChance, bleedAmount);
            }
        }

        msg.Parts = parts.Values.ToList();
        // #Reclamation Project - the hands/belt bar: medical items the viewer can drag onto their own body.
        if (viewer == target)
            msg.Carried = CarriedMedical(viewer);
        AddMinigameStats(target, msg);
        AddOperations(viewer, target, msg);
        if (viewer == target)
            AddFixes(viewer, msg);
        return msg;
    }

    private static readonly (string Key, Content.Shared._ReclamationProject.Medical.TraumaKind? Kind, Content.Shared._ReclamationProject.Cyberware.CyberSlot? Slot)[] OrganKeys =
    {
        ("brain", null, null),
        ("eyes", Content.Shared._ReclamationProject.Medical.TraumaKind.Eyes, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Eyes),
        ("heart", Content.Shared._ReclamationProject.Medical.TraumaKind.Heart, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Heart),
        ("lungs", Content.Shared._ReclamationProject.Medical.TraumaKind.Lungs, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Lungs),
        ("liver", Content.Shared._ReclamationProject.Medical.TraumaKind.Liver, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Liver),
        ("kidneys", Content.Shared._ReclamationProject.Medical.TraumaKind.Kidneys, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Kidneys),
        ("stomach", Content.Shared._ReclamationProject.Medical.TraumaKind.Stomach, Content.Shared._ReclamationProject.Cyberware.CyberSlot.Stomach),
        ("appendix", null, null),
    };

    /// <summary>#Reclamation Project - health of each organ (lowest of a pair), missing ones, and cyber replacements.</summary>
    /// <param name="hideCyber">A Scan Blocker is on: every organ reads as an ordinary one.</param>
    private List<BioMonitorOrganState> OrganScan(EntityUid target, bool hideCyber = false)
    {
        var health = new Dictionary<Content.Shared._ReclamationProject.Medical.TraumaKind, float>();
        foreach (var (organ, _) in _body.GetBodyOrgans(target))
        {
            if (!TryComp<Content.Shared._ReclamationProject.Medical.TraumaOrganComponent>(organ, out var o))
                continue;
            var pct = o.MaximumHealth > 0f ? Math.Clamp(o.CurrentHealth / o.MaximumHealth * 100f, 0f, 100f) : 0f;
            health[o.Kind] = health.TryGetValue(o.Kind, out var old) ? Math.Min(old, pct) : pct;
        }

        var cyber = new HashSet<Content.Shared._ReclamationProject.Cyberware.CyberSlot>();
        if (!hideCyber && TryComp<Content.Shared.Implants.Components.ImplantedComponent>(target, out var implanted) && implanted.ImplantContainer != null)
        {
            foreach (var implant in implanted.ImplantContainer.ContainedEntities)
            {
                if (TryComp<Content.Shared._ReclamationProject.Cyberware.CyberAugmentComponent>(implant, out var aug))
                    cyber.Add(aug.Slot);
            }
        }

        var trauma = CompOrNull<Content.Shared._ReclamationProject.Medical.TraumaBodyComponent>(target);
        var list = new List<BioMonitorOrganState>();
        foreach (var (key, kind, slot) in OrganKeys)
        {
            var state = new BioMonitorOrganState { Key = key };
            if (kind is { } k)
            {
                if (health.TryGetValue(k, out var h))
                    state.Health = h;
                else if (trauma != null && trauma.OriginalOrgans.ContainsKey(k))
                    state.Missing = true;
            }
            // These two have no health of their own: they are there or not.
            else if (OrganPlace(target, key) is { } place)
                state.Missing = place.Organ == null;
            else if (key == "appendix")
                continue;
            state.Cyber = slot is { } sl && cyber.Contains(sl);
            list.Add(state);
        }

        return list;
    }

    private void AddStuck(Dictionary<TargetBodyPart, BioMonitorPartState> parts, EntityUid item, TargetBodyPart? part,
        bool deep, float baseTime, bool hasTool, bool skilled, float bleedChance, float bleedAmount)
    {
        // This also makes fragments from older rounds stored under Groin accessible under Torso.
        if (!parts.TryGetValue(part ?? TargetBodyPart.Torso, out var state))
            state = parts[TargetBodyPart.Torso];

        state.Embedded.Add(new BioMonitorEmbedState
        {
            Item = GetNetEntity(item),
            Name = Name(item),
            Prototype = MetaData(item).EntityPrototype?.ID,
            Deep = deep,
            NeedsTool = deep && !hasTool,
            Seconds = RemovalSeconds(baseTime, deep, hasTool, skilled),
            BleedRisk = bleedChance,
            HeavyBleed = bleedAmount >= HeavyBleedAmount,
        });
    }

    #endregion

    #region Removing embedded objects

    private static float RemovalSeconds(float baseTime, bool deep, bool hasTool, bool skilled)
    {
        // INT 10 / Field Medic / synths count as using tools, except for deep fragments which need a real one.
        var tooled = hasTool || (skilled && !deep);
        return tooled ? baseTime : baseTime * HandsOnlyMultiplier;
    }

    /// <summary>Is this item stuck in (or on) the target? Gives how deep it is and the base removal time.</summary>
    private bool IsStuckIn(EntityUid item, EntityUid target, out bool deep, out float baseTime)
    {
        deep = false;
        baseTime = 3f;

        if (TryComp<BulletFragmentComponent>(item, out var fragment))
        {
            deep = fragment.Deep;
            baseTime = fragment.RemovalTime;
            return fragment.Target == target;
        }

        if (TryComp<EmbeddableProjectileComponent>(item, out var embed))
        {
            baseTime = embed.RemovalTime ?? 3f;
            return embed.Target == target;
        }

        return false;
    }

    private void OnRemoveRequest(BioMonitorRemoveRequest msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !_viewers.TryGetValue(user, out var view)
            || !TryGetEntity(msg.Target, out var target)
            || target != view.Target
            || !StillValid(user, view)
            || !TryGetEntity(msg.Item, out var item)
            || !IsStuckIn(item.Value, target.Value, out var deep, out var baseTime))
            return;

        if (!_interaction.InRangeUnobstructed(user, target.Value))
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-too-far"), user, user);
            return;
        }

        if (user == target)
            GrabHemostat(user); // #Reclamation Project - from a bag or pocket

        if (!_hands.TryGetEmptyHand(user, out _) && !HoldsHemostat(user))
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-need-hand"), user, user);
            return;
        }

        var hasTool = HoldsHemostat(user);
        var skilled = IsSkilled(user);

        if (deep && !hasTool)
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-needs-tool", ("item", item.Value)), user, user, PopupType.SmallCaution);
            return;
        }

        // #Reclamation Project - pulling something out of yourself is the pull minigame (fast = more bleeding).
        if (user == target)
        {
            StartPull(user, item.Value, deep);
            return;
        }

        StartRemoval(user, target.Value, item.Value, deep, baseTime);
    }

    /// <summary>Pull it out the ordinary way: a timer and a chance of bleeding.</summary>
    private bool StartRemoval(EntityUid user, EntityUid target, EntityUid item, bool deep, float baseTime)
    {
        var hasTool = HoldsHemostat(user);
        var skilled = IsSkilled(user);
        var (bleedChance, bleedAmount) = BleedRisk(user, target);
        var time = RemovalSeconds(baseTime, deep, hasTool, skilled);

        if (user != target)
            _popup.PopupEntity(Loc.GetString("bio-monitor-removing-other", ("user", user), ("item", item)), target, target, PopupType.MediumCaution);

        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, time,
            new BioMonitorRemoveDoAfterEvent { BleedChance = bleedChance, BleedAmount = bleedAmount }, eventTarget: item, target: target)
        {
            DistanceThreshold = SharedInteractionSystem.InteractionRange,
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnRemoveEmbedDoAfter(Entity<EmbeddableProjectileComponent> ent, ref BioMonitorRemoveDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.Target is not { } target)
            return;

        args.Handled = true;
        var part = ent.Comp.TargetBodyPart;
        _projectile.RemoveEmbed(ent, ent.Comp, args.User);
        AfterRemoved(ent, target, args.User, args.BleedChance, args.BleedAmount, part);
    }

    private void OnRemoveFragmentDoAfter(Entity<BulletFragmentComponent> ent, ref BioMonitorRemoveDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.Target is not { } target)
            return;

        args.Handled = true;
        var part = ent.Comp.Part;
        RemoveFragment(ent, args.User);
        AfterRemoved(ent, target, args.User, args.BleedChance, args.BleedAmount, part);
    }

    private void AfterRemoved(EntityUid item, EntityUid target, EntityUid user, float bleedChance, float bleedAmount, TargetBodyPart? part)
    {
        // Bare hands in a wound: dirt gets in. Field Medics and the like know to keep it clean.
        if (!HoldsHemostat(user) && !IsSkilled(user))
            _infection.TryInfect(target, part is { } p && AllParts.Contains(p) ? p : TargetBodyPart.Torso, WoundInfectionSystem.BareHandsChance);

        if (bleedChance > 0f && _random.Prob(Math.Clamp(bleedChance, 0f, 1f)))
        {
            _bloodstream.TryModifyBleedAmount(target, bleedAmount);
            _popup.PopupEntity(Loc.GetString("bio-monitor-removed-bleeding", ("item", item)), user, user, PopupType.SmallCaution);
        }
        else
        {
            _popup.PopupEntity(Loc.GetString("bio-monitor-removed", ("item", item)), user, user);
        }

        // Refresh right away so the list updates without waiting for the next tick.
        if (_viewers.TryGetValue(user, out var view) && TryComp<ActorComponent>(user, out var actor))
            RaiseNetworkEvent(BuildState(user, view.Target, view.Source), actor.PlayerSession);
    }

    /// <summary>#Reclamation Project - rejuvenate: every fragment inside the body is taken out and deleted.</summary>
    private void OnRejuvenate(Entity<MobStateComponent> ent, ref Content.Shared.Rejuvenate.RejuvenateEvent args)
    {
        RemoveAllFragments(ent);
        RemComp<PackedWoundComponent>(ent); // #Reclamation Project - packing limit goes too
        CancelTreat(ent, true);
    }

    /// <summary>#Reclamation Project - takes every fragment out of a body and deletes it (rejuvenate, magic revival).</summary>
    public void RemoveAllFragments(EntityUid uid)
    {
        if (!_container.TryGetContainer(uid, FragmentContainer, out var inside))
            return;
        foreach (var frag in inside.ContainedEntities.ToArray())
        {
            if (TryComp<BulletFragmentComponent>(frag, out var fragment))
                RemoveFragment((frag, fragment), null);
            QueueDel(frag);
        }
    }

    /// <summary>
    /// #Reclamation Project - pushes one fragment out of the body onto the floor (Augmented Human nanites).
    /// Returns false if there was none.
    /// </summary>
    public bool PushOutOneFragment(EntityUid uid)
    {
        if (!_container.TryGetContainer(uid, FragmentContainer, out var inside))
            return false;
        foreach (var frag in inside.ContainedEntities.ToArray())
        {
            if (!TryComp<BulletFragmentComponent>(frag, out var fragment))
                continue;
            RemoveFragment((frag, fragment), null); // drops out at their feet
            return true;
        }
        return false;
    }

    /// <summary>Expel one internal fragment or, if none remain, one lodged projectile.</summary>
    public bool PushOutOneEmbeddedObject(EntityUid uid)
    {
        if (PushOutOneFragment(uid))
            return true;

        var children = Transform(uid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!TryComp<EmbeddableProjectileComponent>(child, out var embed) || embed.Target != uid)
                continue;

            _projectile.RemoveEmbed(child, embed);
            return true;
        }

        return false;
    }

    /// <summary>Does this body have bullet fragments or shrapnel inside it?</summary>
    public bool HasStuckFragments(EntityUid uid) =>
        _container.TryGetContainer(uid, FragmentContainer, out var inside) && inside.ContainedEntities.Count > 0;

    /// <summary>Take a fragment out of the body: it drops out, then goes into the remover's hand if one is free.</summary>
    public void RemoveFragment(Entity<BulletFragmentComponent> fragment, EntityUid? remover)
    {
        if (fragment.Comp.Target is { } target && _container.TryGetContainer(target, FragmentContainer, out var inside))
            _container.Remove(fragment.Owner, inside);

        fragment.Comp.Target = null;
        fragment.Comp.Part = null;

        // Stops the passive damage tick.
        var ev = new RemoveEmbedEvent(remover);
        RaiseLocalEvent(fragment, ref ev);

        if (remover is { } user)
            _hands.TryPickupAnyHand(user, fragment);
    }

    #endregion

    #region Bullet embedding

    private void OnBulletHit(Entity<BulletEmbedChanceComponent> ent, ref ProjectileHitEvent args)
    {
        var target = args.Target;
        if (!HasComp<BodyComponent>(target) || !HasComp<MobStateComponent>(target) || _mobState.IsDead(target))
            return;

        if (!_random.Prob(Math.Clamp(ent.Comp.Chance, 0f, 1f)))
            return;

        // The same limb the shooter aimed at (Shitmed targeting); otherwise a random one.
        TargetBodyPart? part = null;
        if (args.Shooter is { } shooter && TryComp<TargetingComponent>(shooter, out var targeting))
            part = targeting.Target;
        part ??= _body.GetRandomBodyPart(target);

        // #Reclamation Project - power armor decides on its own: only a broken suit, or a shot that breaks through
        // what's left of it, lets the bullet in. Its armor rating isn't checked on top of that.
        if (HasComp<Content.Shared._Misfits.PowerArmor.PowerArmorWornComponent>(target))
        {
            if (PowerArmorStopsBullet(target, part ?? TargetBodyPart.Torso, args.Damage))
                return;
        }
        else if (TryComp<InventoryComponent>(target, out var inventory))
        {
            var armor = new CoefficientQueryEvent(SlotFlags.WITHOUT_POCKET);
            _inventory.RelayEvent((target, inventory), armor);
            if (armor.DamageModifiers.Coefficients.TryGetValue("Piercing", out var coefficient) &&
                coefficient <= (100 - ent.Comp.PiercingArmorThreshold) / 100f)
                return;
        }

        var fragment = Spawn(ent.Comp.Fragment, Transform(target).Coordinates);
        if (!EmbedFragment(fragment, target, part ?? TargetBodyPart.Torso, args.Shooter))
            QueueDel(fragment);
    }

    /// <summary>
    /// #Reclamation Project - power armor catches the bullet unless it's broken, or this shot breaks through what's
    /// left of it. Old-style suits use one integrity pool; modular suits use the plate over the limb that was hit.
    /// This runs before the bullet's damage lands, so "breaks through" means the shot is bigger than what's left.
    /// </summary>
    public bool PowerArmorStopsBullet(EntityUid target, TargetBodyPart part, DamageSpecifier damage)
    {
        if (!TryComp<Content.Shared._Misfits.PowerArmor.PowerArmorWornComponent>(target, out var worn) ||
            !Exists(worn.Armor))
            return false;

        var armor = worn.Armor;
        // Only the damage power armor soaks up counts (not radiation, poison and the like).
        var incoming = 0f;
        foreach (var (type, amount) in damage.DamageDict)
            if (amount > 0 && type is not ("Asphyxiation" or "Bloodloss" or "Cellular" or "Poison" or "Radiation"))
                incoming += amount.Float();

        if (TryComp<Content.Shared._ReclamationProject.PowerArmor.ModularPowerArmorComponent>(armor, out var modular))
        {
            if (modular.Absorption <= 0f)
                return false;

            var slot = part switch
            {
                TargetBodyPart.Head => Content.Shared._ReclamationProject.PowerArmor.ArmorPlateSlot.Helmet,
                TargetBodyPart.LeftArm or TargetBodyPart.RightArm => Content.Shared._ReclamationProject.PowerArmor.ArmorPlateSlot.Pauldrons,
                TargetBodyPart.LeftHand or TargetBodyPart.RightHand => Content.Shared._ReclamationProject.PowerArmor.ArmorPlateSlot.Gloves,
                _ => Content.Shared._ReclamationProject.PowerArmor.ArmorPlateSlot.Chest,
            };
            if (modular.BrokenSlots.Contains(slot) ||
                _itemSlots.GetItemOrNull(armor, Content.Shared._ReclamationProject.PowerArmor.PowerArmorPlates.Container(slot)) is not { } plate ||
                !TryComp<Content.Shared._ReclamationProject.PowerArmor.PowerArmorPlateComponent>(plate, out var plateComp) ||
                !TryComp<DamageableComponent>(plate, out var plateDamage))
                return false;

            var left = plateComp.HitPoints - plateDamage.TotalDamage.Float();
            return left > 0f && incoming * modular.Absorption <= left;
        }

        if (!TryComp<Content.Shared._Misfits.PowerArmor.PowerArmorIntegrityComponent>(armor, out var integrity) ||
            integrity.Broken || !TryComp<DamageableComponent>(armor, out var armorDamage))
            return false;

        var remaining = integrity.MaxIntegrity.Float() - armorDamage.TotalDamage.Float();
        return remaining > 0f && incoming * (1f - integrity.BleedthroughRatio) <= remaining;
    }

    /// <summary>
    /// Bombs, grenades, rockets and the like: a blast that hurts a living body can leave shrapnel in random limbs.
    /// </summary>
    private void OnExploded(Entity<BodyComponent> ent, ref BeforeExplodeEvent args)
    {
        if (NoShrapnelExplosions.Contains(args.Id)
            || !HasComp<MobStateComponent>(ent)
            || _mobState.IsDead(ent))
            return;

        var damage = args.Damage.GetTotal().Float();
        if (damage <= 0f)
            return;

        var rolls = Math.Clamp((int) MathF.Ceiling(damage / ShrapnelDamagePerRoll), 1, MaxShrapnelRolls);
        for (var i = 0; i < rolls; i++)
        {
            if (!_random.Prob(ShrapnelChance))
                continue;

            var part = _random.Pick(AllParts);
            var shrapnel = Spawn(ShrapnelProto, Transform(ent).Coordinates);
            if (!EmbedFragment(shrapnel, ent, part))
                QueueDel(shrapnel);
        }
    }

    /// <summary>
    /// Put a fragment inside the target's body, in the given limb. It sits in a hidden container so nobody can see,
    /// click or grab it: the only way out is the bio-monitor's Remove button.
    /// </summary>
    public bool EmbedFragment(EntityUid fragment, EntityUid target, TargetBodyPart part, EntityUid? shooter = null)
    {
        if (HasComp<Content.Shared._ReclamationProject.Minutemen.SettlerHealthComponent>(target) || !TryComp<BulletFragmentComponent>(fragment, out var comp))
            return false;

        // Don't put things into a limb that isn't there.
        var (partType, symmetry) = _body.ConvertTargetBodyPart(part);
        if (!_body.GetBodyChildrenOfType(target, partType, symmetry: symmetry).Any())
            part = TargetBodyPart.Torso;

        var inside = _container.EnsureContainer<Container>(target, FragmentContainer);
        if (!_container.Insert(fragment, inside))
            return false;

        comp.Target = target;

        // Starts the passive damage tick on that limb.
        var ev = new EmbedEvent(shooter, target, part);
        comp.Part = ev.BodyPart;
        RaiseLocalEvent(fragment, ref ev);

        // Synth tissue barely notices a fragment. Their nanites can't push it out, but it does very little harm.
        if (IsSynth(target) && TryComp<EmbedPassiveDamageComponent>(fragment, out var passive))
        {
            passive.Damage *= SynthEmbedDamageMultiplier;
            Dirty(fragment, passive);
        }

        return true;
    }

    #endregion
}
