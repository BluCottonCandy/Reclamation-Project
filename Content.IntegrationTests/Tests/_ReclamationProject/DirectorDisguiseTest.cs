using Content.Server._ReclamationProject.Institute.Director;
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
}
