// #Reclamation Project - Institute races in every job tests.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Institute;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.GameTicking;
using Content.Server.Jobs;
using Content.Server.Language;
using Content.Server.Radio.Components;
using Content.Shared._Misfits.Traits;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Augment;
using Content.Shared.Access.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Store.Components;
using Robust.Server.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>Institute races keep their languages, augments and powers in every job (user, 2026-12-23).</summary>
[TestFixture]
public sealed class InstituteRaceEveryJobTest
{
    private static readonly string[] Languages =
        { "English", "Tribal", "N14BrotherBeep", "Sign", "Chinese", "Spanish", "Arcane", "Latin" };

    [TestCase("MobInstituteDirector", true)]
    [TestCase("MobAugmentedHuman", true)]
    [TestCase("MobCourser", true)]
    [TestCase("MobGen3Synth", true)]
    [TestCase("MobInstituteHuman", false)]
    public async Task EveryJobKeepsTheRace(string mob, bool technospeak)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var languages = em.System<LanguageSystem>();
            var races = em.System<InstituteRaceSystem>();
            var fresh = em.SpawnEntity(mob, map.GridCoords);
            var cut = em.TryGetComponent<InstituteAugmentComponent>(fresh, out var a) ? a.DamageMultiplier : 1f;
            var skeleton = em.TryGetComponent<GibModifierComponent>(fresh, out var g) && g.Ungibbable;
            var doors = em.TryGetComponent<AccessComponent>(fresh, out var acc) ? acc.Tags.ToArray() : [];
            // What each body is made of. A job may add to it, never take away. Factions are the job's business.
            var parts = protos.Index<EntityPrototype>(mob).Components.Keys.Where(k => k != "NpcFactionMember").ToArray();
            em.DeleteEntity(fresh);

            var problems = new List<string>();
            var jobs = 0;
            foreach (var job in protos.EnumeratePrototypes<JobPrototype>())
            {
                var specials = job.Special.Where(s => s is AddComponentSpecial or AddTraitSpecial).ToArray();
                if (specials.Length == 0)
                    continue;
                jobs++;
                var body = em.SpawnEntity(mob, map.GridCoords);
                foreach (var special in specials)
                    special.AfterEquip(body);
                races.KeepRace(body);

                var wanted = technospeak ? Languages.Append("InstituteTechnospeak").Append("OperatorMorse") : Languages;
                // Only the Director race has Universal in every job (user, 2026-12-29).
                if (mob == "MobInstituteDirector")
                    wanted = wanted.Append("Universal");
                problems.AddRange(wanted.Where(l => !languages.CanSpeak(body, l) || !languages.CanUnderstand(body, l)).Select(l => $"{job.ID}: {l}"));
                if (cut < 1f && (!em.TryGetComponent<InstituteAugmentComponent>(body, out var aug) || aug.DamageMultiplier > cut))
                    problems.Add($"{job.ID}: damage cut");
                if (skeleton && !(em.TryGetComponent<GibModifierComponent>(body, out var gib) && gib.Ungibbable))
                    problems.Add($"{job.ID}: skeleton");
                if (doors.Length > 0 && !(em.TryGetComponent<AccessComponent>(body, out var access) && access.Tags.IsSupersetOf(doors)))
                    problems.Add($"{job.ID}: doors");
                if (mob == "MobInstituteDirector")
                {
                    // 6 arm augments and 18 points come with the race, in any job, with no Body Expander.
                    var cyber = em.System<CyberwareSystem>();
                    for (var i = 0; i < 6; i++)
                        em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>().AddImplant(body, "RPAugToolArmSurgery");
                    var arms = cyber.GetAugments(body).Count(x => x.Comp.Slot == CyberSlot.Arm && x.Comp.Active);
                    var state = em.GetComponent<CyberBodyComponent>(body);
                    // A 6th fits and a 7th doesn't.
                    var extra = em.SpawnEntity("RPAugToolArmSurgery", map.GridCoords);
                    var augment = em.GetComponent<CyberAugmentComponent>(extra);
                    var seventh = cyber.CanFit(body, extra, augment, out _);
                    em.DeleteEntity(cyber.GetAugments(body).First().Uid);
                    var sixth = cyber.CanFit(body, extra, augment, out _);
                    em.DeleteEntity(extra);
                    if (arms != 6 || seventh || !sixth || state.Overloaded || state.BaseCapacity != 18)
                        problems.Add($"{job.ID}: {arms} working arm augments, 6th fits {sixth}, 7th fits {seventh}, {state.BaseCapacity} points, overloaded {state.Overloaded}");
                }
                foreach (var part in parts)
                {
                    if (em.ComponentFactory.TryGetRegistration(part, out var reg) && !em.HasComponent(body, reg.Type) &&
                        part != "Hunger") // Augmented Humans and Directors lose Hunger on purpose
                        problems.Add($"{job.ID}: {part}");
                }
                em.DeleteEntity(body);
            }

