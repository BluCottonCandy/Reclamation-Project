using System.Linq;
using Content.Server._ReclamationProject.Magic;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - speaking a known spell in Arcane, and the magic whitelist grimoire.
/// </summary>
[TestFixture]
public sealed class MagicWhitelistTests
{
    [Test]
    public async Task ArcaneSpeechAndWhitelistBook()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var map = em.System<SharedMapSystem>().CreateMap();
            var coords = new EntityCoordinates(map, System.Numerics.Vector2.Zero);
            var magic = em.System<MagicSystem>();
            var chatCast = em.System<MagicChatCastSystem>();
            var actions = em.System<SharedActionsSystem>();

            var open = proto.EnumeratePrototypes<MagicSpellPrototype>()
                .First(s => MagicSystem.IsOpenSchool(s.Class) && s.Words.Count > 0);
            var sealedSpell = proto.EnumeratePrototypes<MagicSpellPrototype>()
                .First(s => !MagicSystem.IsOpenSchool(s.Class) && s.Words.Count > 0);

            // A mage with no book who knows the words of a spell can still speak it in Arcane.
            var mage = em.SpawnEntity("MobHuman", coords);
            magic.TeachArcane(mage);
            var caster = em.EnsureComponent<MagicCasterComponent>(mage);
            caster.MagicMana = 100;
            Assert.That(chatCast.KnowsAllWords((mage, caster), open.ID), Is.False, "words not known yet");
            foreach (var word in open.Words.Concat(sealedSpell.Words))
                caster.MagicSolvedWords.Add(word);
            Assert.That(chatCast.KnowsAllWords((mage, caster), open.ID), "every word known");

            var hotbarBefore = actions.GetActions(mage).Count();
            Assert.That(chatCast.TrySpeakKnownSpell((mage, caster), open.ID, true), "known open-school spell is cast without a book");
            Assert.That(em.GetComponent<MagicSpokenSpellsComponent>(mage).Actions.ContainsKey(open.ID), "spoken action kept for the cooldown");
            Assert.That(actions.GetActions(mage).Count(), Is.EqualTo(hotbarBefore), "spoken action stays off the hotbar and Actions menu");

            // A sealed school stays sealed even if you know its words.
            Assert.That(chatCast.TrySpeakKnownSpell((mage, caster), sealedSpell.ID, true), Is.False, "sealed school refuses");

            // Whitelist loadout grimoire: someone not on the whitelist (here: no player at all) gets no book.
            var wl = em.System<MagicWhitelistSystem>();
            var stranger = em.SpawnEntity("MobHuman", coords);
            var book = em.SpawnEntity("MagicGrimoire", coords);
            wl.SetUpPersonalGrimoire(stranger, book);
            Assert.That(em.Deleted(book) || em.IsQueuedForDeletion(book), "non-whitelisted book is deleted");

            // The loadout requirement on the server passes (the spawn check above is the real gate).
            Assert.That(wl.LocalWhitelisted);

            // The quill can be kept in the book, and a quill in the book counts for writing (empty hands).
            var grimoires = em.System<MagicGrimoireSystem>();
            var slots = em.System<Content.Shared.Containers.ItemSlots.ItemSlotsSystem>();
            var writer = em.SpawnEntity("MobHuman", coords);
            magic.TeachArcane(writer);
            var quillBook = em.SpawnEntity("MagicGrimoire", coords);
            var looseQuill = em.SpawnEntity("MagicQuill", coords);
            Assert.That(slots.TryInsert(quillBook, MagicGrimoireSystem.QuillSlot, looseQuill, null), "a quill fits in the book");
            var junk = em.SpawnEntity("MagicCodexKey", coords);
            Assert.That(slots.TryInsert(quillBook, MagicGrimoireSystem.QuillSlot, junk, null), Is.False, "only a quill fits");
            var text = em.System<MagicWordsSystem>().GetTrueText(open);
            var bookComp = em.GetComponent<MagicGrimoireComponent>(quillBook);
            Assert.That(grimoires.WritePage((quillBook, bookComp), writer, 0, text), "writes with the quill kept in the book");

            // Book power: Psy-Forge +10%, Greater Psy-Forge +10%, each Resonance Stone +15% (two slots).
            Assert.That(grimoires.BookPower(quillBook), Is.EqualTo((1f, 0)), "a plain book adds nothing");
            grimoires.ForgeBook((quillBook, bookComp), writer, major: false);
            grimoires.ForgeBook((quillBook, bookComp), writer, major: true);
            Assert.That(grimoires.BookPower(quillBook).Power, Is.EqualTo(1.2f).Within(0.001f), "both forges: +20%");
            foreach (var slot in MagicBookPower.StoneSlots)
                Assert.That(slots.TryInsert(quillBook, slot, em.SpawnEntity("MagicResonanceStone", coords), null), "a stone fits");
            Assert.That(slots.TryInsert(quillBook, MagicBookPower.StoneSlots[0], em.SpawnEntity("MagicQuill", coords), null), Is.False, "only stones go in stone slots");
            var (power, boosts) = grimoires.BookPower(quillBook);
            Assert.That(power, Is.EqualTo(1.5f).Within(0.001f), "both forges and two stones: +50%");
            Assert.That(boosts, Is.EqualTo(4));

