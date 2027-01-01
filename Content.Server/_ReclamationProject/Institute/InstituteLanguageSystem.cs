using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Traits;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared._ReclamationProject.Institute.Courser;
using Content.Shared._ReclamationProject.Institute.Human;
using Content.Shared.Language;
using Content.Shared.Language.Components;
using Content.Shared.Language.Events;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute;

public sealed class InstituteLanguageSystem : EntitySystem
{
    public static readonly ProtoId<LanguagePrototype> Technospeak = "InstituteTechnospeak";

    /// <summary>The only Institute jobs that speak Universal (user, 2026-12-29). The Director race has it on its body.</summary>
    private static readonly HashSet<string> UniversalJobs = new() { "InstituteDirector", "InstituteDivisionHead" };

    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly LanguageSystem _languages = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CourserSynthComponent, DetermineEntityLanguagesEvent>(OnCourserLanguages);
        SubscribeLocalEvent<AugmentedHumanComponent, DetermineEntityLanguagesEvent>(OnAugmentedLanguages);
        SubscribeLocalEvent<InstituteHumanComponent, DetermineEntityLanguagesEvent>(OnInstituteHumanLanguages);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn, after: new[] { typeof(TraitSystem) });
    }

    // Coursers retain Technospeak regardless of their cover job or language refreshes.
    private void OnCourserLanguages(Entity<CourserSynthComponent> courser, ref DetermineEntityLanguagesEvent args)
    {
        AddRaceLanguages(courser, ref args);
        AddInstituteLanguages(ref args);
    }

    // Augmented Humans and the Director race too, in any job (user, 2026-12-23).
    private void OnAugmentedLanguages(Entity<AugmentedHumanComponent> augmented, ref DetermineEntityLanguagesEvent args)
    {
        AddRaceLanguages(augmented, ref args);
        AddInstituteLanguages(ref args);
    }

    // Morse code as well since 2026-12-29 (user).
    private static void AddInstituteLanguages(ref DetermineEntityLanguagesEvent args)
    {
        foreach (var language in new[] { Technospeak, LanguageSystem.OperatorMorse })
        {
            args.SpokenLanguages.Add(language);
            args.UnderstoodLanguages.Add(language);
        }
    }

    // Institute Humans only learn Technospeak and Morse code from an Institute job.
    private void OnInstituteHumanLanguages(Entity<InstituteHumanComponent> human, ref DetermineEntityLanguagesEvent args)
        => AddRaceLanguages(human, ref args);

    /// <summary>
    /// The languages the race was made with. Some jobs (Brotherhood of Steel) replace the whole language list, which
    /// used to wipe them (user, 2026-12-23).
    /// </summary>
    private void AddRaceLanguages(EntityUid uid, ref DetermineEntityLanguagesEvent args)
    {
        if (MetaData(uid).EntityPrototype is not { } race || !race.TryGetComponent<LanguageKnowledgeComponent>(out var knows, _factory))
            return;

        foreach (var language in knows.SpokenLanguages)
            args.SpokenLanguages.Add(language);
        foreach (var language in knows.UnderstoodLanguages)
            args.UnderstoodLanguages.Add(language);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args) => GrantJobLanguage(args.Mob, args.JobId);

    public void GrantJobLanguage(EntityUid mob, string? job)
    {
        if (job == null || !_prototypes.Index<DepartmentPrototype>("Institute").Roles.Contains(job))
            return;

        _languages.AddLanguage(mob, Technospeak);
        // Morse code too (user, 2026-12-29).
        _languages.AddLanguage(mob, LanguageSystem.OperatorMorse);
        // Universal: everyone understands them, and they understand everyone.
        if (UniversalJobs.Contains(job))
            EnsureComp<UniversalLanguageSpeakerComponent>(mob);
        _languages.UpdateEntityLanguages(mob);
    }
}
