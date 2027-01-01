using System.Collections.Generic;
using System.Linq;
using Content.Client._ReclamationProject.Institute.Tech;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Inventory.Controls;
using Content.Server.Clothing.Systems;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared._Misfits.Holotape;
using Content.Shared.Actions;
using Content.Shared.Clothing.Components;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Language;
using Content.Shared.NPC.Systems;
using Content.Shared.PDA;
using Content.Shared.Radio.Components;
using Content.Shared.Tag;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - disguised Institute gear must not give itself away to outsiders (user, 2026-12-24).</summary>
[TestFixture]
public sealed class InstituteDisguisedGearTest
{
    /// <summary>The "Institute tablet" PIN window only comes up for people who know Institute tech.</summary>
    [Test]
    public async Task OutsidersNeverSeeThePinWindow()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;
        var em = server.EntMan;
        EntityUid person = default, tablet = default;

        await server.WaitAssertion(() =>
        {
            person = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(server.PlayerMan.Sessions.Single(), person);
            tablet = em.SpawnEntity("InstituteDirectorTablet", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(person, tablet));
            em.GetComponent<InstituteTabletLockComponent>(tablet).Owned = true;
        });

        async Task<int> PinWindows()
        {
            await server.WaitAssertion(() =>
            {
                var attempt = new ActivatableUIOpenAttemptEvent(person);
                em.EventBus.RaiseLocalEvent(tablet, attempt);
                Assert.That(attempt.Cancelled, "a locked tablet opened");
            });
            await pair.RunTicksSync(15);
            var count = 0;
            await client.WaitPost(() =>
            {
                var title = client.ResolveDependency<ILocalizationManager>().GetString("institute-tablet-pin-title");
                count = client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<FancyWindow>().Count(w => w.Title == title);
            });
            return count;
        }

        Assert.That(await PinWindows(), Is.Zero, "an outsider got the PIN window of a tablet that isn't disguised");
        await server.WaitPost(() => em.System<ChameleonClothingSystem>().SetSelectedPrototype(tablet, "N14Pipboy"));
        Assert.That(await PinWindows(), Is.Zero, "an outsider got the PIN window of a disguised tablet");

        await server.WaitPost(() => em.System<NpcFactionSystem>().AddFaction(person, "Institute"));
        Assert.That(await PinWindows(), Is.EqualTo(1), "Institute staff don't get the PIN window any more");
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Opening a tablet gives an outsider pages of Technospeak and nothing else; their hands say "???" and get no buttons,
    /// so no Institute map either. Disguised: no screen at all. Staff get the real tablet (user, 2026-12-24).
    /// </summary>
    [Test]
    public async Task OutsidersGetAScreenTheyCantRead()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;
        var em = server.EntMan;
        var ui = em.System<SharedUserInterfaceSystem>();
        EntityUid person = default, tablet = default;

        await server.WaitAssertion(() =>
        {
            person = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(server.PlayerMan.Sessions.Single(), person);
            tablet = em.SpawnEntity("InstituteDirectorTablet", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(person, tablet));
        });
        await pair.RunTicksSync(10);

        bool Screen() => ui.IsUiOpen(tablet, InstituteUnreadableUiKey.Key, person);
        bool Real() => ui.IsUiOpen(tablet, PdaUiKey.Key, person);
        int Buttons() => em.System<SharedActionsSystem>().GetActions(person)
            .Count(a => em.GetComponent<TransformComponent>(a.Id).ParentUid == tablet);
        async Task Use()
        {
            await server.WaitPost(() => em.System<SharedInteractionSystem>().UseInHandInteraction(person, tablet));
            await pair.RunTicksSync(15);
        }

        string HandLabel()
        {
            var panel = new ItemStatusPanel();
            panel.Update(pair.ToClientUid(tablet));
            var text = string.Join(" ", All(panel).OfType<Label>().Where(l => l.Visible).Select(l => l.Text));
            panel.Orphan();
            return text;
        }

