using System.Linq;
using Content.Shared._Misfits.Currency.Components;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.Institute.Relay;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Body.Components;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.HeightAdjust;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - Institute store control and the Director's extras (user, 2026-12-22).</summary>
[TestFixture]
public sealed class InstituteStoreControlTest
{
    private static (EntityUid Body, EntityUid Mind, EntityUid Implant) Staff(IEntityManager em, string mob, string job, EntityCoordinates at)
    {
        var body = em.SpawnEntity(mob, at);
        var implant = em.System<InstituteUplinkSystem>().GiveUplink(body, 100)!.Value;
        var minds = em.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind, body);
        em.EnsureComponent<InstituteMemberComponent>(mind).Job = job;
        return (body, mind, implant);
    }

    [Test]
    public async Task LockedItemsNeedOneApprovalPerPurchase()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            const string item = "InstituteUplinkAcidifier";
            var uplink = em.System<InstituteUplinkSystem>();
            var staff = Staff(em, "MobInstituteHuman", "InstituteScientist", map.GridCoords);
            var director = Staff(em, "MobInstituteDirector", InstituteUplinkSystem.Director, map.GridCoords);
            var listing = em.GetComponent<StoreComponent>(staff.Implant).FullListingsCatalog.First(l => l.ID == item);

            bool Try((EntityUid Body, EntityUid Mind, EntityUid Implant) who)
            {
                var ev = new StoreBuyAttemptEvent(who.Body, who.Implant, listing);
                em.EventBus.RaiseLocalEvent(who.Implant, ref ev);
                return !ev.Cancelled;
            }

            try
            {
                Assert.That(Try(staff), "an unlocked item needs approval");
                uplink.SetLocked(item, true);
                Assert.That(Try(director), "the Director needs their own approval");
                Assert.That(Try(staff), Is.False, "a locked item can be bought");
                Assert.That(Try(staff), Is.False);
                Assert.That(uplink.PurchaseRequests.Count(r => r.Listing == item), Is.EqualTo(1), "asking twice made two requests");
                Assert.That(uplink.AnswerPurchase(uplink.PurchaseRequests.First(r => r.Listing == item).Id, true));
                Assert.That(Try(staff), "approval didn't unlock it for them");

                var before = uplink.BuyLog.Count;
                var bought = new StoreBuyFinishedEvent(staff.Body, staff.Implant, listing);
                em.EventBus.RaiseLocalEvent(staff.Implant, ref bought, true);
                Assert.That(uplink.BuyLog.Count, Is.EqualTo(before + 1), "the purchase isn't in the buy log");
                Assert.That(Try(staff), Is.False, "one approval was good for two purchases");
            }
            finally
            {
                uplink.SetLocked(item, false);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InjectorCosts1000()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
            Assert.That(protos.Index<ListingPrototype>("InstituteUplinkChangelingInjector").Cost["ResearchPoint"].Int(), Is.EqualTo(1000)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DirectorTradesSavedCaps()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var research = em.System<InstituteResearchDataSystem>();
            var director = Staff(em, "MobInstituteDirector", InstituteUplinkSystem.Director, map.GridCoords);
            var human = Staff(em, "MobInstituteHuman", "InstituteScientist", map.GridCoords);
            foreach (var who in new[] { director, human })
                em.EnsureComponent<PersistentCurrencyComponent>(who.Body).Bottlecaps = 257;
            Assert.That(research.TradeAnyCaps(human.Body, 100), Is.EqualTo(0), "somebody else can trade caps");
            Assert.That(research.TradeAnyCaps(director.Body, 1000), Is.EqualTo(25), "257 saved caps aren't 25 points");
            Assert.That(em.GetComponent<PersistentCurrencyComponent>(director.Body).Bottlecaps, Is.EqualTo(7), "the leftover caps are gone");
            Assert.That(em.GetComponent<StoreComponent>(director.Implant).Balance["ResearchPoint"].Int(), Is.EqualTo(125));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DirectorGearAndSeeingOtherDirectors()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid body = default;
        await server.WaitAssertion(() =>
        {
            var one = Staff(em, "MobInstituteDirector", InstituteUplinkSystem.Director, map.GridCoords);
            var two = Staff(em, "MobInstituteDirector", "Wastelander", map.GridCoords);
            var head = Staff(em, "MobInstituteHuman", InstituteUplinkSystem.DivisionHead, map.GridCoords);
            var overwatch = em.System<InstituteOverwatchSystem>();
            Assert.That(overwatch.SetWatching((one.Implant, em.GetComponent<InstituteOverwatchComponent>(one.Implant)), two.Body), "a Director can't see another Director");
            Assert.That(overwatch.SetWatching((head.Implant, em.GetComponent<InstituteOverwatchComponent>(head.Implant)), two.Body), Is.False, "a Division Head can see a Director");

            // Everyone in the Institute can look through relay pads, but only through those.
            var staff = Staff(em, "MobInstituteHuman", "InstituteScientist", map.GridCoords);
            var staffView = (staff.Implant, em.GetComponent<InstituteOverwatchComponent>(staff.Implant));
            var pad = em.SpawnEntity("InstituteRelayPad", map.GridCoords);
            Assert.That(overwatch.SetWatching(staffView, pad), "a scientist can't look through a relay pad");
            Assert.That(overwatch.SetWatching(staffView, head.Body), Is.False, "a scientist can watch people without access");

            // Not in the Institute faction, like a Director who took a Wastelander job.
            body = two.Body;
            var factions = em.System<Content.Shared.NPC.Systems.NpcFactionSystem>();
            factions.ClearFactions(body);
            factions.AddFaction(body, "Wastelander");
            em.System<InstituteUplinkSystem>().EnsureDirectorGear(body);
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.System<Content.Shared.Mobs.Systems.MobStateSystem>().IsAlive(body), "the relay implant killed the Director");
            Assert.That(em.System<InstituteRelaySystem>().HasRelayOrgan(body), "no relay implant");
            var carried = em.System<DirectorDisguiseSystem>().AllCarried(body).Select(i => em.GetComponent<MetaDataComponent>(i).EntityPrototype?.ID).ToList();
            Assert.That(carried, Does.Contain("InstituteDirectorTablet").And.Contain("InstituteChameleonScrapHeadset"), "the Director didn't get their tablet and headset");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DisguisesCopyPeopleAndKeepBloodNormal()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid director = default, victim = default;
        await server.WaitPost(() =>
        {
            director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(director, "Joshua Whitman");
            victim = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(victim, "Copied Person");
            var card = em.SpawnEntity("PassengerIDCard", map.GridCoords);
            em.System<Content.Shared.Access.Systems.SharedIdCardSystem>().TryChangeFullName(card, "Copied Person");
            Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().TryPickupAnyHand(victim, card));
            em.SpawnEntity("MobHuman", map.GridCoords); // no ID on
        });
        await pair.RunTicksSync(5); // the name other people see updates on the next tick
        await server.WaitAssertion(() =>
        {
            var disguise = em.System<DirectorDisguiseSystem>();
            var ent = (director, em.GetComponent<DirectorDisguiseComponent>(director));
            var volume = ((Content.Shared.FixedPoint.FixedPoint2) em.GetComponent<BloodstreamComponent>(director).BloodMaxVolume).Float();

            var people = disguise.CopyablePeople(director);
            Assert.That(people.Any(p => p.Name == "Copied Person" && p.NameKnown), "the person next to them can't be copied: " + string.Join(", ", people.Select(p => p.Name)));
            Assert.That(people.Count(p => !p.NameKnown), Is.EqualTo(1), "someone without an ID counts as known");
            var profile = DirectorDisguiseLook.From(em.GetComponent<HumanoidAppearanceComponent>(victim), "Director", "Copied Person");
            var look = new DirectorDisguiseLookMessage(profile.Sex, profile.Appearance.HairStyleId, profile.Appearance.HairColor,
                profile.Appearance.FacialHairStyleId, profile.Appearance.SkinColor, profile.Appearance.EyeColor) { Name = profile.Name };
            Assert.That(disguise.PickLook(ent, look), "couldn't copy a person");
            Assert.That(em.GetComponent<MetaDataComponent>(director).EntityName, Is.EqualTo("Copied Person"));
            for (var i = 0; i < 10; i++)
                disguise.RandomLook(ent);
            Assert.That(disguise.Revert(ent));
            Assert.That(em.GetComponent<MetaDataComponent>(director).EntityName, Is.EqualTo("Joshua Whitman"));

            // Changing size again and again used to grow or shrink the blood volume each time.
            for (var i = 0; i < 10; i++)
                em.EventBus.RaiseLocalEvent(director, new HeightAdjustedEvent());
            Assert.That(((Content.Shared.FixedPoint.FixedPoint2) em.GetComponent<BloodstreamComponent>(director).BloodMaxVolume).Float(), Is.EqualTo(volume).Within(volume * 0.05f), "the blood volume drifted");
        });
        await pair.CleanReturnAsync();
    }
}