            // A stone forms after 50 spells cast by the owner from their own book.
            int Stones() => em.EntityQuery<MetaDataComponent>().Count(m => m.EntityPrototype?.ID == "MagicResonanceStone");
            var stonesBefore = Stones();
            for (var i = 0; i < MagicBookPower.CastsPerStone - 1; i++)
                grimoires.NoteCastFromBook(quillBook, writer);
            Assert.That(Stones(), Is.EqualTo(stonesBefore), "not yet");
            grimoires.NoteCastFromBook(quillBook, writer);
            Assert.That(Stones(), Is.EqualTo(stonesBefore + 1), "a stone forms on the 50th cast");

            // Telekinesis (spell or mutation) grabs a loose fusion core straight into your hand.
            var psychic = em.SpawnEntity("MobHuman", coords);
            em.EnsureComponent<Content.Shared._Misfits.Interaction.TelekinesisComponent>(psychic);
            em.EnsureComponent<Content.Shared.Weapons.Misc.TetherGunComponent>(psychic);
            var looseCore = em.SpawnEntity("N14FusionCore", new EntityCoordinates(map, new System.Numerics.Vector2(2f, 0f)));
            var grab = new Content.Shared._Misfits.Interaction.TelekinesisActionEvent { Performer = psychic, Target = looseCore };
            em.EventBus.RaiseLocalEvent(psychic, grab);
            Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().IsHolding(psychic, looseCore), "the core flies into your hand");

            // Power armour blocks magic, unless the mage's max mana has grown to 200.
            var ironMage = em.SpawnEntity("MobHuman", coords);
            var ironCaster = em.EnsureComponent<MagicCasterComponent>(ironMage);
            Assert.That(em.System<Content.Shared.Inventory.InventorySystem>().TryEquip(ironMage,
                em.SpawnEntity("N14ClothingOuterPowerArmorT51", coords), "outerClothing", silent: true, force: true));
            Assert.That(magic.WearingPowerArmor(ironMage));
            ironCaster.MagicMaxMana = 199f;
            Assert.That(magic.MetalBlocksMagic(ironMage), "below 200 max mana: blocked");
            ironCaster.MagicMaxMana = MagicSystem.PowerArmorManaNeeded;
            Assert.That(magic.MetalBlocksMagic(ironMage), Is.False, "at 200 max mana: casts through power armour");

            // Reattach Limb: a broken, useless arm is back in working order.
            var patient = em.SpawnEntity("MobHuman", coords);
            var body = em.System<Content.Shared.Body.Systems.SharedBodySystem>();
            var arm = body.GetBodyChildren(patient).First(p => p.Component.PartType == Content.Shared.Body.Part.BodyPartType.Arm).Id;
            em.System<Content.Server._ReclamationProject.Medical.TraumaSystem>().Fracture(arm);
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Medical.FractureComponent>(arm), "arm broken");
            Assert.That(em.System<MagicSpellKitSystem>().FixLimbs(patient), "something was fixed");
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Medical.FractureComponent>(arm), Is.False, "fracture mended");
            Assert.That(em.GetComponent<Content.Shared.Body.Part.BodyPartComponent>(arm).Enabled, "arm works again");

            // Shatter Bone breaks the limb the caster picked on their targeting doll; Set Bone mends it.
            var kit = em.System<MagicSpellKitSystem>();
            var breaker = em.SpawnEntity("MobHuman", coords);
            em.EnsureComponent<Content.Shared._Shitmed.Targeting.TargetingComponent>(breaker).Target =
                Content.Shared._Shitmed.Targeting.TargetBodyPart.LeftLeg;
            var victim = em.SpawnEntity("MobHuman", coords);
            var broken = kit.BreakChosenLimb(victim, breaker);
            Assert.That(broken, Is.Not.Null);
            var brokenPart = em.GetComponent<Content.Shared.Body.Part.BodyPartComponent>(broken!.Value);
            Assert.That(brokenPart.PartType, Is.EqualTo(Content.Shared.Body.Part.BodyPartType.Leg), "the picked limb");
            Assert.That(brokenPart.Symmetry, Is.EqualTo(Content.Shared.Body.Part.BodyPartSymmetry.Left), "the picked side");
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Medical.FractureComponent>(broken.Value), "bone broken");
            Assert.That(kit.MendFractures(victim), "Set Bone mends it");
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Medical.FractureComponent>(broken.Value), Is.False);

            // Books handed out come with their quill already tucked inside.
            var given = grimoires.GiveBoundGrimoire(em.SpawnEntity("MobHuman", coords));
            Assert.That(slots.GetItemOrNull(given, MagicGrimoireSystem.QuillSlot), Is.Not.Null, "given book has its quill inside");
        });

        await pair.CleanReturnAsync();
    }
}
