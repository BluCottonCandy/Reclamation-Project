// #Reclamation Project - dirty wounds get infected: dirty gauze, or bullets pulled out with bare hands.
// Grows slowly, makes you sick from halfway on. Cured by antiseptic (or the cleaning minigame) and antibiotics.
using System.Linq;
using Content.Server.Body.Components;
using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Server.Popups;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Medical;

public sealed class WoundInfectionSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SolutionContainerSystem _solution = default!;
    [Dependency] private readonly TagSystem _tag = default!;
    [Dependency] private readonly BioMonitorSystem _bioMonitor = default!;

    public const string Antibiotics = "MisfitsAntibiotics";
    private static readonly ProtoId<TagPrototype> DirtyGauze = "N14DirtyGauze";

    /// <summary>Chance per dirty gauze used.</summary>
    public const float DirtyGauzeChance = 0.1f;
    /// <summary>Chance when something is pulled out of a wound without a hemostat.</summary>
    public const float BareHandsChance = 0.15f;

    public const float StartLevel = 10f;
    /// <summary>From here on it does damage.</summary>
    public const float SickLevel = 50f;
    /// <summary>Per tick: about 7 minutes from the start until it makes you sick.</summary>
    public const float Growth = 1f;
    public const float AntibioticHealing = 5f;
    public const float SickDamage = 1f;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MessageInterval = TimeSpan.FromMinutes(1);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WoundInfectionComponent, RejuvenateEvent>((uid, _, _) => RemComp<WoundInfectionComponent>(uid));
        SubscribeLocalEvent<AntisepticComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<AntisepticComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<AntisepticComponent, AntisepticDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<AntisepticComponent, ExaminedEvent>(OnExamined);
    }

    public float GetInfection(EntityUid body, TargetBodyPart part) =>
        TryComp<WoundInfectionComponent>(body, out var comp) ? comp.Parts.GetValueOrDefault(part) : 0f;

    /// <summary>Starts an infection, or makes one that is already there a bit worse. Synths can't get one.</summary>
    public bool Infect(EntityUid body, TargetBodyPart part)
    {
        if (_mobState.IsDead(body) || _bioMonitor.IsSynth(body) || !HasComp<BloodstreamComponent>(body))
            return false;

        if (!TryComp<WoundInfectionComponent>(body, out var comp))
        {
            comp = AddComp<WoundInfectionComponent>(body);
            comp.NextTick = _timing.CurTime + Interval;
        }

        comp.Parts[part] = Math.Min(100f, comp.Parts.GetValueOrDefault(part) + StartLevel);
        _popup.PopupEntity(Loc.GetString("wound-infection-start", ("part", PartName(part))), body, body, PopupType.SmallCaution);
        return true;
    }

    public void TryInfect(EntityUid body, TargetBodyPart part, float chance)
    {
        if (_random.Prob(chance))
            Infect(body, part);
    }

    /// <summary>A healing item was used on someone: dirty gauze can infect the wound.</summary>
    public void OnHealed(EntityUid item, EntityUid body, TargetBodyPart? part = null)
    {
        if (_tag.HasTag(item, DirtyGauze))
            TryInfect(body, part ?? _bioMonitor.WorstPart(body), DirtyGauzeChance);
    }

    /// <summary>Takes this much infection off one part.</summary>
    public void Clean(EntityUid body, TargetBodyPart part, float amount)
    {
        if (!TryComp<WoundInfectionComponent>(body, out var comp) || !comp.Parts.TryGetValue(part, out var level))
            return;

        if (level - amount > 0.5f)
            comp.Parts[part] = level - amount;
        else
            comp.Parts.Remove(part);

        if (comp.Parts.Count == 0)
            RemComp<WoundInfectionComponent>(body);
    }

    public void UseAntiseptic(EntityUid item)
    {
        if (TryComp<AntisepticComponent>(item, out var comp) && --comp.Uses <= 0)
            QueueDel(item);
    }

    private string PartName(TargetBodyPart part) => Loc.GetString($"wound-infection-part-{part.ToString().ToLowerInvariant()}");

    #region The ordinary way

    private void OnUseInHand(Entity<AntisepticComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;
        TryStart(ent, args.User, args.User);
    }

    private void OnAfterInteract(Entity<AntisepticComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<BloodstreamComponent>(target))
            return;
        args.Handled = true;
        TryStart(ent, args.User, target);
    }

    public bool TryStart(Entity<AntisepticComponent> ent, EntityUid user, EntityUid target)
    {
        if (!HasComp<WoundInfectionComponent>(target))
        {
            _popup.PopupEntity(Loc.GetString("wound-infection-none"), target, user);
            return false;
        }

        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(ent.Comp.Delay),
            new AntisepticDoAfterEvent(), ent, target, ent)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnHandChange = true,
        });
    }

    private void OnDoAfter(Entity<AntisepticComponent> ent, ref AntisepticDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Args.Target is not { } target
            || !TryComp<WoundInfectionComponent>(target, out var infection) || infection.Parts.Count == 0)
            return;

        args.Handled = true;
        var worst = infection.Parts.MaxBy(p => p.Value).Key;
        Clean(target, worst, ent.Comp.Strength);
        UseAntiseptic(ent);
        _popup.PopupEntity(Loc.GetString("wound-infection-cleaned", ("part", PartName(worst))), target, args.Args.User);
    }

    private void OnExamined(Entity<AntisepticComponent> ent, ref ExaminedEvent args) =>
        args.PushMarkup(Loc.GetString("antiseptic-examine", ("uses", ent.Comp.Uses)));

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<WoundInfectionComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextTick)
                continue;
            comp.NextTick = now + Interval;
            Tick(uid, comp);
        }
    }

    /// <summary>One step of growing or healing. Public for tests.</summary>
    public void Tick(EntityUid uid, WoundInfectionComponent comp)
    {
        if (_mobState.IsDead(uid))
            return;

        var antibiotics = HasAntibiotics(uid);
        foreach (var part in comp.Parts.Keys.ToArray())
        {
            if (antibiotics)
                Clean(uid, part, AntibioticHealing);
            else
                comp.Parts[part] = Math.Min(100f, comp.Parts[part] + Growth);
        }

        if (comp.Parts.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("wound-infection-end"), uid, uid);
            return;
        }

        if (antibiotics || comp.Parts.Values.Max() < SickLevel)
            return;

        _damage.TryChangeDamage(uid, new DamageSpecifier { DamageDict = { ["Poison"] = SickDamage } }, true, interruptsDoAfters: false);
        if (_timing.CurTime < comp.NextMessage)
            return;
        comp.NextMessage = _timing.CurTime + MessageInterval;
        _popup.PopupEntity(Loc.GetString("wound-infection-fever"), uid, uid, PopupType.SmallCaution);
    }

    private bool HasAntibiotics(EntityUid uid) =>
        TryComp<BloodstreamComponent>(uid, out var blood)
        && _solution.TryGetSolution(uid, blood.ChemicalSolutionName, out _, out var chem)
        && chem.GetTotalPrototypeQuantity(Antibiotics) > 0;
}
