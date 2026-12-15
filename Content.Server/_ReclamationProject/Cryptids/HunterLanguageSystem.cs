using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Traits;
using Content.Shared.Humanoid;
using Content.Shared.Language;
using Content.Shared.Language.Components;
using Content.Shared.Language.Events;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Cryptids;

public sealed class HunterLanguageSystem : EntitySystem
{
    public static readonly ProtoId<LanguagePrototype> Veyrath = "Veyrath";

    [Dependency] private readonly LanguageSystem _languages = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LanguageSpeakerComponent, DetermineEntityLanguagesEvent>(OnLanguages);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn, after: new[] { typeof(TraitSystem) });
    }

    private bool KnowsVeyrath(EntityUid uid) =>
        HasComp<CryptidHunterComponent>(uid) ||
        TryComp<HumanoidAppearanceComponent>(uid, out var body) && body.Species.Id == "Hunter";

    private void OnLanguages(Entity<LanguageSpeakerComponent> speaker, ref DetermineEntityLanguagesEvent args)
    {
        if (!KnowsVeyrath(speaker.Owner))
            return;

        args.SpokenLanguages.Add(Veyrath);
        args.UnderstoodLanguages.Add(Veyrath);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        // Job components can be added after the body's initial language list is built.
        if (KnowsVeyrath(args.Mob))
            _languages.UpdateEntityLanguages(args.Mob);
    }
}
