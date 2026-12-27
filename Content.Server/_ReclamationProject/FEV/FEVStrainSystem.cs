// #Reclamation Project - FEV strains: Super Mutant, Mutation, Curling-13, Healing, Sickness and the FEV Cure.
using System.Linq;
using System.Threading.Tasks;
using Content.Server._Misfits.Disease;
using Content.Server._ReclamationProject.Magic;
using Content.Server.Body.Components;
using Content.Server.Humanoid;
using Content.Server.Medical;
using Content.Server.Mind;
using Content.Server.Preferences.Managers;
using Content.Server.SuperMutant.Systems;
using Content.Shared._Misfits.Disease;
using Content.Shared._Misfits.Disease.Components;
using Content.Shared._Misfits.Genetics.Mutations;
using Content.Shared.CCVar;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.EntityEffects;
using Content.Shared.Humanoid;
using Content.Shared.NPC.Components;
using Content.Shared.Popups;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.FEV;

public enum FEVStrain : byte
{
    SuperMutant,
    Mutation,
    Curling13,
    Healing,
    Sickness,
    Cure,
    Shapeshifter,
    Decay,
}

/// <summary>Tracks how much of each strain has passed through someone, and what the strains changed.</summary>
[RegisterComponent]
public sealed partial class FEVStrainExposureComponent : Component
{
    [ViewVariables]
    public Dictionary<FEVStrain, float> Metabolized = new();

    /// <summary>Mutations given by the Mutation strain (the FEV Cure takes them away).</summary>
    [ViewVariables]
    public List<string> StrainMutations = new();

    /// <summary>The species before a this-round-only Super Mutant change.</summary>
    [ViewVariables]
    public string? RoundOriginalSpecies;
}