        await Use();
        Assert.That(Screen(), "an outsider can't open the tablet");
        Assert.That(Real(), Is.False, "an outsider got the real tablet");
        Assert.That(Buttons(), Is.Zero, "holding it gives an outsider buttons");
        await client.WaitAssertion(() =>
        {
            var loc = client.ResolveDependency<ILocalizationManager>();
            var window = client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<InstituteUnreadableWindow>().Single();
            Assert.That(window.Title, Is.EqualTo("???"));
            var words = client.ResolveDependency<IPrototypeManager>().Index<LanguagePrototype>("InstituteTechnospeak").Obfuscation;
            var terms = ((ReplacementObfuscation) words).Replacement;
            var tabs = All(window).OfType<Button>().Where(b => b.ToggleMode).ToList();
            Assert.That(tabs, Has.Count.EqualTo(4));
            for (var i = 0; i < 4; i++)
                Assert.That(terms, Does.Contain(tabs[i].Text), $"tab {i} can be read: {loc.GetString($"institute-unreadable-tab-{i}")}");
            Assert.That(All(window).OfType<RichTextLabel>().Count(), Is.GreaterThan(3), "the page is empty");
            foreach (var line in All(window).OfType<RichTextLabel>().Select(l => l.GetMessage() ?? ""))
            {
                foreach (var word in line.Split(' ', '.', ',', ':', '\n').Where(w => w != ""))
                    Assert.That(terms, Does.Contain(word), $"readable: {line}");
            }

            Assert.That(HandLabel(), Does.Contain("???").And.Not.Contain("nstitute").And.Not.Contain("rads"));
        });
        await Use();
        Assert.That(Screen(), Is.False, "using it again doesn't close the screen");

        // Disguised, a screen would give it away.
        await server.WaitPost(() => em.System<ChameleonClothingSystem>().SetSelectedPrototype(tablet, "N14Pipboy"));
        await Use();
        Assert.That(Screen() || Real(), Is.False, "a disguised tablet opened for an outsider");

        // Staff: the real thing, with its name and buttons.
        await server.WaitPost(() =>
        {
            em.System<ChameleonClothingSystem>().SetSelectedPrototype(tablet, "InstituteScientistTablet");
            em.System<NpcFactionSystem>().AddFaction(person, "Institute");
            em.System<SharedHandsSystem>().TryDrop(person, tablet);
            em.System<SharedHandsSystem>().TryPickupAnyHand(person, tablet);
        });
        await pair.RunTicksSync(15);
        await Use();
        Assert.That(Real() && !Screen(), "Institute staff don't get the real tablet any more");
        Assert.That(Buttons(), Is.GreaterThan(0), "Institute staff lost the tablet's buttons");
        await client.WaitAssertion(() =>
        {
            Assert.That(HandLabel(), Does.Contain("Institute tablet"));
            Assert.That(Identity.Name(pair.ToClientUid(tablet), client.EntMan, client.AttachedEntity), Is.EqualTo("Institute tablet"),
                "a human on the Institute's staff sees ??? in the right-click menu");
        });

        // Thrown out of the Institute: it's ??? again.
        await server.WaitPost(() => em.System<NpcFactionSystem>().RemoveFaction(person, "Institute"));
        await pair.RunTicksSync(15);
        await client.WaitAssertion(() => Assert.That(HandLabel(), Does.Contain("???")));
        await pair.CleanReturnAsync();