            Assert.That(jobs, Is.GreaterThan(200), "didn't try the jobs");
            Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(40)));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Whatever strips a Director's buffs or languages during a round, they come back by themselves (user, 2026-12-24).</summary>
    [Test]
    public async Task DirectorsGetLostBuffsBack()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var languages = em.System<LanguageSystem>();
        EntityUid director = default, human = default;
        await server.WaitAssertion(() =>
        {
            var race = server.ResolveDependency<IPrototypeManager>().Index<EntityPrototype>("MobInstituteDirector");
            Assert.That(InstituteRaceSystem.DirectorParts.Where(p => !race.Components.ContainsKey(p)), Is.Empty, "not on the Director's body");
            director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            human = em.SpawnEntity("MobHuman", map.GridCoords);

            foreach (var part in InstituteRaceSystem.DirectorParts)
                em.RemoveComponent(director, em.ComponentFactory.GetRegistration(part).Type);
            languages.UpdateEntityLanguages(director);
            Assert.That(languages.CanSpeak(director, "InstituteTechnospeak"), Is.False);
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            foreach (var part in InstituteRaceSystem.DirectorParts)
                Assert.That(em.HasComponent(director, em.ComponentFactory.GetRegistration(part).Type), $"{part} didn't come back");
            foreach (var language in Languages.Append("InstituteTechnospeak").Append("OperatorMorse").Append("Universal"))
                Assert.That(languages.CanSpeak(director, language) && languages.CanUnderstand(director, language), language);
            Assert.That(em.GetComponent<InstituteAugmentComponent>(director).DamageMultiplier, Is.EqualTo(0.85f).Within(0.001f));
            var actions = em.System<Content.Shared.Actions.SharedActionsSystem>().GetActions(director)
                .Select(a => em.GetComponent<MetaDataComponent>(a.Id).EntityPrototype?.ID).ToList();
            foreach (var button in new[] { "ActionDirectorDisguise", "ActionDirectorKillSwitch", "RPActionImplantControl" })
                Assert.That(actions.Count(a => a == button), Is.EqualTo(1), $"{button} buttons");

            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Institute.Director.SeeStealthComponent>(human), Is.False);

            // One language taken away.
            languages.RemoveLanguage(director, "InstituteTechnospeak");
        });
        await pair.RunSeconds(3);
        await server.WaitAssertion(() => Assert.That(languages.CanSpeak(director, "InstituteTechnospeak"), "Technospeak didn't come back"));
        await pair.CleanReturnAsync();
    }

    /// <summary>The Director race has what the Director job gives, before any job is applied.</summary>
    [Test]
    public async Task DirectorRaceHasWhatTheJobGives()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();
        await server.WaitAssertion(() =>
        {
            var body = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            var job = protos.Index<JobPrototype>("InstituteDirector");
            foreach (var name in job.Special.OfType<AddComponentSpecial>().SelectMany(s => s.Components.Keys))
                Assert.That(em.HasComponent(body, em.ComponentFactory.GetRegistration(name).Type), $"the race lacks {name}");
            Assert.That(em.GetComponent<InstituteAugmentComponent>(body).DamageMultiplier, Is.EqualTo(0.85f).Within(0.001f));
            Assert.That(em.GetComponent<AccessComponent>(body).Tags, Is.SupersetOf(job.Access), "missing some of the job's doors");
            Assert.That(em.GetComponent<CyberImplantControlComponent>(body).ActionEntity, Is.Not.Null, "no Implant Control button");

            // The Director job on top doesn't double the button.
            foreach (var special in job.Special.OfType<AddComponentSpecial>())
                special.AfterEquip(body);
            var buttons = em.System<Content.Shared.Actions.SharedActionsSystem>().GetActions(body)
                .Count(x => em.GetComponent<MetaDataComponent>(x.Id).EntityPrototype?.ID == "RPActionImplantControl");
            Assert.That(buttons, Is.EqualTo(1), "Implant Control buttons");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Joining as a Wastelander: Director rank, points, radio and gear. Augmented Humans get the uplink too.</summary>
    [TestCase("Director", 120, true)]
    [TestCase("AugmentedHuman", 0, false)]
    [TestCase("Human", -1, false)]
    public async Task JoiningInAnotherJob(string race, int points, bool director)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var player = server.ResolveDependency<IPlayerManager>().Sessions.Single();
            var minds = em.System<SharedMindSystem>();
            var profile = HumanoidCharacterProfile.DefaultWithSpecies(race);
            var body = em.System<Content.Server.Station.Systems.StationSpawningSystem>()
                .SpawnPlayerMob(map.GridCoords, new Content.Shared.Roles.Jobs.JobComponent { Prototype = "Wastelander" }, profile, null);
            var mind = minds.CreateMind(player.UserId, "Test");
            minds.TransferTo(mind, body);
            em.EventBus.RaiseEvent(EventSource.Local, new PlayerSpawnCompleteEvent(body, player, "Wastelander", false, 1, EntityUid.Invalid, profile));

            var uplinks = em.System<InstituteUplinkSystem>();
            if (points < 0)
            {
                Assert.That(uplinks.FindImplant(body), Is.Null, "a normal human got an uplink");
                Assert.That(em.System<LanguageSystem>().CanUnderstand(body, "InstituteTechnospeak"), Is.False);
                return;
            }

            var implant = uplinks.FindImplant(body);
            Assert.That(implant, Is.Not.Null, "no uplink");
            Assert.That(em.GetComponent<StoreComponent>(implant!.Value).Balance.Values.Sum(v => v.Int()), Is.EqualTo(points), "starting points");
            Assert.That(em.TryGetComponent<IntrinsicRadioTransmitterComponent>(body, out var radio) && radio.Channels.Contains("InstituteRadio"), "no Institute radio");
            Assert.That(em.GetComponent<InstituteMemberComponent>(mind).Job.Id, Is.EqualTo(director ? "InstituteDirector" : "Wastelander"), "network rank");
            Assert.That(em.System<LanguageSystem>().CanSpeak(body, "InstituteTechnospeak"), "no Technospeak");
        });
        await pair.CleanReturnAsync();
    }
}
