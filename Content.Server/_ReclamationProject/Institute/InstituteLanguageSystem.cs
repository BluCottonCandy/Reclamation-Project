using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Traits;
using Content.Shared.Language;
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
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn, after: new[] { typeof(TraitSystem) });
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args) => GrantJobLanguage(args.Mob, args.JobId);

    public void GrantJobLanguage(EntityUid mob, string? job)
    {
        // Grant by job, never by species or by the ID card the character carries.
        if (job != null && _prototypes.Index<DepartmentPrototype>("Institute").Roles.Contains(job))
            _languages.AddLanguage(mob, Technospeak);
    }
}