        static IEnumerable<Control> All(Control control) => control.Children.SelectMany(All).Prepend(control);
    }

    /// <summary>The Institute computer does the same.</summary>
    [Test]
    public async Task TheComputerIsUnreadableToo()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var ui = em.System<SharedUserInterfaceSystem>();
            var computer = em.SpawnEntity("InstituteComputer", map.GridCoords);
            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedInteractionSystem>().InteractionActivate(outsider, computer);
            Assert.That(ui.IsUiOpen(computer, InstituteUnreadableUiKey.Key, outsider));
            Assert.That(ui.IsUiOpen(computer, HolotapeUiKey.Key, outsider), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Every piece of Institute chameleon gear, disguised: name, examine text, menu and windows give nothing away.</summary>
    [Test]
    public async Task DisguisedGearGivesNothingAway()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var protos = server.ResolveDependency<IPrototypeManager>();
            var factory = server.ResolveDependency<IComponentFactory>();
            var chameleons = em.System<ChameleonClothingSystem>();
            var hands = em.System<SharedHandsSystem>();
            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            var leaks = new List<string>();
            var tested = 0;
            // Going through every prototype again for each item takes minutes, so look the tag up once.
            var looks = protos.EnumeratePrototypes<EntityPrototype>().Where(p => !p.Abstract &&
                p.TryGetComponent<TagComponent>(out var tag, factory) && em.System<TagSystem>().HasTag(tag, "WhitelistChameleon")).ToList();

            foreach (var proto in protos.EnumeratePrototypes<EntityPrototype>().Where(p => !p.Abstract &&
                         p.TryGetComponent<InstituteTechComponent>(out _, factory) && p.TryGetComponent<ChameleonClothingComponent>(out _, factory)).ToList())
            {
                var item = em.SpawnEntity(proto.ID, map.GridCoords);
                var comp = em.GetComponent<ChameleonClothingComponent>(item);
                foreach (var look in comp.AdditionalTargets.Select(t => t.ToString())
                             .Concat(looks.Where(p => chameleons.IsValidTarget(p, comp.Slot)).Select(p => p.ID)))
                {
                    if (InstituteTechSystem.IsDisguised(item, em))
                        break;
                    chameleons.SetSelectedPrototype(item, look);
                }
                if (!InstituteTechSystem.IsDisguised(item, em))
                {
                    leaks.Add($"{proto.ID}: can't be disguised");
                    continue;
                }
                tested++;
                hands.TryPickupAnyHand(outsider, item);

                var said = new List<string> { Identity.Name(item, em, outsider), em.System<ExamineSystemShared>().GetExamineText(item, outsider).ToString() };
                said.AddRange(em.System<SharedVerbSystem>().GetLocalVerbs(item, outsider, Verb.VerbTypes)
                    .Select(v => $"{v.Category?.Text} {v.Text} {v.Message}"));
                leaks.AddRange(said.Where(t => t.Contains("institute", StringComparison.OrdinalIgnoreCase) || t.Contains("???"))
                    .Select(t => $"{proto.ID} as {comp.Default}: {t}"));

                var attempt = new ActivatableUIOpenAttemptEvent(outsider);
                em.EventBus.RaiseLocalEvent(item, attempt);
                if (!attempt.Cancelled)
                    leaks.Add($"{proto.ID}: its window opens");
                em.DeleteEntity(item);
            }

            // A disguised headset: outsiders see the Wasteland channel only and can't unscrew the keys. Staff see it all.
            var headset = em.SpawnEntity("InstituteChameleonScrapHeadset", map.GridCoords);
            var staffer = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(staffer, "Institute");
            var examine = em.System<ExamineSystemShared>();
            Assert.That(examine.GetExamineText(headset, outsider).ToString(), Does.Contain("Wasteland").And.Not.Contain("Institute"));
            Assert.That(examine.GetExamineText(headset, staffer).ToString(), Does.Contain("Institute"));
            void Unscrew(EntityUid user)
            {
                var tool = em.SpawnEntity("Screwdriver", map.GridCoords);
                Assert.That(hands.TryPickupAnyHand(user, tool));
                em.EventBus.RaiseLocalEvent(headset, new InteractUsingEvent(user, tool, headset, map.GridCoords));
            }
            Unscrew(outsider);
            Assert.That(em.HasComponent<ActiveDoAfterComponent>(outsider), Is.False, "an outsider can unscrew the keys");
            Unscrew(staffer);
            Assert.That(em.HasComponent<ActiveDoAfterComponent>(staffer), "Institute staff can't unscrew the keys any more");

            // The same key in an ordinary headset stays secret too.
            var plain = em.SpawnEntity("MisfitsClothingHeadsetWastelandScrap", map.GridCoords);
            var plainKeys = em.GetComponent<EncryptionKeyHolderComponent>(plain).KeyContainer;
            em.System<SharedContainerSystem>().Insert(em.SpawnEntity("EncryptionKeyInstitute", map.GridCoords), plainKeys);
            Assert.That(examine.GetExamineText(plain, staffer).ToString(), Does.Contain("Institute"));
            Assert.That(examine.GetExamineText(plain, outsider).ToString(), Does.Not.Contain("Institute"));

            Assert.That(tested, Is.GreaterThan(20));
            Assert.That(leaks, Is.Empty, string.Join("\n", leaks));
        });
        await pair.CleanReturnAsync();
    }
}
