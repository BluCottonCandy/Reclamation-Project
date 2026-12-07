// #Reclamation Project - checks for the English TTS voice list (Tools/reclamation/tts-server).
using System.Linq;
using Content.Server._NC.TTS;
using Content.Shared._NC.TTS;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class TTSVoicesTest
{
    // Must match the models in Tools/reclamation/tts-server/download_voices.py.
    private static readonly string[] Models =
    {
        "en_GB-vctk-medium",
        "en_US-joe-medium",
        "en_US-john-medium",
        "en_US-norman-medium",
        "en_US-bryce-medium",
        "en_US-kristin-medium",
        "en_US-kathleen-medium",
    };

    [Test]
    public async Task VoicesAreValidAndEverySexHasOne()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var protos = server.ResolveDependency<IPrototypeManager>();
        var loc = server.ResolveDependency<ILocalizationManager>();

        await server.WaitAssertion(() =>
        {
            var voices = protos.EnumeratePrototypes<TTSVoicePrototype>().ToList();
            Assert.That(voices, Has.Count.GreaterThan(100));

            Assert.Multiple(() =>
            {
                foreach (var voice in voices)
                {
                    var model = voice.Speaker.Split('#')[0];
                    // custom-* models are added by hand with voice-maker/add_voice.py.
                    if (!model.StartsWith("custom-"))
                        Assert.That(Models, Does.Contain(model), $"{voice.ID} uses a model the voice server does not download");
                    Assert.That(loc.HasString(voice.Name), $"{voice.ID} has no name in the .ftl file");
                }

                Assert.That(protos.HasIndex<TTSVoicePrototype>(SharedHumanoidAppearanceSystem.DefaultVoice));
                foreach (var (sex, id) in SharedHumanoidAppearanceSystem.DefaultSexVoice)
                {
                    Assert.That(protos.HasIndex<TTSVoicePrototype>(id), $"default {sex} voice {id} is missing");
                    Assert.That(voices.Any(v => v.RoundStart && HumanoidCharacterProfile.CanHaveVoice(v, sex)), $"no voice for {sex}");
                }
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OldSavedVoiceFallsBackToAFixedEnglishVoice()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var em = server.ResolveDependency<IEntityManager>();
            var tts = em.System<TTSSystem>();
            var person = em.SpawnEntity("MobHuman", map.GridCoords);
            var sex = em.GetComponent<HumanoidAppearanceComponent>(person).Sex;

            // "Garithos" was the old Russian default voice; it no longer exists.
            Assert.That(tts.TryGetVoice(person, "Garithos", out var first));
            Assert.That(tts.TryGetVoice(person, "Garithos", out var second));
            Assert.That(first!.ID, Is.EqualTo(second!.ID), "the same character must always get the same voice");
            Assert.That(HumanoidCharacterProfile.CanHaveVoice(first, sex));

            // A real voice is used as-is.
            Assert.That(tts.TryGetVoice(person, "RecKathleen", out var kept));
            Assert.That(kept!.ID, Is.EqualTo("RecKathleen"));

            em.DeleteEntity(person);
        });

        await pair.CleanReturnAsync();
    }
}
