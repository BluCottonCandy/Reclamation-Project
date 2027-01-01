using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Traits;
using Content.Shared._Misfits.Traits;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared._ReclamationProject.Institute.Courser;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Human;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Humanoid;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Institute;

/// <summary>
/// #Reclamation Project - an Institute race keeps everything its race gives, whatever job it takes (user, 2026-12-23).
/// Jobs and traits replace whole components (a Brotherhood job swaps the language list, an Institute staff job a stronger
/// damage cut for a weaker one), so once spawning is done the race's own values are put back on top of the job's.
/// A Director also gets back anything that is lost later in the round (user, 2026-12-24): a mutation that gives something
/// the race already has, like night vision, takes it away when it ends.
/// </summary>
public sealed class InstituteRaceSystem : EntitySystem
{
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly LanguageSystem _languages = default!;
    [Dependency] private readonly SharedAccessSystem _access = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const string DirectorBody = "MobInstituteDirector";

    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);
    private TimeSpan _nextCheck;

    /// <summary>What makes a Director, from the Director and Augmented Human bodies. Never missing for long.</summary>
    public static readonly string[] DirectorParts =
    {
        "AugmentedHuman", "InstitutePadTraveler", "ExplosionResistance", "EyeProtection", "FlashImmunity", "NaniteRepair",
        "SyntheticStrength", "InstituteAugment", "GibModifier", "Access", "IgnoreStrengthRequirements", "LanguageKnowledge",
        "NightVision", "ThermalVision", "ShowHealthBars", "SeeStealth", "DrugResistance", "DirectorDisguise", "CanFiremanCarry",
        "TraumaRegeneration", "SyntheticSustenance", "InnateFireProtection", "SteadyCrawl", "CyberImplantControl", "DirectorKillSwitch",
        "DirectorChannel", "UniversalLanguageSpeaker",
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn, after: new[] { typeof(TraitSystem) });
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args) => KeepRace(args.Mob);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextCheck)
            return;
        _nextCheck = _timing.CurTime + CheckEvery;

        var directors = new List<EntityUid>();
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent>();
        while (query.MoveNext(out var uid, out var humanoid))
        {
            // Someone who only copied a Director's look has another body. A Director turned into another race stops counting.
            if (humanoid.Species.Id == DirectorRace.Species && MetaData(uid).EntityPrototype?.ID == DirectorBody && !TerminatingOrDeleted(uid))
                directors.Add(uid);
        }

        foreach (var director in directors)
            RestoreDirector(director);
    }

    /// <summary>Puts back whatever a Director's body is missing. What it still has is left alone.</summary>
    public void RestoreDirector(EntityUid uid)
    {
        if (MetaData(uid).EntityPrototype is not { } race)
            return;

        var missing = new ComponentRegistry();
        foreach (var part in DirectorParts)
        {
            if (race.Components.TryGetValue(part, out var entry) && !HasComp(uid, _factory.GetRegistration(part).Type))
                missing.Add(part, entry);
        }

        if (missing.Count > 0)
            EntityManager.AddComponents(uid, missing, false);

        if (missing.Count > 0 || !_languages.CanSpeak(uid, InstituteLanguageSystem.Technospeak) ||
            !_languages.CanUnderstand(uid, InstituteLanguageSystem.Technospeak))
            KeepRace(uid);
    }

    public bool IsInstituteRace(EntityUid uid)
        => HasComp<AugmentedHumanComponent>(uid) || HasComp<CourserSynthComponent>(uid) || HasComp<InstituteHumanComponent>(uid);

    public void KeepRace(EntityUid mob)
    {
        if (!IsInstituteRace(mob) || MetaData(mob).EntityPrototype is not { } race)
            return;

        // The better of the race's and the job's damage cut.
        if (race.TryGetComponent<InstituteAugmentComponent>(out var cut, _factory))
        {
            var had = HasComp<InstituteAugmentComponent>(mob);
            var augment = EnsureComp<InstituteAugmentComponent>(mob);
            augment.DamageMultiplier = had ? MathF.Min(augment.DamageMultiplier, cut.DamageMultiplier) : cut.DamageMultiplier;
        }

        if (race.TryGetComponent<GibModifierComponent>(out var skeleton, _factory) && skeleton.Ungibbable)
            EnsureComp<GibModifierComponent>(mob).Ungibbable = true;

        // Doors: the race's access as well as whatever the job put on the body.
        if (race.TryGetComponent<AccessComponent>(out var doors, _factory))
        {
            var access = EnsureComp<AccessComponent>(mob);
            var tags = new HashSet<Robust.Shared.Prototypes.ProtoId<Content.Shared.Access.AccessLevelPrototype>>(access.Tags);
            tags.UnionWith(doors.Tags);
            _access.TrySetTags(mob, tags, access);
        }

        // InstituteLanguageSystem adds the race's languages; this makes the body notice right away.
        _languages.UpdateEntityLanguages(mob);
    }
}
