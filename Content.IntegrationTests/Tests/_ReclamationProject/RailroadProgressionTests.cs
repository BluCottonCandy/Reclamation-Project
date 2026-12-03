#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Linq;
using Content.Shared._NC.Sponsor;
using Content.Shared.CCVar;
using Content.Shared.Customization.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class RailroadProgressionTests
{
    [Test]
    public async Task RetiredJobTimersWorkWithoutDepartmentMembershipOnServerAndClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var config = pair.Server.ResolveDependency<IConfigurationManager>();
        var old = config.GetCVar(CCVars.GameRoleTimers);
        await pair.Server.WaitPost(() => config.SetCVar(CCVars.GameRoleTimers, true));
        await pair.RunTicksSync(15);
        try
        {
            void Check(IEntityManager em, IPrototypeManager prototypes, IConfigurationManager cfg, ISharedSponsorManager sponsor)
            {
                Assert.That(cfg.GetCVar(CCVars.GameRoleTimers), Is.True);
                var job = prototypes.Index<JobPrototype>("RailroadSafehouse1Worker");
                var requirement = new CharacterPlaytimeRequirement { Tracker = "NCRSoldier", Min = TimeSpan.FromHours(20) };
                var times = new Dictionary<string, TimeSpan>();
                var system = em.System<CharacterRequirementsSystem>();
                bool Eligible(out string? reason) => system.CheckRequirementValid(requirement, job,
                    HumanoidCharacterProfile.DefaultWithSpecies(), times, false, job, em,
                    prototypes, cfg, sponsor, out reason);
                Assert.That(Eligible(out var reason), Is.False);
                Assert.That(reason, Is.Not.Null.And.Not.Empty, "Locked timer still explains its requirement.");
                times["NCRSoldier"] = TimeSpan.FromHours(20);
                Assert.That(Eligible(out _), Is.True, "Historical playtime still satisfies the requirement.");
            }
            await pair.Server.WaitAssertion(() => Check(pair.Server.ResolveDependency<IEntityManager>(),
                pair.Server.ResolveDependency<IPrototypeManager>(), config, pair.Server.ResolveDependency<ISharedSponsorManager>()));
            await pair.Client.WaitAssertion(() => Check(pair.Client.ResolveDependency<IEntityManager>(),
                pair.Client.ResolveDependency<IPrototypeManager>(), pair.Client.ResolveDependency<IConfigurationManager>(),
                pair.Client.ResolveDependency<ISharedSponsorManager>()));
            await pair.Client.WaitAssertion(() =>
            {
                var ui = pair.Client.ResolveDependency<Robust.Client.UserInterface.IUserInterfaceManager>();
                var controller = ui.GetUIController<Content.Client.Lobby.LobbyUIController>();
                var openEditor = typeof(Content.Client.Lobby.LobbyUIController).GetMethod("EnsureGui",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                Assert.DoesNotThrow(() => openEditor.Invoke(controller, null),
                    "Opening character setup with timers enabled must not crash on retired-job loadouts.");
            });
        }
        finally
        {
            await pair.Server.WaitPost(() => config.SetCVar(CCVars.GameRoleTimers, old));
            await pair.RunTicksSync(15);
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EntryRolesAndLeadershipKeepTheirExistingRestrictionsAndMinutemenHaveDividers()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            foreach (var (id, whitelisted) in new[]
                     {
                         ("RailroadSafehouse1Intern", false), ("RailroadSafehouse2Intern", false),
                         ("RailroadAlphaLeader", true), ("RailroadInspector", true),
                     })
            {
                var job = prototypes.Index<JobPrototype>(id);
                Assert.That(job.Whitelisted, Is.EqualTo(whitelisted), id);
                Assert.That(job.HideWithoutJobWhitelist, Is.EqualTo(whitelisted), id);
                Assert.That(job.Requirements, Has.Count.EqualTo(1), id);
                var species = job.Requirements!.OfType<CharacterSpeciesRequirement>().Single();
                Assert.That(species.Species.Select(s => s.Id), Is.EquivalentTo(new[] { "Human", "Ghoul" }), id);
            }
            foreach (var id in prototypes.Index<DepartmentPrototype>("Minutemen").Roles)
                Assert.That(prototypes.Index(id).ShowBorderBelow, Is.True, id.Id);
            Assert.That(prototypes.Index<JobPrototype>("MinutemenGeneral").ShowBorder, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
