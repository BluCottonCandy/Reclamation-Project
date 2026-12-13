using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Traits;
using Content.Shared._ReclamationProject.Institute.Courser;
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

    public override void Initialize()
    {
        SubscribeLocalEvent<CourserSynthComponent, DetermineEntityLanguagesEvent>(OnCourserLanguages);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn, after: new[] { typeof(TraitSystem) });
    }

    // Coursers retain Technospeak regardless of their cover job or language refreshes.
    private void OnCourserLanguages(Entity<CourserSynthComponent> courser, ref DetermineEntityLanguagesEvent args)
    {
        args.SpokenLanguages.Add(Technospeak);
        args.UnderstoodLanguages.Add(Technospeak);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args) => GrantJobLanguage(args.Mob, args.JobId);

    public void GrantJobLanguage(EntityUid mob, string? job)
    {
        if (job != null && _prototypes.Index<DepartmentPrototype>("Institute").Roles.Contains(job))
            _languages.AddLanguage(mob, Technospeak);
    }
}
