using Content.Client.UserInterface.ControlExtensions;
using System.Linq;
using Content.Client.Guidebook;
using Content.Client.Guidebook.Controls;
using Content.Client.Guidebook.Richtext;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Guidebook;

[TestFixture]
public sealed class CommonwealthGuideTest
{
    [Test]
    public async Task OpenFieldGuideAndBrowseChapters()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var prototypes = client.ResolveDependency<IPrototypeManager>();
            var parser = client.ResolveDependency<DocumentParsingManager>();
            var entries = prototypes.EnumeratePrototypes<GuideEntryPrototype>()
                .ToDictionary(x => x.ID, x => (GuideEntry)x);
            using var book = client.ResolveDependency<IUserInterfaceManager>().CreateWindow<GuidebookWindow>();
            book.UpdateGuides(entries, selected: "Nuclear14");
            Assert.That(entries["Nuclear14"].Children, Does.Contain("ReclamationAugments"));
            var visible = book.Tree.Items.Select(i => ((GuideEntry)i.Metadata!).Id).ToHashSet();
            Assert.That(visible, Does.Not.Contain("RangedWeapons"));
            Assert.That(visible, Does.Not.Contain("MeleeWeapons"));
            Assert.That(visible, Does.Not.Contain("ReclamationForgedArmor"));
            Assert.That(book.GetControlOfType<GuideTopic>().Count, Is.GreaterThan(10));
            foreach (var id in visible.Where(id => !entries[id].RuleEntry))
            {
                using var document = new Document();
                Assert.That(parser.TryAddMarkup(document, new ProtoId<GuideEntryPrototype>(id)), Is.True, id);
                if (id is "N14Cooking" or "N14Bartending" or "ReclamationStillmindMedicine")
                {
                    var recipes = document.GetControlOfType<GuideChem>();
                    Assert.That(recipes, Is.Not.Empty, id);
                    var term = id == "N14Cooking" ? "waffles" : id == "N14Bartending" ? "agave" : "Neurostatic";
                    Assert.That(recipes.Any(c => c.CheckMatchesSearch(term)), Is.True, id);
                }

                if (id == "ReclamationMedicineCombat")
                {
                    var cards = document.GetControlOfType<GuideChem>();
                    Assert.That(cards, Is.Not.Empty);
                    var jet = cards.First(c => c.CheckMatchesSearch("Jet"));
                    Assert.That(jet.CheckMatchesSearch("ammonia"), Is.True);
                    jet.SetHiddenState(true, "nonexistent ingredient");
                    Assert.That(jet.Visible, Is.False);
                    jet.SetHiddenState(true, "");
                    Assert.That(jet.Visible, Is.True);
                }
                book.HandleClick(id);
                Assert.That(book.LastEntry.Id, Is.EqualTo(id));
            }
        });
        await pair.CleanReturnAsync();
    }
}
