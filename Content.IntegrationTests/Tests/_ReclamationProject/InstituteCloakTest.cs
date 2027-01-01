using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.PDA;
using Content.Server._ReclamationProject.Institute.Cloak;
using Content.Server._ReclamationProject.Institute.Jammer;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Emp;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.PowerCell;
using Content.Shared._ReclamationProject.Institute.Cloak;
using Content.Shared._ReclamationProject.Institute.Jammer;
using Content.Shared.Actions;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.NPC.Systems;
using Content.Shared.PDA;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Store;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project (user, 2026-12-29): the invisibility chip for Institute tablets.</summary>
[TestFixture]
public sealed class InstituteCloakTest
{
    private const string Chip = "InstituteCloakChip";
    private const string Listing = "InstituteUplinkCloakChip";

    [Test]
    public async Task OperatorSuitNeedsItsHelmet()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var suit = em.SpawnEntity("OperatorsChineseStealthSuit", map.GridCoords);
            var cloak = em.GetComponent<InstituteCloakComponent>(suit);
            var system = em.System<InstituteCloakSystem>();
            Assert.That(system.HasChip((suit, cloak)));
            Assert.That(em.System<PowerCellSystem>().TryGetBatteryFromSlot(suit, out var cell, out var battery));
            var reactor = em.GetComponent<BatterySelfRechargerComponent>(cell!.Value);
            Assert.That(reactor.AutoRecharge);
            Assert.That(reactor.AutoRechargePause, Is.False);
            Assert.That(battery!.MaxCharge / reactor.AutoRechargeRate, Is.EqualTo(600).Within(1));
            Assert.That(battery.MaxCharge / (cloak.Watts - reactor.AutoRechargeRate), Is.EqualTo(720).Within(1));
            Assert.That(em.System<InventorySystem>().TryEquip(user, suit, "outerClothing", force: true));
            Assert.That(system.SetOn((suit, cloak), user, true), Is.False);
            void Helmet() => em.EventBus.RaiseLocalEvent(suit, new ToggleClothingEvent { Performer = user });
            Helmet();
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False);
            em.EventBus.RaiseLocalEvent(suit, new InstituteCloakActionEvent { Performer = user });
            Assert.That(em.HasComponent<InstituteCloakedComponent>(user));
            Assert.That(em.HasComponent<StealthComponent>(user));
            Helmet();
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<InstituteCloakedComponent>(user), Is.False);
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheChipHidesYou()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var cloaks = em.System<InstituteCloakSystem>();
        var stealth = em.System<SharedStealthSystem>();
        var hands = em.System<SharedHandsSystem>();
        var slots = em.System<ItemSlotsSystem>();
        var cells = em.System<PowerCellSystem>();
        EntityUid user = default, tablet = default, chip = default, gun = default;
        InstituteCloakComponent comp = null;
        ItemSlot slot = null;

        EntityUid Person(bool institute)
        {
            var uid = em.SpawnEntity("MobHuman", map.GridCoords);
            if (institute)
                em.System<NpcFactionSystem>().AddFaction(uid, "Institute");
            return uid;
        }

        bool Button(EntityUid who) => em.System<SharedActionsSystem>().GetActions(who).Any(a => em.GetComponent<MetaDataComponent>(a.Id).EntityPrototype?.ID == "ActionInstituteCloak");
        void Press() => em.EventBus.RaiseLocalEvent(tablet, new InstituteCloakActionEvent { Performer = user });
        bool Gone() => em.HasComponent<StealthComponent>(user) && stealth.GetVisibility(user) <= -1f;

        await pair.Server.WaitAssertion(() =>
        {
            user = Person(true);
            tablet = em.SpawnEntity("InstituteScientistTablet", map.GridCoords);
            comp = em.GetComponent<InstituteCloakComponent>(tablet);
            Assert.That(hands.TryPickupAnyHand(user, tablet));
            Assert.That(Button(user), Is.False, "no button without a chip");
            Press();
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False, "nothing happens without a chip");

            // Click the tablet with it.
            chip = em.SpawnEntity(Chip, map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(user, chip));
            em.System<SharedInteractionSystem>().InteractUsing(user, chip, tablet, map.GridCoords);
            Assert.That(slots.TryGetSlot(tablet, comp.Slot, out slot));
            Assert.That(slot!.Item, Is.EqualTo(chip), "it goes in the chip slot");
            Assert.That(cells.TryGetBatteryFromSlot(tablet, out _), "and the power cell stays");
            Assert.That(Button(user), "the button is there right away");

            Press();
            Assert.That(Gone(), "fully invisible");
        });

        // Walking doesn't show them, and 15 minutes is 15 minutes.
        float before = 0;
        await pair.Server.WaitPost(() =>
        {
            cells.TryGetBatteryFromSlot(tablet, out var battery);
            before = battery!.CurrentCharge;
            Assert.That(battery.MaxCharge / comp.Watts, Is.EqualTo(900f).Within(1f), "15 minutes on a full cell");
        });
        for (var i = 0; i < 5; i++)
        {
            await pair.Server.WaitPost(() => em.System<SharedTransformSystem>().SetCoordinates(user, map.GridCoords.Offset(new Vector2(0.1f * i, 0))));
            await pair.RunSeconds(1);
            await pair.Server.WaitAssertion(() => Assert.That(Gone(), "moving doesn't light them up"));
        }

        await pair.Server.WaitAssertion(() =>
        {
            cells.TryGetBatteryFromSlot(tablet, out var battery);
            Assert.That(before - battery!.CurrentCharge, Is.EqualTo(5 * comp.Watts).Within(1.1f * comp.Watts), "it uses the cell");
            Assert.That(em.System<NpcFactionSystem>(), Is.Not.Null);

            gun = em.SpawnEntity("InstituteWeaponLaserPistol", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(user, gun));
        });
        await pair.RunSeconds(2);

        // Shoot: seen for a moment, gone, seen, gone.
        await pair.Server.WaitPost(() => em.System<SharedGunSystem>().AttemptShoot(user, gun, em.GetComponent<GunComponent>(gun), map.GridCoords.Offset(new Vector2(5, 0))));
        var shown = new List<bool>();
        for (var i = 0; i < 60; i++)
        {
            await pair.RunTicksSync(1);
            await pair.Server.WaitPost(() => shown.Add(stealth.GetVisibility(user) > 0.5f));
        }

        Assert.That(shown.Zip(shown.Skip(1)).Count(p => !p.First && p.Second), Is.GreaterThan(1), "they flicker");
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gone(), "and are gone again after it");

            Press();
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False, "the button shows them again");

            // Everything that ends it.
            Press();
            Assert.That(Gone());
            Assert.That(slots.TryEject(tablet, slot, null, out _));
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False, "chip out");
            Assert.That(Button(user), Is.False);
            Assert.That(slots.TryInsert(tablet, slot, chip, null));
            Assert.That(Button(user));

            Press();
            Assert.That(Gone());
            var pulse = new EmpPulseEvent(0f, false, false, System.TimeSpan.FromSeconds(1));
            em.EventBus.RaiseLocalEvent(tablet, ref pulse);
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False, "EMP");

            Press();
            Assert.That(Gone());
            Assert.That(hands.TryDrop(user, tablet));
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<StealthComponent>(user), Is.False, "dropped the tablet");

            var outsider = Person(false);
            Assert.That(cloaks.SetOn((tablet, comp), outsider, true), Is.False, "outsiders can't use it");

            Assert.That(hands.TryPickupAnyHand(user, tablet));
            cells.TryGetBatteryFromSlot(tablet, out var cell, out _);
            em.System<BatterySystem>().SetCharge(cell!.Value, comp.Watts * 1.5f);
            Press();
            Assert.That(Gone());
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() => Assert.That(em.HasComponent<StealthComponent>(user), Is.False, "the cell ran dry"));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheTabletTabShowsWhatIsLeft()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, DummyTicker = false, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var cloaks = em.System<InstituteCloakSystem>();
        var slots = em.System<ItemSlotsSystem>();
        EntityUid user = default, tablet = default, chip = default;
        ItemSlot slot = null;
        InstituteCloakComponent comp = null;

        await pair.Server.WaitAssertion(() =>
        {
            var session = pair.Server.PlayerMan.Sessions.Single();
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(user, "Institute");
            pair.Server.PlayerMan.SetAttachedEntity(session, user, true);
            tablet = em.SpawnEntity("InstituteScientistTablet", map.GridCoords);
            chip = em.SpawnEntity(Chip, map.GridCoords);
            comp = em.GetComponent<InstituteCloakComponent>(tablet);
            slots.TryGetSlot(tablet, comp.Slot, out slot);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, tablet));
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() => Assert.That(em.System<SharedUserInterfaceSystem>().TryOpenUi(tablet, PdaUiKey.Key, user)));

        async Task Shown(Action<PdaMenu> check)
        {
            await pair.RunSeconds(1.5f);
            await pair.Client.WaitAssertion(() =>
                check(pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<PdaMenu>().Single()));
        }

        await Shown(menu => Assert.That(menu.StealthButton.Visible, Is.False, "no tab without a chip"));

        await pair.Server.WaitAssertion(() => Assert.That(slots.TryInsert(tablet, slot, chip, null)));
        await Shown(menu =>
        {
            Assert.That(menu.StealthButton.Visible, "the chip brings the tab");
            Assert.That(menu.StealthLeft.Text, Does.StartWith("15m 0s"));
            Assert.That(menu.StealthBar.Value, Is.EqualTo(1f).Within(0.01f));
            menu.ChangeView(PdaMenu.StealthView);
        });

        // It counts down while they are hidden, with the tab open.
        await pair.Server.WaitAssertion(() => Assert.That(cloaks.SetOn((tablet, comp), user, true)));
        await pair.RunSeconds(5);
        await Shown(menu => Assert.That(menu.StealthLeft.Text, Does.StartWith("14m 5")));

        // The signal jammer drinks from the same cell, and the time says so.
        await pair.Server.WaitAssertion(() =>
        {
            var jammer = em.GetComponent<InstituteJammerComponent>(tablet);
            Assert.That(em.System<InstituteJammerSystem>().SetOn((tablet, jammer), true));
            var status = cloaks.Status((tablet, comp));
            Assert.That(status.Jamming);
            Assert.That(status.SecondsLeft, Is.LessThan(420), "0.8 a second alone, 1.8 with the small jammer");
        });
        await Shown(menu => Assert.That(menu.StealthJammer.Visible));

        await pair.Server.WaitAssertion(() => Assert.That(slots.TryEject(tablet, slot, null, out _)));
        await Shown(menu =>
        {
            Assert.That(menu.StealthButton.Visible, Is.False, "chip out, tab gone");
            Assert.That(menu.StealthLeft.VisibleInTree, Is.False, "and back on the home screen");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheStoreKeepsItLocked()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var protos = pair.Server.ResolveDependency<IPrototypeManager>();
            var uplink = pair.Server.System<InstituteUplinkSystem>();
            void Restart() => typeof(InstituteUplinkSystem).GetField("_locks", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(uplink, null);

            Assert.That(protos.Index<ListingPrototype>(Listing).Cost["ResearchPoint"].Int(), Is.EqualTo(200));
            Assert.That(protos.Index<ListingPrototype>("InstituteUplinkFissionCharge").Cost["ResearchPoint"].Int(), Is.EqualTo(1000));

            Restart();
            Assert.That(uplink.IsLocked(Listing), "locked from the start");
            Assert.That(uplink.IsLocked("InstituteUplinkCamera"), Is.False);

            // What the Director picks is kept over a restart, both ways.
            uplink.SetLocked(Listing, false);
            Restart();
            Assert.That(uplink.IsLocked(Listing), Is.False, "the Director freed it");
            uplink.SetLocked(Listing, true);
            Restart();
            Assert.That(uplink.IsLocked(Listing), "and locked it again");
        });
        await pair.CleanReturnAsync();
    }
}
