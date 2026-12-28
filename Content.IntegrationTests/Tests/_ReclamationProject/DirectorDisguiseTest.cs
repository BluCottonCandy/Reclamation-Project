using System.Linq;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.Speech;
using Content.Server.Speech.Components;
using Content.Server.Forensics;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.PDA;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the Director's disguise (user, 2026-12-21): a new random look and any name as often as they
/// like, and always back to their own look and name. Their IDs (any kind, a PDA's too) follow their name; other
/// people's IDs they carry don't change.
/// </summary>
[TestFixture]
public sealed class DirectorDisguiseTest
{
    [Test]
    public async Task DirectorCanDisguiseAndAlwaysGoBack()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var disguise = em.System<DirectorDisguiseSystem>();
            var ids = em.System<SharedIdCardSystem>();
            var hands = em.System<SharedHandsSystem>();
            var meta = em.System<MetaDataSystem>();

            var director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            // Spawning a player loads their character like this.
            em.System<SharedHumanoidAppearanceSystem>().LoadProfile(director,
                Content.Shared.Preferences.HumanoidCharacterProfile.RandomWithSpecies("Director"));
            meta.SetEntityName(director, "Joshua Whitman");
            Assert.That(em.HasComponent<DirectorDisguiseComponent>(director), "the Director race has no disguise");
            Assert.That(em.HasComponent<DirectorDisguiseComponent>(em.SpawnEntity("MobAugmentedHuman", map.GridCoords)), Is.False,
                "Augmented Humans got the Director's disguise");

            // Their own PDA with their ID in it, and someone else's ID card.
            var pda = em.SpawnEntity("PassengerPDA", map.GridCoords);
            var myId = em.GetComponent<PdaComponent>(pda).ContainedId!.Value;
            ids.TryChangeFullName(myId, "Joshua Whitman");
            em.GetComponent<PdaComponent>(pda).OwnerName = "Joshua Whitman";
            var stolen = em.SpawnEntity("PassengerIDCard", map.GridCoords);
            ids.TryChangeFullName(stolen, "Someone Else");
            Assert.That(hands.TryPickupAnyHand(director, pda));
            Assert.That(hands.TryPickupAnyHand(director, stolen));

            var ent = (director, em.GetComponent<DirectorDisguiseComponent>(director));
            var humanoid = em.GetComponent<HumanoidAppearanceComponent>(director);
            var dnaBefore = em.GetComponent<DnaComponent>(director).DNA;
            var skinBefore = humanoid.SkinColor;

            // New random look.
            Assert.That(disguise.RandomLook(ent));
            var disguisedName = em.GetComponent<MetaDataComponent>(director).EntityName;
            Assert.That(disguisedName, Is.Not.EqualTo("Joshua Whitman"), "the name didn't change");
            Assert.That(humanoid.Species.Id, Is.EqualTo("Director"), "the disguise changed their race");
            Assert.That(em.GetComponent<DnaComponent>(director).DNA, Is.Not.EqualTo(dnaBefore), "the DNA didn't change");
            Assert.That(em.GetComponent<IdCardComponent>(myId).FullName, Is.EqualTo(disguisedName), "their ID didn't follow the new name");
            Assert.That(em.GetComponent<PdaComponent>(pda).OwnerName, Is.EqualTo(disguisedName), "their PDA didn't follow the new name");
            Assert.That(em.GetComponent<IdCardComponent>(stolen).FullName, Is.EqualTo("Someone Else"), "someone else's ID got renamed");

            // Another new look, then a name of their choice.
            Assert.That(disguise.RandomLook(ent));
            Assert.That(disguise.SetDisguiseName(ent, "  Mr [Nobody]  "));
            Assert.That(em.GetComponent<MetaDataComponent>(director).EntityName, Is.EqualTo("Mr Nobody"));
            Assert.That(em.GetComponent<IdCardComponent>(myId).FullName, Is.EqualTo("Mr Nobody"), "their ID didn't follow the chosen name");
            Assert.That(disguise.SetDisguiseName(ent, "   "), Is.False, "an empty name was accepted");

