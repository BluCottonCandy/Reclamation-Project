using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.SynthVat;
using Content.Server.Medical.BiomassReclaimer;
using Content.Server.Power.Components;
using Content.Shared._ReclamationProject.SynthVat;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - Synth Vat: the person climbs in, a synth with the same look, name, gear
/// and mind walks out, the old body becomes sludge that the biomass reclaimer takes.</summary>
[TestFixture]
public sealed class SynthVatTests
{
    [TestCase("Gen3", "Gen3Synth", false)]
    [TestCase("Courser", "Courser", true)]
    [TestCase("Chip", "AugmentedHuman", false)]
    public async Task PersonBecomesSynth(string kind, string species, bool exoskeleton)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();
        var vatSys = em.System<SynthVatSystem>();
        var minds = em.System<SharedMindSystem>();
        var slots = em.System<ItemSlotsSystem>();
        var xforms = em.System<SharedTransformSystem>();
        var damage = em.System<DamageableSystem>();

        EntityUid vat = default, person = default, mindId = default, hat = default;
        var parts = new List<EntityUid>();
        await server.WaitAssertion(() =>
        {
            vat = em.SpawnEntity("RPSynthVat", map.GridCoords);
            xforms.AnchorEntity(vat);
            person = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(person, "Joe Testman");
            mindId = minds.CreateMind(pair.Player!.UserId).Owner;
            minds.TransferTo(mindId, person);
            hat = em.SpawnEntity("ClothingHeadHatCowboyBrown", map.GridCoords);
            Assert.That(em.System<Content.Shared.Inventory.InventorySystem>().TryEquip(person, hat, "head", true, true), "hat on");

            var ent = new Entity<SynthVatComponent>(vat, em.GetComponent<SynthVatComponent>(vat));
            Assert.That(vatSys.TryStart(ent, person), Is.False, "nobody inside");
            Assert.That(vatSys.TryEnter(ent, person, start: true), "climbs in");
            Assert.That(ent.Comp.EndTime, Is.Null, "no endoskeleton = no start");

            // #Reclamation Project - a brain chip on its own makes an augmented human.
            if (kind == "Chip")
            {
                var chip = em.SpawnEntity("RPSynthBrainChip", map.GridCoords);
                parts.Add(chip);
                Assert.That(slots.TryInsert(vat, SynthVatComponent.ChipSlot, chip, null), "chip loaded");
            }

            // #Reclamation Project - 7 separate parts. With only some of them in, it won't start.
            foreach (var (part, slot) in kind == "Chip" ? new Dictionary<SynthBonePart, string>() : SynthVatComponent.PartSlots)
            {
                var item = em.SpawnEntity($"RPSynth{kind}{part}", map.GridCoords);
                parts.Add(item);
                Assert.That(slots.TryInsert(vat, slot, item, null), $"{part} loaded");
                if (parts.Count < 7)
                    Assert.That(vatSys.TryStart(ent, person), Is.False, $"only {parts.Count} of 7 parts");
            }

            Assert.That(vatSys.TryStart(ent, person), "starts with all 7 parts (or the chip)");
        });

        // let it run for real
        await server.WaitRunTicks(1);
        await pair.RunSeconds(7); // #Reclamation Project - 5.8 s, one play of the working animation