/// <summary>
/// Every FEV strain works per 20u dose: once 20u of one strain has passed through someone's blood, it takes effect.
/// Curling-13 is the exception: it burns as it goes (2.5 Cellular per 1u on humans, 4x on mutants).
/// So does the Decay strain: 2 Cellular per 1u, the same for everyone, because it's meant to be breathed in as gas.
/// Synths and robots (no blood) are unaffected.
/// </summary>
public sealed class FEVStrainSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IServerPreferencesManager _prefs = default!;
    [Dependency] private readonly IServerNetManager _net = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly VomitSystem _vomit = default!;
    [Dependency] private readonly MagicFEVSystem _magicFev = default!;
    [Dependency] private readonly SuperMutantTransformationSystem _superMutant = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly MutationSystem _mutation = default!;
    [Dependency] private readonly DiseaseSystem _disease = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly MindSystem _mind = default!;

    public const float DoseSize = 20f;
    public const float SuperMutantChance = 0.5f;
    public const float CurlingDamagePerUnit = 2.5f;
    public const float CurlingMutantMultiplier = 4f;
    public const float DecayDamagePerUnit = 2f;
    public static readonly ProtoId<DiseasePrototype> Sickness = "FEVSickness";

    public static readonly HashSet<string> MutantSpecies = new() { "SuperMutant", "Nightkin", "Ghoul", "GhoulGlowing" };
    public static readonly HashSet<string> MutantFactions = new() { "SuperMutant", "PlayerSuperMutant", "Feral", "Deathclaw" };
    private static readonly HashSet<string> SuperMutantSpecies = new() { "SuperMutant", "Nightkin" };

    /// <summary>Everything the FEV Cure flushes out of the blood.</summary>
    public static readonly string[] StrainReagents =
    {
        "FEVSuperMutantStrain", "FEVMutationStrain", "FEVCurling13", "FEVSicknessStrain", "MagicFEVPsiSerum",
        "FEVShapeshifterStrain", "FEVDecayStrain",
    };

    /// <summary>Called every metabolism tick while a strain is in someone's blood.</summary>
    public void Exposure(EntityUid uid, FEVStrain strain, float metabolized)
    {
        if (!HasComp<BloodstreamComponent>(uid))
            return;

        if (strain is FEVStrain.Curling13 or FEVStrain.Decay)
        {
            var amount = metabolized * (strain == FEVStrain.Decay ? DecayDamagePerUnit
                : CurlingDamagePerUnit * (IsMutant(uid) ? CurlingMutantMultiplier : 1f));
            _damage.TryChangeDamage(uid, new DamageSpecifier(_proto.Index<DamageTypePrototype>("Cellular"), amount),
                ignoreResistances: true, interruptsDoAfters: false);
            return;
        }

        if (strain == FEVStrain.Shapeshifter)
        {
            EntityManager.System<ShapeshifterStrainSystem>().Dose(uid, metabolized);
            return;
        }

        var exposure = EnsureComp<FEVStrainExposureComponent>(uid);
        exposure.Metabolized.TryGetValue(strain, out var total);
        total += metabolized;
        while (total >= DoseSize)
        {
            total -= DoseSize;
            Resolve(uid, strain, exposure);
        }
        exposure.Metabolized[strain] = total;
    }

    public bool IsMutant(EntityUid uid)
    {
        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && MutantSpecies.Contains(humanoid.Species.Id))
            return true;

        return TryComp<NpcFactionMemberComponent>(uid, out var faction)
               && faction.Factions.Any(f => MutantFactions.Contains(f.Id));
    }

    /// <summary>One full dose of a strain has gone through.</summary>
    public void Resolve(EntityUid uid, FEVStrain strain, FEVStrainExposureComponent exposure)
    {
        switch (strain)
        {
            case FEVStrain.SuperMutant:
                SuperMutantDose(uid, exposure);
                break;
            case FEVStrain.Mutation:
                MutationDose(uid, exposure);
                break;
            case FEVStrain.Healing:
                if (TryComp<DamageableComponent>(uid, out var damageable))
                    _damage.SetAllDamage(uid, damageable, 0);
                _popup.PopupEntity(Loc.GetString("fev-strain-healed"), uid, uid, PopupType.Medium);
                break;
            case FEVStrain.Sickness:
                _disease.AddDisease(uid, Sickness);
                break;
            case FEVStrain.Cure:
                Cure(uid, exposure);
                break;
        }
    }

    private void SuperMutantDose(EntityUid uid, FEVStrainExposureComponent exposure)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || SuperMutantSpecies.Contains(humanoid.Species.Id))
            return;

        if (_magicFev.IsWhitelisted(uid))
        {
            _superMutant.TransformFromStrain(uid, persist: true);
            return;
        }

        if (_random.Prob(SuperMutantChance))
        {
            exposure.RoundOriginalSpecies = humanoid.Species.Id;
            _superMutant.TransformFromStrain(uid, persist: false);
            return;
        }

        StrainSick(uid);
    }

    private void MutationDose(EntityUid uid, FEVStrainExposureComponent exposure)
    {
        var mutatable = _mutation.EnsureMutatable(uid);
        var options = _proto.EnumeratePrototypes<EntityPrototype>()
            .Where(p => !p.Abstract
                        && p.TryGetComponent<MutationComponent>(out var mutation, EntityManager.ComponentFactory)
                        && !mutation.Locked
                        && !exposure.StrainMutations.Contains(p.ID))
            .ToList();

        if (options.Count == 0)
            return;

        var picked = _random.Pick(options);
        if (_mutation.AddMutation((mutatable.Owner, mutatable.Comp), new EntProtoId<MutationComponent>(picked.ID), automatic: true))
            exposure.StrainMutations.Add(picked.ID);
        _popup.PopupEntity(Loc.GetString("fev-strain-mutated"), uid, uid, PopupType.MediumCaution);
    }

    private void StrainSick(EntityUid uid)
    {
        var damage = new DamageSpecifier(_proto.Index<DamageTypePrototype>("Radiation"), 8f)
                     + new DamageSpecifier(_proto.Index<DamageTypePrototype>("Cellular"), 4f);
        _damage.TryChangeDamage(uid, damage, ignoreResistances: true, interruptsDoAfters: false);
        _vomit.Vomit(uid);
        _popup.PopupEntity(Loc.GetString("fev-strain-rejected"), uid, uid, PopupType.MediumCaution);
    }

    /// <summary>
    /// The FEV Cure: flushes every FEV strain out of the blood, ends the FEV Sickness, takes away strain mutations,
    /// and turns a Super Mutant back into a human (saved to the character).
    /// </summary>
    public void Cure(EntityUid uid, FEVStrainExposureComponent? exposure = null)
    {
        exposure ??= CompOrNull<FEVStrainExposureComponent>(uid);

        if (TryComp<BloodstreamComponent>(uid, out var blood)
            && _solution.ResolveSolution(uid, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out _))
        {
            foreach (var reagent in StrainReagents)
                _solution.RemoveReagent(blood.ChemicalSolution.Value, reagent, 1000);
        }

        if (TryComp<DiseaseCarrierComponent>(uid, out var carrier) && carrier.Diseases.ContainsKey(Sickness))
            _disease.CureDisease(uid, carrier, Sickness);

        if (exposure != null)
        {
            if (exposure.StrainMutations.Count > 0 && TryComp<MutatableComponent>(uid, out var mutatable))
            {
                foreach (var mutation in exposure.StrainMutations)
                    _mutation.RemoveMutation((uid, mutatable), new EntProtoId<MutationComponent>(mutation), automatic: true);
            }
            exposure.StrainMutations.Clear();
            exposure.Metabolized.Remove(FEVStrain.SuperMutant);
            exposure.Metabolized.Remove(FEVStrain.Mutation);
            exposure.Metabolized.Remove(FEVStrain.Sickness);
        }

        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && SuperMutantSpecies.Contains(humanoid.Species.Id))
        {
            var back = exposure?.RoundOriginalSpecies ?? "Human";
            _humanoid.SetSpecies(uid, back);
            if (exposure != null)
                exposure.RoundOriginalSpecies = null;
            if (_mind.TryGetMind(uid, out _, out var mind) && mind.Session != null)
                _ = RevertProfile(mind.Session);
        }

        _popup.PopupEntity(Loc.GetString("fev-strain-cured"), uid, uid, PopupType.Medium);
    }

    /// <summary>Saves "human again" to the character, if their saved character is a Super Mutant.</summary>
    private async Task RevertProfile(ICommonSession session)
    {
        try
        {
            var prefs = _prefs.GetPreferences(session.UserId);
            var slot = prefs.SelectedCharacterIndex;
            if (!prefs.Characters.TryGetValue(slot, out var profile) || profile is not HumanoidCharacterProfile humanoid)
                return;
            if (!SuperMutantSpecies.Contains(humanoid.Species))
                return;

            var updated = humanoid.WithSpecies("Human").WithJobPriority("SuperMutant", JobPriority.Never);
            await _prefs.SetProfile(session.UserId, slot, updated);

            var message = new MsgPreferencesAndSettings
            {
                Preferences = _prefs.GetPreferences(session.UserId),
                Settings = new GameSettings { MaxCharacterSlots = _cfg.GetCVar(CCVars.GameMaxCharacterSlots) },
            };
            _net.ServerSendMessage(message, session.Channel);
        }
        catch (Exception e)
        {
            Log.Error($"FEV Cure could not save the character: {e}");
        }
    }
}

/// <summary>Reagent effect on every FEV strain: hands each metabolism tick to <see cref="FEVStrainSystem"/>.</summary>
public sealed partial class FEVStrainExposure : EntityEffect
{
    [DataField(required: true)]
    public FEVStrain Strain;

    protected override string? ReagentEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("fev-strain-guidebook-" + Strain.ToString().ToLowerInvariant());

    public override void Effect(EntityEffectBaseArgs args)
    {
        if (args is not EntityEffectReagentArgs reagentArgs || reagentArgs.Reagent == null)
            return;

        var metabolized = 1f * (float) reagentArgs.Scale;
        args.EntityManager.System<FEVStrainSystem>().Exposure(args.TargetEntity, Strain, metabolized);
    }
}
