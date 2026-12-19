using System.Linq;
using Content.Server._Misfits.WastelandMap;
using Content.Shared._ReclamationProject.Institute.Nanites;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Institute Human (the race human Institute jobs need: a weaker Augmented Human) and
/// Escaped Synth (a plain human copy with synth augment capacity, a wastelander job).
/// </summary>
[TestFixture]
public sealed class InstituteHumanAndEscapedSynthTest
{
    [Test]
    public async Task RacesAndJobs()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var prototypes = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var appearance = entities.System<SharedHumanoidAppearanceSystem>();
            var thresholds = entities.System<MobThresholdSystem>();
            var mapSystem = entities.System<WastelandMapSystem>();

            // Institute Human: whitelisted, unlocked by Intern, shows as Human, Institute, slow nanites, crit 125 / dead 225.
            var instituteHuman = prototypes.Index<SpeciesPrototype>("InstituteHuman");
            Assert.That(instituteHuman.WhitelistRequired, Is.True);
            Assert.That(instituteHuman.JobWhitelistUnlocks?.Select(j => j.Id),
                Is.EquivalentTo(new[] { "InstituteRoboticsIntern", "InstituteBiosciencesIntern", "InstituteAdvancedSystemsIntern" }));
            Assert.That(appearance.GetDisplaySpecies("InstituteHuman"), Is.EqualTo("Human"));
            var ih = entities.SpawnEntity("MobInstituteHuman", map.GridCoords);
            Assert.That(thresholds.TryGetThresholdForState(ih, MobState.Critical, out var crit) && crit == 125, "crit isn't 125");
            Assert.That(thresholds.TryGetThresholdForState(ih, MobState.Dead, out var dead) && dead == 225, "dead isn't 225");
            Assert.That(entities.GetComponent<NaniteRepairComponent>(ih).HealPerSecond, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(mapSystem.IsInstituteTracked(ih), "Institute Human isn't Institute");
            Assert.That(mapSystem.HasBuiltInTracker(ih), "Institute Human has no built-in tracker");

            // Escaped Synth: a plain human. No nanites, not Institute, no tracker, same health as a human.
            var escaped = prototypes.Index<SpeciesPrototype>("EscapedSynth");
            Assert.That(escaped.WhitelistRequired, Is.True);
            Assert.That(escaped.JobWhitelistUnlock?.Id, Is.EqualTo("EscapedSynth"));
            Assert.That(appearance.GetDisplaySpecies("EscapedSynth"), Is.EqualTo("Human"));
            var es = entities.SpawnEntity("MobEscapedSynth", map.GridCoords);
            var human = entities.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(entities.HasComponent<NaniteRepairComponent>(es), Is.False, "Escaped Synth has nanites");
            Assert.That(mapSystem.IsInstituteTracked(es), Is.False, "Escaped Synth counts as Institute");
            Assert.That(mapSystem.HasOverwatchTracker(es), Is.False, "Escaped Synth has a tracker");
            foreach (var state in new[] { MobState.Critical, MobState.Dead })
            {
                thresholds.TryGetThresholdForState(es, state, out var e);
                thresholds.TryGetThresholdForState(human, state, out var h);
                Assert.That(e, Is.EqualTo(h), $"Escaped Synth {state} threshold differs from a human");
            }

            // The Escaped Synth job is a wastelander job; the new Institute jobs are in the Institute department.
            Assert.That(prototypes.Index<DepartmentPrototype>("Wastelander").Roles, Does.Contain((ProtoId<JobPrototype>) "EscapedSynth"));
            // The Institute job list is split into sections; together they hold every Institute job.
            var institute = new[] { "Institute", "InstituteAdvancedSystems", "InstituteBiosciences", "InstituteRobotics", "InstituteSRB", "InstituteSecurityAndSynths" }
                .SelectMany(d => prototypes.Index<DepartmentPrototype>(d).Roles).ToList();
            foreach (var job in new[] { "InstituteSecretary", "InstituteAdjudicator", "InstituteX9",
                         "InstituteDivisionHead",
                         "InstituteRoboticsSeniorScientist", "InstituteBiosciencesScientist", "InstituteAdvancedSystemsIntern",
                         "InstituteSRBHandler", "InstituteLeadCourser" })
            {
                Assert.That(institute, Does.Contain((ProtoId<JobPrototype>) job), job);
                Assert.That(prototypes.Index<JobPrototype>(job).HideWithoutJobWhitelist, Is.False, $"{job} is hidden");
            }
        });
        await pair.CleanReturnAsync();
    }
}
