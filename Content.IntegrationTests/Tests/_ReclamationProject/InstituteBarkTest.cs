// #Reclamation Project - Institute voices in character setup (user, 2026-12-27).

using System.Collections.Generic;
using Content.Shared._NC.Speech.Synthesis;
using Content.Shared._NC.Speech.Synthesis.Components;
using Content.Shared.Humanoid;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// The Institute's own bark voices. Anyone can pick one, the Director included: barks have never been locked to a
/// species, so this only checks the voices are really there and that the Director can wear one.
/// </summary>
[TestFixture]
public sealed class InstituteBarkTest
{
    private static readonly string[] Voices =
    {
        "BarksInstituteDirector",
        "BarksInstituteCourser",
        "BarksInstituteSynth",
        "BarksInstituteStaff",
        "BarksInstituteOverwatch",
    };

    /// <summary>Every Institute voice exists, can be picked at round start, and its sounds are really on disk.</summary>
    [Test]
    public async Task InstituteVoicesArePickable()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var files = pair.Server.ResolveDependency<IResourceManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var id in Voices)
            {
                Assert.That(protos.TryIndex<BarkPrototype>(id, out var bark), $"{id} is missing");
                Assert.Multiple(() =>
                {
                    Assert.That(bark!.RoundStart, $"{id} cannot be picked in character setup");
                    Assert.That(bark.Name, Is.Not.Empty, $"{id} has no name to show");
                    Assert.That(bark.SoundFiles, Has.Count.GreaterThan(1), $"{id} needs more than one blip");
                });

                foreach (var file in bark.SoundFiles)
                {
                    Assert.That(files.ContentFileExists(new ResPath(file)), $"{id} points at a missing file: {file}");
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A Director can wear an Institute voice, like anyone else.</summary>
    [Test]
    public async Task TheDirectorCanTakeOne()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            Assert.That(em.HasComponent<SpeechSynthesisComponent>(director),
                "the Director has a voice to set at all");

            var humanoid = em.GetComponent<HumanoidAppearanceComponent>(director);
            em.System<SharedHumanoidAppearanceSystem>().SetBarkVoice(director, "BarksInstituteDirector", humanoid);
            Assert.That(em.GetComponent<SpeechSynthesisComponent>(director).VoicePrototypeId?.Id,
                Is.EqualTo("BarksInstituteDirector"), "the Director keeps the voice it was given");
        });
        await pair.CleanReturnAsync();
    }
}