            // Always back to themselves: look, name, DNA, IDs.
            Assert.That(disguise.Revert(ent), "couldn't go back");
            Assert.That(em.GetComponent<MetaDataComponent>(director).EntityName, Is.EqualTo("Joshua Whitman"));
            Assert.That(em.GetComponent<DnaComponent>(director).DNA, Is.EqualTo(dnaBefore), "the DNA didn't go back");
            Assert.That(humanoid.SkinColor, Is.EqualTo(skinBefore), "the look didn't go back");
            Assert.That(em.GetComponent<IdCardComponent>(myId).FullName, Is.EqualTo("Joshua Whitman"), "their ID didn't go back");
            Assert.That(em.GetComponent<PdaComponent>(pda).OwnerName, Is.EqualTo("Joshua Whitman"), "their PDA didn't go back");
            Assert.That(em.GetComponent<IdCardComponent>(stolen).FullName, Is.EqualTo("Someone Else"));
            Assert.That(em.GetComponent<DirectorDisguiseComponent>(director).Disguised, Is.False);

            // Picking their own look: keeps the name, changes the look, still goes back (user, 2026-12-21).
            var picked = Color.FromHex("#3355AA");
            Assert.That(disguise.PickLook(ent, new DirectorDisguiseLookMessage(Sex.Female, "HumanHairAfro", Color.FromHex("#AA3300"),
                "FacialHairShaved", humanoid.SkinColor, picked)));
            Assert.That(em.GetComponent<MetaDataComponent>(director).EntityName, Is.EqualTo("Joshua Whitman"), "picking a look changed the name");
            Assert.That(humanoid.Sex, Is.EqualTo(Sex.Female));
            Assert.That(humanoid.EyeColor, Is.EqualTo(picked), "the picked eye colour didn't apply");
            Assert.That(humanoid.MarkingSet.Markings[Content.Shared.Humanoid.Markings.MarkingCategories.Hair][0].MarkingId, Is.EqualTo("HumanHairAfro"), "the picked hair didn't apply");
            Assert.That(em.GetComponent<DirectorDisguiseComponent>(director).Disguised, "a picked look doesn't count as disguised");
            Assert.That(em.GetComponent<DnaComponent>(director).DNA, Is.Not.EqualTo(dnaBefore), "a picked look kept their real DNA");
            Assert.That(disguise.Revert(ent));
            Assert.That(humanoid.SkinColor, Is.EqualTo(skinBefore));
            Assert.That(em.GetComponent<DnaComponent>(director).DNA, Is.EqualTo(dnaBefore));

