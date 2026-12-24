using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Traits;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared._ReclamationProject.Institute.Courser;
using Content.Shared._ReclamationProject.Institute.Human;
using Content.Shared.Language;
using Content.Shared.Language.Events;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute;

public sealed class InstituteLanguageSystem : EntitySystem
{
    public static readonly ProtoId<LanguagePrototype> Technospeak = "InstituteTechnospeak";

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
        args.SpokenLanguages.Add(Technospeak);
        args.UnderstoodLanguages.Add(Technospeak);
    }

    // Augmented Humans and the Director race too, in any job (user, 2026-12-23).
    private void OnAugmentedLanguages(Entity<AugmentedHumanComponent> augmented, ref DetermineEntityLanguagesEvent args)
    {
        AddRaceLanguages(augmented, ref args);
        args.SpokenLanguages.Add(Technospeak);
        args.UnderstoodLanguages.Add(Technospeak);
    }

    // Institute Humans only learn Technospeak from an Institute job.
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
        if (job != null && _prototypes.Index<DepartmentPrototype>("Institute").Roles.Contains(job))
            _languages.AddLanguage(mob, Technospeak);
    }
}
