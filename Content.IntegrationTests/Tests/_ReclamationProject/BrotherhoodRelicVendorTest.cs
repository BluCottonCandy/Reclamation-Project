using System.Collections.Generic;
using System.Linq;
using Content.Client._NC.Trade;
using Content.Client._NC.Trade.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Shared._NC.Trade;
using Content.Shared.Hands.Components;
using Content.Shared.Inventory;
using Content.Shared.Lock;
using Content.Shared.Stacks;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

public sealed class BrotherhoodRelicVendorTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task SellTabPaysForTheSelectedSpecimen()
    {
        await SpawnTarget("ReclamationSupplyBrotherhoodVendor");
        EntityUid live = default, contained = default, carrier = default, caps = default;
        await Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => SEntMan.SpawnEntity(id, SEntMan.GetCoordinates(PlayerCoords));
            var inv = Server.System<InventorySystem>();
            Assert.That(inv.TryEquip(SPlayer, Spawn("N14IDBrotherhoodOfSteelHolotagScribe"), "id", force: true));
            Assert.That(inv.TryEquip(SPlayer, Spawn("BoSScribeGroundingGloves"), "gloves", force: true));
            caps = Spawn("N14CurrencyCap");
            Assert.That(inv.TryEquip(SPlayer, caps, "pocket1", force: true));
            live = Spawn("BoSSuspiciousMachine");
            contained = Spawn("BoSSuspiciousMachine");
            carrier = Spawn("BoSScribeRelicCase");
            // InteractionTest removes the second hand. This shopper needs both to choose between relics.
            HandSys.AddHand(SPlayer, "second hand", HandLocation.Right);
            Assert.That(HandSys.TryPickupAnyHand(SPlayer, live));
            Assert.That(HandSys.TryPickupAnyHand(SPlayer, carrier));
            var art = SEntMan.GetComponent<ArtifactComponent>(contained);
            var artifacts = Server.System<ArtifactSystem>();
            artifacts.AdjustConsumedPoints(contained, (int) artifacts.GetLifetimeResearchPointValue(contained, art), art);
            Server.System<ScribeRelicSystem>().Contain(contained, art, SEntMan.GetComponent<ScribeRelicComponent>(contained));
            Assert.That(Server.System<LockSystem>().TryUnlock(carrier, SPlayer));
            Assert.That(Server.System<SharedStorageSystem>().Insert(carrier, contained, out _));
            Assert.That(Server.System<LockSystem>().TryLock(carrier, SPlayer));
        });
        await Activate();
        await RunTicks(12);
        Assert.That(IsUiOpen(StoreUiKey.Key));

        static IEnumerable<Control> Tree(Control root)
        {
            yield return root;
            foreach (var child in root.Children)
            foreach (var desc in Tree(child))
                yield return desc;
        }

        NcListingPriceButtonControl[] Offers()
        {
            var window = GetWindow<NcStoreMenu>();
            Tree(window).OfType<TabContainer>().First().CurrentTab = 1;
            var sell = Tree(window).OfType<NcStoreListingsView>().Single(view => view.Name == "SellView");
            Tree(sell).OfType<NcCategoryBar>().Single().SetSelected("Artifacts");
            return Tree(sell).OfType<NcListingPriceButtonControl>().Where(button => !button.Disabled).ToArray();
        }

        string Price(NcListingPriceButtonControl button) => Tree(button).OfType<Label>().Single(label => label.Name == "PriceLabel").Text!;
        await Client.WaitAssertion(() => Assert.That(Offers().Select(Price), Is.EquivalentTo(new[] { "25" })));
        await Server.WaitAssertion(() => Assert.That(Server.System<LockSystem>().TryUnlock(carrier, SPlayer)));
        await RunTicks(100);
        NcListingPriceButtonControl selected = null!;
        await Client.WaitAssertion(() =>
        {
            var offers = Offers();
            Assert.That(offers.Select(Price), Is.EquivalentTo(new[] { "25", "250" }));
            selected = offers.Single(button => Price(button) == "250");
        });
        await ClickControl(selected);
        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(contained), Is.False);
            Assert.That(SEntMan.EntityExists(live));
            Assert.That(HandSys.IsHolding(SPlayer, carrier));
            Assert.That(SEntMan.GetComponent<StackComponent>(caps).Count, Is.EqualTo(251));
        });
        await Client.WaitAssertion(() => Assert.That(Offers().Select(Price), Is.EquivalentTo(new[] { "25" })));
    }
}
