using System.Linq;
using Content.Server._ReclamationProject.Institute;
using Content.Server.Language;
using Content.Shared.Language;
using Content.Shared.Roles;
using Content.Shared.Language.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class InstituteLanguageTest
{
    [Test]
    public async Task TechnospeakRequiresKnowledgeAndLeavesCommonAvailable()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var jobs = em.System<InstituteLanguageSystem>();
            var languages = em.System<LanguageSystem>();
            var id = InstituteLanguageSystem.Technospeak;
            var language = prototypes.Index(id);
            Assert.That(language.Name, Is.EqualTo("Institute Technospeak"));
            Assert.That(language.SpeechOverride.AllowRadio, Is.True);

            var roles = prototypes.Index<DepartmentPrototype>("Institute").Roles;
            Assert.That(roles, Is.Not.Empty);
            foreach (var role in roles)
            {
                var member = em.SpawnEntity("MobHuman", map.GridCoords);
                var original = languages.GetLanguage(member);
                jobs.GrantJobLanguage(member, role.Id);
                jobs.GrantJobLanguage(member, role.Id);
                Assert.That(languages.GetLanguage(member), Is.SameAs(original));
                Assert.That(languages.GetSpokenLanguages(member).Count(x => x == id), Is.EqualTo(1));
                Assert.That(languages.CanUnderstand(member, id), Is.True);
                KnowsMorse(member, role.Id is "InstituteDirector" or "InstituteDivisionHead");
                languages.SetLanguage(member, id);
                Assert.That(languages.GetLanguage(member), Is.SameAs(language));
                em.DeleteEntity(member);
            }

            var courser = em.SpawnEntity("MobCourser", map.GridCoords);
            Assert.That(languages.CanSpeak(courser, id), Is.True);
            Assert.That(languages.CanUnderstand(courser, id), Is.True);
            // Only the Director and Division Heads speak Universal (user, 2026-12-29).
            KnowsMorse(courser, false);
            KnowsMorse(em.SpawnEntity("MobGen3Synth", map.GridCoords), false);
            KnowsMorse(em.SpawnEntity("MobAugmentedHuman", map.GridCoords), false);
            KnowsMorse(em.SpawnEntity("MobInstituteDirector", map.GridCoords), true);
            var initial = languages.GetLanguage(courser);
            jobs.GrantJobLanguage(courser, "Triggerman");
            languages.UpdateEntityLanguages(courser);
            Assert.That(languages.GetLanguage(courser), Is.SameAs(initial));
            Assert.That(languages.CanUnderstand(courser, id), Is.True);
            languages.SetLanguage(courser, id);
            Assert.That(languages.GetLanguage(courser), Is.SameAs(language));
            jobs.GrantJobLanguage(courser, "InstituteCourser");
            Assert.That(languages.GetSpokenLanguages(courser).Count(x => x == id), Is.EqualTo(1));
            Assert.That(languages.GetUnderstoodLanguages(courser).Count(x => x == id), Is.EqualTo(1));
            em.DeleteEntity(courser);

            var visitor = em.SpawnEntity("MobHuman", map.GridCoords);
            jobs.GrantJobLanguage(visitor, "Triggerman");
            Assert.That(languages.CanSpeak(visitor, id), Is.False);
            Assert.That(languages.CanUnderstand(visitor, id), Is.False);
            em.EnsureComponent<UniversalLanguageSpeakerComponent>(visitor);
            Assert.That(languages.CanUnderstand(visitor, id), Is.False);
            Assert.That(languages.CanUnderstand(visitor, "Latin"), Is.True);
            Assert.That(languages.CanUnderstand(visitor, "OperatorMorse"), Is.False, "Morse code stays a secret");
            Assert.That(languages.CanSpeak(visitor, "OperatorMorse"), Is.False);
            languages.AddLanguage(visitor, id, addSpoken: false);
            Assert.That(languages.CanUnderstand(visitor, id), Is.True);
            Assert.That(languages.CanSpeak(visitor, id), Is.False);

            const string message = "Meet Ada at lab 42!";
            var jargon = languages.ObfuscateSpeech(message, language);
            var words = ((SyllableObfuscation) language.Obfuscation).Replacement;
            Assert.That(jargon, Is.EqualTo(languages.ObfuscateSpeech(message, language)));
            Assert.That(jargon, Does.EndWith("!"));
            var terms = jargon.TrimEnd('!').Split(' ');
            Assert.That(terms, Has.Length.EqualTo(5));
            Assert.That(terms.All(words.Contains), Is.True);
            TestContext.Out.WriteLine(jargon);
            em.DeleteEntity(visitor);

            // Operators still have theirs.
            var tracker = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<Content.Shared._ReclamationProject.Operators.OperatorTrackerComponent>(tracker);
            Assert.That(languages.CanSpeak(tracker, "OperatorMorse") && languages.CanUnderstand(tracker, "OperatorMorse"));

            void KnowsMorse(EntityUid uid, bool universal)
            {
                Assert.That(languages.CanSpeak(uid, "OperatorMorse") && languages.CanUnderstand(uid, "OperatorMorse"), $"{em.ToPrettyString(uid)}: Morse");
                Assert.That(em.HasComponent<UniversalLanguageSpeakerComponent>(uid), Is.EqualTo(universal), $"{em.ToPrettyString(uid)}: Universal");
                Assert.That(languages.CanSpeak(uid, "Universal"), Is.EqualTo(universal), $"{em.ToPrettyString(uid)}: speaks Universal");
                if (!universal)
                    return;
                foreach (var other in prototypes.EnumeratePrototypes<LanguagePrototype>().Where(l => l.ID != "Veyrath"))
                    Assert.That(languages.CanUnderstand(uid, other.ID), $"{em.ToPrettyString(uid)} doesn't understand {other.ID}");
            }
        });
        await pair.CleanReturnAsync();
    }
}