        await server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(person) || em.IsQueuedForDeletion(person), "old body gone");
            foreach (var part in parts)
                Assert.That(em.Deleted(part) || em.IsQueuedForDeletion(part), "every part used up");
            var mind = em.GetComponent<MindComponent>(mindId);
            Assert.That(mind.OwnedEntity, Is.Not.Null, "player has a body");
            var synth = mind.OwnedEntity!.Value;
            Assert.That(em.GetComponent<HumanoidAppearanceComponent>(synth).Species.Id, Is.EqualTo(species));
            Assert.That(em.GetComponent<MetaDataComponent>(synth).EntityName, Is.EqualTo("Joe Testman"));
            Assert.That(em.System<Content.Shared.Inventory.InventorySystem>().TryGetSlotEntity(synth, "head", out var worn) && worn == hat, "same gear");
            Assert.That(em.HasComponent<SynthExoskeletonArmorComponent>(synth), Is.EqualTo(exoskeleton));

            if (exoskeleton)
            {
                var before = em.GetComponent<DamageableComponent>(synth).TotalDamage;
                damage.TryChangeDamage(synth, new DamageSpecifier(protos.Index<DamageTypePrototype>("Blunt"), 10));
                var taken = em.GetComponent<DamageableComponent>(synth).TotalDamage - before;
                Assert.That(taken.Float(), Is.LessThan(10f * 0.85f * 0.8f + 0.01f), "exoskeleton on top of Courser armour");
            }

            var sludge = em.EntityQuery<MetaDataComponent>()
                .FirstOrDefault(m => m.EntityPrototype?.ID == "RPSynthVatSludge");
            Assert.That(sludge, Is.Not.Null, "sludge left behind");

            var r = em.SpawnEntity("BiomassReclaimer", map.GridCoords);
            xforms.AnchorEntity(r);
            em.RemoveComponent<ApcPowerReceiverComponent>(r);
            var reclaimer = new Entity<BiomassReclaimerComponent>(r, em.GetComponent<BiomassReclaimerComponent>(r));
            Assert.That(em.System<BiomassReclaimerSystem>().CanReclaim(reclaimer, sludge!.Owner), "reclaimer takes the sludge");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The Institute augment fabricator makes every augment (Normal and Advanced) and both endoskeletons.</summary>
    [Test]
    public async Task FabricatorMakesEverything()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var fab = em.SpawnEntity("RPInstituteAugmentFabricator", map.GridCoords);
            var lathe = em.GetComponent<Content.Shared.Lathe.LatheComponent>(fab);
            var recipes = em.System<Content.Server.Lathe.LatheSystem>().GetAvailableRecipes(fab, lathe, getUnavailable: true)
                .Select(r => r.Id).ToHashSet();
            var ids = SynthVatComponent.PartSlots.Keys
                .SelectMany(p => new[] { $"RPSynthGen3{p}Recipe", $"RPSynthCourser{p}Recipe" })
                .Append("RPAugCyberHeartAdvRecipe")
                .Append("RPSynthBrainChipRecipe");
            foreach (var id in ids)
                Assert.That(recipes, Does.Contain(id), id);
            Assert.That(recipes.Any(r => r.StartsWith("RPAug") && !r.Contains("Adv")), "Normal augments too");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CanLeaveBeforeItStarts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();
        var vatSys = em.System<SynthVatSystem>();
        var minds = em.System<SharedMindSystem>();

        await server.WaitAssertion(() =>
        {
            var vat = em.SpawnEntity("RPSynthVat", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(vat);
            var person = em.SpawnEntity("MobHuman", map.GridCoords);
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, person);
            var ent = new Entity<SynthVatComponent>(vat, em.GetComponent<SynthVatComponent>(vat));
            Assert.That(vatSys.TryEnter(ent, person, start: false));
            Assert.That(vatSys.GetOccupant(ent), Is.EqualTo(person));
            vatSys.Eject(ent);
            Assert.That(vatSys.GetOccupant(ent), Is.Null, "got out");

            // NPCs with no mind can't be put in
            var npc = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(vatSys.TryEnter(ent, npc, start: false), Is.False, "no mind, no consent");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VatTimeMatchesItsWorkingAnimation()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var res = server.ResolveDependency<Robust.Shared.ContentPack.IResourceManager>();
        var protos = server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            using var stream = res.ContentFileRead(new Robust.Shared.Utility.ResPath("/Textures/_ReclamationProject/Structures/Machines/synth_vat.rsi/meta.json"));
            var meta = System.Text.Json.JsonDocument.Parse(stream);
            var working = meta.RootElement.GetProperty("states").EnumerateArray()
                .First(st => st.GetProperty("name").GetString() == "working");
            var total = working.GetProperty("delays")[0].EnumerateArray().Sum(d => d.GetDouble());

            var vat = protos.Index<Robust.Shared.Prototypes.EntityPrototype>("RPSynthVat");
            var comp = (Content.Shared._ReclamationProject.SynthVat.SynthVatComponent) vat.Components["SynthVat"].Component;
            Assert.That(comp.Duration.TotalSeconds, Is.EqualTo(total).Within(0.01), "the vat takes exactly one play of its working animation");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MixedPartsWontStart()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var vatSys = em.System<SynthVatSystem>();
            var slots = em.System<ItemSlotsSystem>();
            var vat = em.SpawnEntity("RPSynthVat", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(vat);
            var ent = new Entity<SynthVatComponent>(vat, em.GetComponent<SynthVatComponent>(vat));
            var first = true;
            foreach (var (part, slot) in SynthVatComponent.PartSlots)
            {
                // one Courser skull, the rest Gen 3
                var item = em.SpawnEntity(first ? $"RPSynthCourser{part}" : $"RPSynthGen3{part}", map.GridCoords);
                first = false;
                Assert.That(slots.TryInsert(vat, slot, item, null));
            }

            Assert.That(vatSys.GetParts(ent), Has.Count.EqualTo(7));
            Assert.That(vatSys.GetEndoskeleton(ent, out var reason), Is.Null, "mixed Gen 3 / Courser parts");
            Assert.That(reason.Id, Is.EqualTo("synth-vat-mixed-parts"));

            // a brain chip with bones is a mix-up too
            var chip2 = em.SpawnEntity("RPSynthBrainChip", map.GridCoords);
            Assert.That(slots.TryInsert(vat, SynthVatComponent.ChipSlot, chip2, null));
            Assert.That(vatSys.GetEndoskeleton(ent, out var reason2), Is.Null, "chip + bones");
            Assert.That(reason2.Id, Is.EqualTo("synth-vat-chip-and-parts"));

            // a part can't go in the wrong slot
            var leg = em.SpawnEntity("RPSynthGen3LeftLeg", map.GridCoords);
            Assert.That(slots.TryInsert(vat, "synthvat_skull", leg, null), Is.False, "a leg isn't a skull");

            // the two set boxes hold all 7 parts each
            foreach (var box in new[] { "RPSynthGen3PartsBox", "RPSynthCourserPartsBox" })
            {
                var b = em.SpawnEntity(box, map.GridCoords);
                Assert.That(em.GetComponent<Content.Shared.Storage.StorageComponent>(b).Container.ContainedEntities, Has.Count.EqualTo(7), box);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The Institute human chip changes the saved character and gives the whitelist (user, 2026-12-23).</summary>
    [TestCase("RPInstituteHumanChip", true)]
    [TestCase("RPSynthBrainChip", false)]
    public async Task PermanentChipSavesTheCharacter(string chipId, bool permanent)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();
        var prefs = server.ResolveDependency<Content.Server.Preferences.Managers.IServerPreferencesManager>();
        var whitelist = server.ResolveDependency<Content.Server.Players.JobWhitelist.JobWhitelistManager>();
        var minds = em.System<SharedMindSystem>();
        var user = pair.Player!.UserId;
        EntityUid mindId = default;
        var slot = 0;

        Content.Shared.Preferences.HumanoidCharacterProfile Saved()
            => (Content.Shared.Preferences.HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[slot];

        await server.WaitPost(() =>
        {
            slot = prefs.GetPreferences(user).SelectedCharacterIndex;
            _ = prefs.SetProfile(user, slot, Saved().WithSpecies("Human"));
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(Saved().Species, Is.EqualTo("Human"));
            var vat = em.SpawnEntity("RPSynthVat", map.GridCoords);
            em.System<SharedTransformSystem>().AnchorEntity(vat);
            var person = em.SpawnEntity("MobHuman", map.GridCoords);
            mindId = minds.CreateMind(user).Owner;
            minds.TransferTo(mindId, person);
            var identity = em.EnsureComponent<Content.Server._ReclamationProject.Forged.ForgedBrandProfileComponent>(person);
            identity.User = user;
            identity.Slot = slot;
            identity.CharacterName = Saved().Name;

            Assert.That(em.System<ItemSlotsSystem>().TryInsert(vat, SynthVatComponent.ChipSlot, em.SpawnEntity(chipId, map.GridCoords), null), "chip loaded");
            var ent = new Entity<SynthVatComponent>(vat, em.GetComponent<SynthVatComponent>(vat));
            Assert.That(em.System<SynthVatSystem>().TryEnter(ent, person, start: true), "climbs in");
            Assert.That(ent.Comp.EndTime, Is.Not.Null, "started");
        });
        await pair.RunSeconds(7);

        await server.WaitAssertion(() =>
        {
            var body = em.GetComponent<MindComponent>(mindId).OwnedEntity!.Value;
            Assert.That(em.GetComponent<HumanoidAppearanceComponent>(body).Species.Id, Is.EqualTo(permanent ? "InstituteHuman" : "AugmentedHuman"));
            Assert.That(em.HasComponent<Content.Server._ReclamationProject.Forged.ForgedBrandProfileComponent>(body), "the new body forgot its character");
            Assert.That(em.System<Content.Server._Misfits.WastelandMap.WastelandMapSystem>().HasOverwatchTracker(body), "can't be tracked");
            Assert.That(Saved().Species, Is.EqualTo(permanent ? "InstituteHuman" : "Human"), "saved race");
            Assert.That(whitelist.IsWhitelisted(user, "InstituteHuman"), Is.EqualTo(permanent), "race whitelist");
        });
        await pair.CleanReturnAsync();
    }
}
