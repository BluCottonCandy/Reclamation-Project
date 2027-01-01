// #Reclamation Project - the Director's muscles carry the Director's powers and eyes into any body (user, 2026-12-30).
// What the body doesn't have yet comes from CyberGrantComponents on the augment. This handles the rest: things every body
// already has (stamina), and weaker versions somebody has already (a Courser's relay step). All of it goes back to what it
// was when the augment stops working. A real Director already has everything, so nothing changes for them.
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.HookArm;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Powers;
using Content.Shared.Damage.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Cyberware;

[RegisterComponent]
public sealed partial class CyberDirectorPowersComponent : Component
{
    /// <summary>The numbers are copied from this body, so they always match a real Director's.</summary>
    [DataField] public EntProtoId Director = "MobInstituteDirector";

    /// <summary>Puts back what was changed.</summary>
    [ViewVariables] public List<Action> Undo = new();
}

public sealed class CyberDirectorPowersSystem : EntitySystem
{
    [Dependency] private readonly BloodstreamSystem _blood = default!;
    [Dependency] private readonly DirectorDisguiseSystem _disguise = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberDirectorPowersComponent, CyberAugmentToggledEvent>(OnToggled);
        SubscribeLocalEvent<CyberDirectorPowersComponent, CyberAugmentStoppingEvent>(OnStopping);
    }

    private void OnToggled(Entity<CyberDirectorPowersComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (args.Active)
            Improve(ent, args.Body);
    }

    private void OnStopping(Entity<CyberDirectorPowersComponent> ent, ref CyberAugmentStoppingEvent args)
    {
        var undo = ent.Comp.Undo.ToArray();
        ent.Comp.Undo.Clear();
        if (TerminatingOrDeleted(args.Body))
            return;

        // The disguise goes with the augment, so they can't be left stuck with somebody else's face.
        if (CompOrNull<CyberGrantComponentsComponent>(ent)?.Added.Contains("DirectorDisguise") == true &&
            TryComp<DirectorDisguiseComponent>(args.Body, out var disguise) && disguise.Disguised)
            _disguise.Revert((args.Body, disguise));

        foreach (var action in undo)
            action();
    }

    private void Improve(Entity<CyberDirectorPowersComponent> ent, EntityUid body)
    {
        var director = _proto.Index(ent.Comp.Director);
        var undo = ent.Comp.Undo;

        // Changes one component, and remembers how to put it back.
        void Change<T>(Func<T, T, Action> change) where T : Component, new()
        {
            if (!TryComp<T>(body, out var mine) || !director.TryGetComponent<T>(out var best, _factory))
                return;
            var back = change(mine, best);
            undo.Add(() =>
            {
                if (!mine.Deleted)
                    back();
            });
        }

        Change<StaminaComponent>((mine, best) =>
        {
            var (limit, decay) = (mine.CritThreshold, mine.Decay);
            mine.CritThreshold = MathF.Max(limit, best.CritThreshold);
            mine.Decay = MathF.Max(decay, best.Decay);
            Dirty(body, mine);
            return () =>
            {
                (mine.CritThreshold, mine.Decay) = (limit, decay);
                Dirty(body, mine);
            };
        });
        Change<HookArmComponent>((mine, best) =>
        {
            var old = (mine.Range, mine.Recharge, mine.ReelSpeed, mine.HoldOnArrival);
            (mine.Range, mine.Recharge, mine.ReelSpeed, mine.HoldOnArrival) = (best.Range, best.Recharge, best.ReelSpeed, best.HoldOnArrival);
            return () => (mine.Range, mine.Recharge, mine.ReelSpeed, mine.HoldOnArrival) = old;
        });
        Change<RelayStepComponent>((mine, best) =>
        {
            var old = (mine.Range, mine.Recharge);
            (mine.Range, mine.Recharge) = (best.Range, best.Recharge);
            return () => (mine.Range, mine.Recharge) = old;
        });
        Change<ThreatSenseComponent>((mine, best) =>
        {
            var old = (mine.Arrows, mine.Range);
            (mine.Arrows, mine.Range) = (best.Arrows, best.Range);
            return () => (mine.Arrows, mine.Range) = old;
        });
        Change<CommandVoiceComponent>((mine, best) =>
        {
            var old = (mine.Range, mine.Duration, mine.Recharge, mine.Speed, mine.DamageTaken);
            (mine.Range, mine.Duration, mine.Recharge, mine.Speed, mine.DamageTaken) =
                (best.Range, best.Duration, best.Recharge, best.Speed, best.DamageTaken);
            return () => (mine.Range, mine.Duration, mine.Recharge, mine.Speed, mine.DamageTaken) = old;
        });
        Change<MindReadComponent>((mine, best) =>
        {
            var old = (mine.Time, mine.NameOnly);
            (mine.Time, mine.NameOnly) = (best.Time, best.NameOnly);
            return () => (mine.Time, mine.NameOnly) = old;
        });
        Change<InstituteAugmentComponent>((mine, best) =>
        {
            var old = mine.DamageMultiplier;
            mine.DamageMultiplier = MathF.Min(old, best.DamageMultiplier);
            return () => mine.DamageMultiplier = old;
        });

        // SyntheticSustenance switches blood loss off and never puts it back by itself.
        if (CompOrNull<CyberGrantComponentsComponent>(ent)?.Added.Contains("SyntheticSustenance") == true && HasComp<BloodstreamComponent>(body))
            undo.Add(() => _blood.SetBloodLossThreshold(body, new BloodstreamComponent().BloodlossThreshold));
    }
}
