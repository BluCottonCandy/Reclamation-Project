using Content.Server.Language;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Gen 3 Synths, Coursers and Augmented Humans speak and understand every wasteland language.
/// </summary>
[TestFixture]
public sealed class InstituteLanguagesTest
{
    private static readonly string[] Languages =
        { "English", "Tribal", "N14BrotherBeep", "Sign", "Chinese", "Spanish", "Arcane", "Latin" };

    [TestCase("MobGen3Synth")]
    [TestCase("MobCourser")]
    [TestCase("MobAugmentedHuman")]
    [TestCase("MobInstituteDirector")]
    [TestCase("MobInstituteHuman")]
    public async Task InstituteBodiesKnowEveryLanguage(string mob)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var body = em.SpawnEntity(mob, map.GridCoords);
            var language = em.System<LanguageSystem>();
            foreach (var lang in Languages)
            {
                Assert.That(language.CanUnderstand(body, lang), $"{mob} can't understand {lang}");
                Assert.That(language.CanSpeak(body, lang), $"{mob} can't speak {lang}");
            }
        });

        await pair.CleanReturnAsync();
    }
}
