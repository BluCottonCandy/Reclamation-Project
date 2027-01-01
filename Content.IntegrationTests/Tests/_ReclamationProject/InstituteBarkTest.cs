// #Reclamation Project - the Institute's own voices, worn from the disguise window (user, 2026-12-28).

using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._NC.Speech.Synthesis;
using Content.Shared._NC.Speech.Synthesis.Components;
using Content.Shared.Humanoid;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// The Institute's own bark voices. They are not in character setup: they are put on from the Institute's disguise
/// window, so only someone carrying that disguise can wear one (user, 2026-12-28).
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

    /// <summary>Every Institute voice exists, is kept out of character setup, and its sounds are really on disk.</summary>
    [Test]
    public async Task InstituteVoicesAreOnlyForTheDisguise()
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
                    Assert.That(bark!.RoundStart, Is.False, $"{id} is still in character setup");
                    Assert.That(bark.Institute, $"{id} is not marked as one of the Institute's");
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

    /// <summary>The disguise window offers every Institute voice, and their own voice first.</summary>
    [Test]
    public async Task TheDisguiseOffersThem()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            var comp = em.EnsureComponent<DirectorDisguiseComponent>(director);
            var offered = em.System<DirectorDisguiseSystem>().Barks();

            Assert.Multiple(() =>
            {
                Assert.That(offered[0].Id, Is.Empty, "their own voice is not the first choice");
                foreach (var id in Voices)
                {
                    Assert.That(offered.Select(o => o.Id), Does.Contain(id), $"{id} is not offered in the disguise");
                }
            });

            // Put one on, then take it off again.
            var sys = em.System<DirectorDisguiseSystem>();
            var humanoid = em.GetComponent<HumanoidAppearanceComponent>(director);
            var own = humanoid.BarkVoice;
            sys.PutOnBark((director, comp), "BarksInstituteCourser");
            Assert.That(humanoid.BarkVoice, Is.EqualTo("BarksInstituteCourser"), "the voice did not go on");
            Assert.That(sys.WornBark((director, comp)), Is.EqualTo("BarksInstituteCourser"));

            // A voice the window never offered is refused.
            sys.PutOnBark((director, comp), "BarksUndertaleAlphys");
            Assert.That(humanoid.BarkVoice, Is.EqualTo("BarksInstituteCourser"), "a voice from outside the Institute went on");

            sys.PutOnBark((director, comp), string.Empty);
            Assert.That(humanoid.BarkVoice, Is.EqualTo(own), "their own voice did not come back");
            Assert.That(sys.WornBark((director, comp)), Is.Null);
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