            // And it still works after going back.
            Assert.That(disguise.RandomLook(ent));
            Assert.That(disguise.Revert(ent));
            Assert.That(em.GetComponent<MetaDataComponent>(director).EntityName, Is.EqualTo("Joshua Whitman"));
        });

        await pair.CleanReturnAsync();
    }

    // Coursers, Gen 3 Synths and Division Heads have the disguise too (user, 2026-12-24).
    [Test]
    public async Task CoursersSynthsAndHeadsHaveTheDisguise()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var disguise = em.System<DirectorDisguiseSystem>();
            var meta = em.System<MetaDataSystem>();
            var actions = em.System<Content.Shared.Actions.SharedActionsSystem>();
            int Buttons(EntityUid body) => actions.GetActions(body)
                .Count(a => em.GetComponent<MetaDataComponent>(a.Id).EntityPrototype?.ID == "ActionDirectorDisguise");

            EntityUid Head(string body)
            {
                var uid = em.SpawnEntity(body, map.GridCoords);
                foreach (var special in protos.Index<Content.Shared.Roles.JobPrototype>("InstituteDivisionHead").Special)
                {
                    if (special is Content.Server.Jobs.AddComponentSpecial)
                        special.AfterEquip(uid);
                }
                return uid;
            }

            foreach (var other in new[] { "MobHuman", "MobEscapedSynth", "MobInstituteHuman", "MobAugmentedHuman" })
                Assert.That(em.HasComponent<DirectorDisguiseComponent>(em.SpawnEntity(other, map.GridCoords)), Is.False, other);

            foreach (var (body, species) in new[]
                     {
                         (em.SpawnEntity("MobCourser", map.GridCoords), "Courser"),
                         (em.SpawnEntity("MobGen3Synth", map.GridCoords), "Gen3Synth"),
                         (Head("MobInstituteHuman"), "InstituteHuman"),
                         (Head("MobAugmentedHuman"), "AugmentedHuman"),
                         (Head("MobInstituteDirector"), "Director"),
                     })
            {
                em.System<SharedHumanoidAppearanceSystem>().LoadProfile(body,
                    Content.Shared.Preferences.HumanoidCharacterProfile.RandomWithSpecies(species));
                meta.SetEntityName(body, "Real Name");
                Assert.That(em.TryGetComponent<DirectorDisguiseComponent>(body, out var comp), $"{species} has no disguise");
                Assert.That(Buttons(body), Is.EqualTo(1), $"{species} needs exactly one disguise button");

                var ent = (body, comp!);
                Assert.That(disguise.RandomLook(ent), species);
                Assert.That(disguise.SetDisguiseName(ent, "Fake Name"), species);
                Assert.That(em.GetComponent<MetaDataComponent>(body).EntityName, Is.EqualTo("Fake Name"));
                Assert.That(em.GetComponent<HumanoidAppearanceComponent>(body).Species.Id, Is.EqualTo(species), "the disguise changed their race");
                Assert.That(disguise.InstituteName(body), Does.Contain("Real Name").And.Contain("Fake Name"), "the Institute lost track of them");

                Assert.That(disguise.Revert(ent), species);
                Assert.That(em.GetComponent<MetaDataComponent>(body).EntityName, Is.EqualTo("Real Name"));
                Assert.That(disguise.InstituteName(body), Is.EqualTo("Real Name"));
            }
        });

        await pair.CleanReturnAsync();
    }

    // A disguise can be saved and used again in any round (user, 2026-12-24).
    [Test]
    public async Task IdentitiesStaySaved()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var players = server.ResolveDependency<Robust.Server.Player.IPlayerManager>();
        var disguise = em.System<DirectorDisguiseSystem>();

        Entity<DirectorDisguiseComponent> Body(string mob, string species, string name)
        {
            var uid = em.SpawnEntity(mob, map.GridCoords);
            em.System<SharedHumanoidAppearanceSystem>().LoadProfile(uid,
                Content.Shared.Preferences.HumanoidCharacterProfile.RandomWithSpecies(species));
            em.System<MetaDataSystem>().SetEntityName(uid, name);
            players.SetAttachedEntity(pair.Player!, uid, true);
            return (uid, em.GetComponent<DirectorDisguiseComponent>(uid));
        }

        await server.WaitAssertion(() =>
        {
            var courser = Body("MobCourser", "Courser", "X9-99");
            var look = em.GetComponent<HumanoidAppearanceComponent>(courser);
            Assert.That(disguise.SaveIdentity(courser), Is.False, "their own look was saved as a disguise");

            var eyes = Color.FromHex("#3355AA");
            Assert.That(disguise.PickLook(courser, new DirectorDisguiseLookMessage(Sex.Female, "HumanHairAfro", Color.FromHex("#AA3300"),
                "FacialHairShaved", look.SkinColor, eyes) { Age = 41, Name = "Susan" }));
            var dna = em.GetComponent<DnaComponent>(courser).DNA;
            var skin = look.SkinColor;
            Assert.That(disguise.SaveIdentity(courser));
            Assert.That(disguise.SaveIdentity(courser), "saving again should replace it");
            Assert.That(disguise.SavedNames(courser), Is.EqualTo(new[] { "Susan" }));
            Assert.That(disguise.Revert(courser));

            // Read back from the file, like after a server restart, and used from another body.
            disguise.LoadIdentities();
            var synth = Body("MobGen3Synth", "Gen3Synth", "Someone");
            var synthLook = em.GetComponent<HumanoidAppearanceComponent>(synth);
            Assert.That(disguise.UseIdentity(synth, "Nobody"), Is.False);
            Assert.That(disguise.UseIdentity(synth, "Susan"));
            Assert.That(em.GetComponent<MetaDataComponent>(synth).EntityName, Is.EqualTo("Susan"));
            Assert.That(synthLook.Sex, Is.EqualTo(Sex.Female));
            Assert.That(synthLook.Age, Is.EqualTo(41));
            Assert.That(synthLook.EyeColor, Is.EqualTo(eyes));
            Assert.That(synthLook.SkinColor.ToHex(), Is.EqualTo(skin.ToHex()));
            Assert.That(synthLook.MarkingSet.Markings[Content.Shared.Humanoid.Markings.MarkingCategories.Hair][0].MarkingId, Is.EqualTo("HumanHairAfro"));
            Assert.That(em.GetComponent<DnaComponent>(synth).DNA, Is.EqualTo(dna), "the same identity needs the same DNA");
            Assert.That(disguise.InstituteName(synth), Does.Contain("Someone"));
            Assert.That(disguise.Revert(synth));
            Assert.That(em.GetComponent<MetaDataComponent>(synth).EntityName, Is.EqualTo("Someone"));

            // The list has a limit, and deleting makes room.
            for (var i = 2; i <= DirectorDisguiseSystem.MaxSaved; i++)
            {
                Assert.That(disguise.SetDisguiseName(synth, $"Person {i}"));
                Assert.That(disguise.SaveIdentity(synth), $"{i}");
            }
            Assert.That(disguise.SetDisguiseName(synth, "One Too Many"));
            Assert.That(disguise.SaveIdentity(synth), Is.False);
            Assert.That(disguise.DeleteIdentity(synth, "Susan"));
            Assert.That(disguise.SaveIdentity(synth));
            Assert.That(disguise.UseIdentity(synth, "Susan"), Is.False, "a deleted identity still works");
            foreach (var name in disguise.SavedNames(synth))
                disguise.DeleteIdentity(synth, name);
        });

        await pair.CleanReturnAsync();
    }

    // Nobody can disguise as a Director, not even with a saved identity (user, 2026-12-24).
    [Test]
    public async Task NobodyCanDisguiseAsADirector()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var players = server.ResolveDependency<Robust.Server.Player.IPlayerManager>();
        var disguise = em.System<DirectorDisguiseSystem>();

        Entity<DirectorDisguiseComponent> Body(string mob, string species, string name)
        {
            var uid = em.SpawnEntity(mob, map.GridCoords);
            em.System<SharedHumanoidAppearanceSystem>().LoadProfile(uid,
                Content.Shared.Preferences.HumanoidCharacterProfile.RandomWithSpecies(species));
            em.System<MetaDataSystem>().SetEntityName(uid, name);
            return (uid, em.GetComponent<DirectorDisguiseComponent>(uid));
        }

        string NameOf(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityName;

        DirectorDisguiseLookMessage LookOf(EntityUid uid, string name)
        {
            var look = em.GetComponent<HumanoidAppearanceComponent>(uid);
            var profile = DirectorDisguiseLook.From(look, look.Species, name);
            var a = profile.Appearance;
            return new DirectorDisguiseLookMessage(profile.Sex, a.HairStyleId, a.HairColor, a.FacialHairStyleId, a.SkinColor, a.EyeColor)
            {
                FacialHairColor = a.FacialHairColor,
                Markings = a.Markings.ToList(),
                Name = name,
            };
        }

        await server.WaitAssertion(() =>
        {
            var courser = Body("MobCourser", "Courser", "X9-99");
            players.SetAttachedEntity(pair.Player!, courser, true);
            var other = Body("MobGen3Synth", "Gen3Synth", "Susan");
            var synthLook = LookOf(other, "Susan");

            // Saved before the Director is in the round.
            Assert.That(disguise.RandomLook(courser));
            Assert.That(disguise.SetDisguiseName(courser, "Joshua Whitman"), "no Director is here yet");
            Assert.That(disguise.SaveIdentity(courser));

            // The Director joins late: the copy goes back to being themselves.
            var director = Body("MobInstituteDirector", "Director", "Joshua Whitman");
            disguise.UnmaskCopiesOf(director);
            Assert.That(NameOf(courser), Is.EqualTo("X9-99"), "someone kept the Director's name");
            Assert.That(courser.Comp.Disguised, Is.False);
            Assert.That(NameOf(director), Is.EqualTo("Joshua Whitman"), "the Director lost their own name");

            bool Listed(EntityUid uid) => disguise.CopyablePeople(courser).Any(p => p.Entity == em.GetNetEntity(uid));
            Assert.That(Listed(other), "other people can't be copied any more");
            Assert.That(Listed(director), Is.False, "the Director can be copied");

            foreach (var name in new[] { "Joshua Whitman", " joshua  WHITMAN ", "Joshua-Whitman.", "Director Joshua Whitman", "JoshuaWhitman" })
            {
                Assert.That(disguise.SetDisguiseName(courser, name), Is.False, name);
                synthLook.Name = name;
                Assert.That(disguise.PickLook(courser, synthLook), Is.False, name);
            }
            Assert.That(disguise.UseIdentity(courser, "Joshua Whitman"), Is.False, "the saved copy still works");
            Assert.That(disguise.PickLook(courser, LookOf(director, "Somebody Else")), Is.False, "the Director's face still works");
            Assert.That(NameOf(courser), Is.EqualTo("X9-99"), "a refused disguise changed them anyway");
            Assert.That(courser.Comp.Disguised, Is.False, "a refused disguise counts as disguised");

            // Everyone else's name and face still work.
            foreach (var name in new[] { "Joshua", "Whitman", "Joshua Whitmanson" })
                Assert.That(disguise.SetDisguiseName(courser, name), name);
            synthLook.Name = "Susan";
            Assert.That(disguise.PickLook(courser, synthLook));
            Assert.That(NameOf(courser), Is.EqualTo("Susan"));

            // A new name alone doesn't make the Director's face free to copy. In another face they are listed like anyone,
            // and their real name and face stay theirs.
            var mine = LookOf(director, "Somebody Else");
            Assert.That(disguise.SetDisguiseName(director, "Bob"));
            Assert.That(Listed(director), Is.False);
            Assert.That(disguise.RandomLook(director));
            Assert.That(Listed(director), "a disguised Director stands out by missing from the list");
            Assert.That(disguise.SetDisguiseName(courser, "Joshua Whitman"), Is.False);
            Assert.That(disguise.PickLook(courser, mine), Is.False);

            // Any face, not only this one: worn openly, and while the Director looks like someone else.
            for (var i = 0; i < 60; i++)
            {
                var another = Body("MobInstituteDirector", "Director", $"Number {i}");
                var face = LookOf(another, "Somebody Else");
                Assert.That(disguise.PickLook(courser, face), Is.False, $"{i}: worn openly");
                Assert.That(disguise.RandomLook(another));
                Assert.That(disguise.PickLook(courser, face), Is.False, $"{i}: while disguised");
                em.DeleteEntity(another);
            }

            // The Director can use their own name, but not another Director's.
            Assert.That(disguise.SetDisguiseName(director, "Joshua Whitman"));
            Assert.That(disguise.Revert(director));
            Assert.That(Listed(director), Is.False);
            var second = Body("MobInstituteDirector", "Director", "Ada Vale");
            Assert.That(disguise.SetDisguiseName(second, "Joshua Whitman"), Is.False);

            // Going back always works, and the name is free again without the Director.
            Assert.That(disguise.Revert(courser));
            Assert.That(NameOf(courser), Is.EqualTo("X9-99"));
            em.DeleteEntity(director);
            Assert.That(disguise.UseIdentity(courser, "Joshua Whitman"));
            disguise.DeleteIdentity(courser, "Joshua Whitman");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Any accent they like, put on with the rest of the disguise, and off again when they go back to themselves
    /// (user, 2026-12-28).
    /// </summary>
    [Test]
    public async Task TheyCanPutOnAnyAccent()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var disguise = em.System<DirectorDisguiseSystem>();
            var director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            em.System<SharedHumanoidAppearanceSystem>().LoadProfile(director,
                Content.Shared.Preferences.HumanoidCharacterProfile.RandomWithSpecies("Director"));
            em.System<MetaDataSystem>().SetEntityName(director, "Joshua Whitman");
            var ent = (director, em.GetComponent<DirectorDisguiseComponent>(director));

            // Every accent in the list is offered, plain speech first, and each one really exists.
            var offered = disguise.Accents();
            Assert.That(offered, Is.Not.Empty, "no accents to pick from");
            Assert.Multiple(() =>
            {
                foreach (var accent in offered)
                {
                    Assert.That(protos.HasIndex<ReclamationAccentPrototype>(accent.Id), $"{accent.Id} is not an accent");
                    Assert.That(accent.Name, Is.Not.Empty, $"{accent.Id} has no name");
                }
            });
            Assert.That(offered.Count, Is.EqualTo(offered.Select(a => a.Id).Distinct().Count()), "an accent is listed twice");

            // Put one on, swap it for another, and only the new one sticks.
            disguise.SetAccent(ent, "ReclamationAccentRussian");
            Assert.That(em.HasComponent<RussianAccentComponent>(director), "no Russian accent");
            Assert.That(ent.Item2.Accent, Is.EqualTo("ReclamationAccentRussian"));

            disguise.SetAccent(ent, "ReclamationAccentPirate");
            Assert.That(em.HasComponent<PirateAccentComponent>(director), "no pirate accent");
            Assert.That(em.HasComponent<RussianAccentComponent>(director), Is.False, "the old accent stayed on");

            // Plain speech takes it off and leaves nothing behind.
            disguise.SetAccent(ent, "ReclamationAccentNone");
            Assert.That(em.HasComponent<PirateAccentComponent>(director), Is.False, "the accent stayed on");
            Assert.That(ent.Item2.Accent, Is.Null, "plain speech is not an accent to wear");

            // Going back to their own face drops the accent too.
            disguise.SetAccent(ent, "ReclamationAccentFrench");
            Assert.That(disguise.RandomLook(ent), "a new look");
            Assert.That(disguise.Revert(ent), "back to themselves");
            Assert.That(em.HasComponent<FrenchAccentComponent>(director), Is.False, "the accent survived the revert");
            Assert.That(ent.Item2.Accent, Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}
