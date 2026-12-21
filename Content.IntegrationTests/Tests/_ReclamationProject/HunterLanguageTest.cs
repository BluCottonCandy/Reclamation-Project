using System.Linq;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server.Language;
using Content.Shared.Language.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class HunterLanguageTest
{
    [Test]
    public async Task VeyrathRequiresHunterKnowledge()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var languages = em.System<LanguageSystem>();
            var id = HunterLanguageSystem.Veyrath;
            var language = pair.Server.ResolveDependency<IPrototypeManager>().Index(id);
            var visitor = em.SpawnEntity("MobHuman", map.GridCoords);
            var hunter = em.SpawnEntity("MobCryptidHunterSpecies", map.GridCoords);
            var professional = em.SpawnEntity("MobHuman", map.GridCoords);
            var original = languages.GetLanguage(professional);
            em.EnsureComponent<CryptidHunterComponent>(professional);
            languages.UpdateEntityLanguages(professional);
            Assert.That(languages.GetLanguage(professional), Is.SameAs(original));
            Assert.That(languages.CanSpeak(visitor, id), Is.False);
            em.EnsureComponent<UniversalLanguageSpeakerComponent>(visitor);
            Assert.That(languages.CanUnderstand(visitor, id), Is.False);

            foreach (var body in new[] { hunter, professional })
            {
                languages.UpdateEntityLanguages(body);
                Assert.That(languages.GetSpokenLanguages(body).Count(x => x == id), Is.EqualTo(1));
                Assert.That(languages.CanUnderstand(body, id), Is.True);
                languages.SetLanguage(body, id);
                Assert.That(languages.GetLanguage(body), Is.SameAs(language));
                em.DeleteEntity(body);
            }

            const string phrase = "Draw your silver!";
            var cant = languages.ObfuscateSpeech(phrase, language);
            Assert.That(cant, Is.Not.EqualTo(phrase));
            Assert.That(cant, Is.EqualTo(languages.ObfuscateSpeech(phrase, language)));
            Assert.That(cant, Does.EndWith("!"));
            var initiate = em.SpawnEntity("MobHuman", map.GridCoords);
            var elixir = em.System<HunterElixirSystem>();
            elixir.Begin(initiate, false, 5);
            for (var pulse = 0; pulse < 10; pulse++)
            {
                Assert.That(languages.CanSpeak(initiate, id), Is.False);
                elixir.Update(2f);
            }
            Assert.That(languages.CanSpeak(initiate, id), Is.True);
            Assert.That(languages.CanUnderstand(initiate, id), Is.True);
            em.DeleteEntity(initiate);
            em.DeleteEntity(visitor);
        });
        await pair.CleanReturnAsync();
    }
}
