#nullable enable

using Content.IntegrationTests.Pair;
using Content.Server.Database;
using Content.Server.GameTicking.Events;
using Content.Server.Maps;
using Content.Server.Players.JobWhitelist;
using Content.Server.Station.Components;
using Content.Server.Station.Events;
using Content.Shared._NC.Sponsor;
using Content.Shared.CCVar;
using Content.Shared.Customization.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class InstituteJobAccessTest
{
    private static readonly (string Job, int Slots, string Species)[] Jobs =
    [
        ("InstituteDirector", 1, "Director"), // #Reclamation Project - the Director race only (user, 2026-12-21)
        ("InstituteSecretary", 2, "InstituteHuman"),
        ("InstituteAdjudicator", 1, "InstituteHuman"),
        ("InstituteX9", 2, "Courser"),
        ("InstituteDivisionHead", 4, "InstituteHuman"),
        ("InstituteRoboticsSeniorScientist", 2, "InstituteHuman"),
        ("InstituteRoboticsScientist", 2, "InstituteHuman"),
        ("InstituteRoboticsIntern", 2, "InstituteHuman"),
        ("InstituteBiosciencesSeniorScientist", 2, "InstituteHuman"),
        ("InstituteBiosciencesScientist", 2, "InstituteHuman"),
        ("InstituteBiosciencesIntern", 2, "InstituteHuman"),
        ("InstituteAdvancedSystemsSeniorScientist", 2, "InstituteHuman"),
        ("InstituteAdvancedSystemsScientist", 2, "InstituteHuman"),
        ("InstituteAdvancedSystemsIntern", 2, "InstituteHuman"),
        ("InstituteSRBHandler", 6, "InstituteHuman"),
        ("InstituteLeadCourser", 2, "Courser"),
        ("InstituteCourser", 2, "Courser"),
        ("InstituteSecurity", 6, "InstituteHuman"),
        ("InstituteSynth", 6, "Gen3Synth"),
    ];

    [Test]
    public async Task InstituteSlotsAreVisibleAndAcceptEligibleCharactersAtZeroHours()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var prototypes = server.ResolveDependency<IPrototypeManager>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var sponsors = server.ResolveDependency<ISharedSponsorManager>();

        await server.WaitAssertion(() =>
        {
            var oldTimers = config.GetCVar(CCVars.GameRoleTimers);
            config.SetCVar(CCVars.GameRoleTimers, true);
            try
            {
                foreach (var (id, _, species) in Jobs)
                {
                    var job = prototypes.Index<JobPrototype>(id);
                    Assert.That(job.SetPreference && job.Whitelisted && job.AlwaysUseSpawner, Is.True, id);
                    Assert.That(job.HideWithoutJobWhitelist || job.HideWithoutWhitelist, Is.False, id);
                    Assert.That(job.Requirements, Has.All.TypeOf<CharacterSpeciesRequirement>(), id);
                    bool Eligible(string race) => entities.System<CharacterRequirementsSystem>().CheckRequirementsValid(
                        job.Requirements!, job, HumanoidCharacterProfile.DefaultWithSpecies(race), new(), true,
                        job, entities, prototypes, config, sponsors, out _, jobWhitelisted: true);
                    Assert.That(Eligible(species), Is.True, id);
                    // #Reclamation Project - normal humans, ghouls and escaped synths can't join the Institute
                    Assert.That(Eligible("Human"), Is.False, id);
                    Assert.That(Eligible("Ghoul"), Is.False, id);
                    Assert.That(Eligible("EscapedSynth"), Is.False, id);
                    if (species == "InstituteHuman")
                    {
                        Assert.That(Eligible("AugmentedHuman"), Is.True, id);
                        Assert.That(Eligible("Director"), Is.True, id);
                    }
                    if (species == "Director")
                    {
                        Assert.That(Eligible("InstituteHuman"), Is.False, id);
                        Assert.That(Eligible("AugmentedHuman"), Is.False, id);
                    }
                }

                // #Reclamation Project - the Director race takes ANY job, but no job other than the Director's names
                // it in its race list (user, 2026-12-21).
                foreach (var job in prototypes.EnumeratePrototypes<JobPrototype>())
                {
                    var speciesReqs = job.Requirements?.OfType<CharacterSpeciesRequirement>().ToList() ?? new();
                    if (job.ID != "InstituteDirector")
                        Assert.That(speciesReqs.Any(r => r.Species.Any(sp => sp.Id == "Director")), Is.False, $"{job.ID} lists the Director race");
                    if (speciesReqs.Count == 0 || speciesReqs.Any(r => r.Inverted))
                        continue;
                    Assert.That(entities.System<CharacterRequirementsSystem>().CheckRequirementsValid(
                        speciesReqs.Cast<CharacterRequirement>().ToList(), job, HumanoidCharacterProfile.DefaultWithSpecies("Director"), new(), true,
                        job, entities, prototypes, config, sponsors, out _, jobWhitelisted: true), $"the Director race can't take {job.ID}");
                }

                foreach (var mapId in new[] { "CommonWealth", "ReclamationWendover", "Wendover", "ReclamationMercerIsland" })
                {
                    var station = prototypes.Index<GameMapPrototype>(mapId).Stations.Values.Single();
                    var slots = station.StationComponentOverrides.Values.Select(c => c.Component)
                        .OfType<StationJobsComponent>().Single().SetupAvailableJobs;
                    foreach (var (id, count, _) in Jobs)
                        Assert.That(slots[id], Is.EqualTo(new int?[] { count, count }), $"{mapId}: {id}");
                    Assert.That(slots.ContainsKey("AugmentedHuman"), Is.False, mapId);
                }
            }
            finally
            {
                config.SetCVar(CCVars.GameRoleTimers, oldTimers);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RoundStartAndLateJoinRequireApprovalForTheSpecificJob()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var users = server.ResolveDependency<UserDbDataManager>();
        var whitelists = server.ResolveDependency<JobWhitelistManager>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var events = server.ResolveDependency<IEntityManager>().EventBus;
        await PoolManager.WaitUntil(server, () => users.IsLoadComplete(session));

        void Check(string? approved)
        {
            var candidates = new StationJobsGetCandidatesEvent(session.UserId,
                Jobs.Select(j => new ProtoId<JobPrototype>(j.Job)).ToList());
            events.RaiseEvent(EventSource.Local, ref candidates);
            foreach (var (id, _, _) in Jobs)
            {
                Assert.That(candidates.Jobs.Contains(id), Is.EqualTo(id == approved), $"Round start: {id}");
                var lateJoin = new IsJobAllowedEvent(session, id);
                events.RaiseEvent(EventSource.Local, ref lateJoin);
                Assert.That(!lateJoin.Cancelled, Is.EqualTo(id == approved), $"Late join: {id}");
            }
        }

        await server.WaitAssertion(() =>
        {
            const string approved = "InstituteScientist";
            var oldWhitelist = config.GetCVar(CCVars.GameRoleWhitelist);
            var oldTimers = config.GetCVar(CCVars.GameRoleTimers);
            try
            {
                config.SetCVar(CCVars.GameRoleWhitelist, true);
                // Isolate job approval from the connected test character's species.
                config.SetCVar(CCVars.GameRoleTimers, false);
                Check(null);
                whitelists.AddWhitelist(session.UserId, approved);
                Check(approved);
            }
            finally
            {
                whitelists.RemoveWhitelist(session.UserId, approved);
                config.SetCVar(CCVars.GameRoleWhitelist, oldWhitelist);
                config.SetCVar(CCVars.GameRoleTimers, oldTimers);
            }
        });
        await pair.CleanReturnAsync();
    }
}
