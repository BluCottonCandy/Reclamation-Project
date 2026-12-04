using Content.Server._Misfits.LoadoutKit;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared.Clothing.Loadouts.Systems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using System.Collections.Generic;
using System.Linq;
using Content.Server.Database;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Preferences;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Log;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Preferences
{
    [TestFixture]
    public sealed class ServerDbSqliteTests
    {
        [TestPrototypes]
        private const string Prototypes = @"
- type: dataset
  id: sqlite_test_names_first_male
  values:
  - Aaden

- type: dataset
  id: sqlite_test_names_first_female
  values:
  - Aaliyah

- type: dataset
  id: sqlite_test_names_last
  values:
  - Ackerley";

        private static HumanoidCharacterProfile CharlieCharlieson()
        {
            return new HumanoidCharacterProfile
            {
                Name = "Charlie Charlieson",
                FlavorText = "The biggest boy around.",
                Species = "Human",
                Customspeciename = "",
                Age = 21,
                Appearance = new(
                    "Afro",
                    Color.Aqua,
                    "Shaved",
                    Color.Aquamarine,
                    Color.Azure,
                    Color.Beige,
                    new List<Marking>()),
            };
        }

        private static ServerDbSqlite GetDb(RobustIntegrationTest.ServerIntegrationInstance server)
        {
            var cfg = server.ResolveDependency<IConfigurationManager>();
            var opsLog = server.ResolveDependency<ILogManager>().GetSawmill("db.ops");
            var builder = new DbContextOptionsBuilder<SqliteServerDbContext>();
            var conn = new SqliteConnection("Data Source=:memory:");
            conn.Open();
            builder.UseSqlite(conn);
            return new ServerDbSqlite(() => builder.Options, true, cfg, true, opsLog);
        }

        [Test]
        public async Task TestUserDoesNotExist()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            // Database should be empty so a new GUID should do it.
            Assert.That(await db.GetPlayerPreferencesAsync(NewUserId()), Is.Null);

            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestInitPrefs()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            var username = new NetUserId(new Guid("640bd619-fc8d-4fe2-bf3c-4a5fb17d6ddd"));
            const int slot = 0;
            var originalProfile = CharlieCharlieson();
            await db.InitPrefsAsync(username, originalProfile);
            var prefs = await db.GetPlayerPreferencesAsync(username);
            Assert.That(prefs.Characters.Single(p => p.Key == slot).Value.MemberwiseEquals(originalProfile));
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestDeleteCharacter()
        {
            var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var db = GetDb(server);
            var username = new NetUserId(new Guid("640bd619-fc8d-4fe2-bf3c-4a5fb17d6ddd"));
            await db.InitPrefsAsync(username, new HumanoidCharacterProfile());
            await db.SaveCharacterSlotAsync(username, CharlieCharlieson(), 1);
            await db.SaveSelectedCharacterIndexAsync(username, 1);
            await db.SaveCharacterSlotAsync(username, null, 1);
            var prefs = await db.GetPlayerPreferencesAsync(username);
            Assert.That(!prefs.Characters.Any(p => p.Key != 0));
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestMissingSelectedSlotIsRepairedAndPersisted()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            var user = NewUserId();
            await db.InitPrefsAsync(user, CharlieCharlieson());
            await db.SaveCharacterSlotAsync(user, new HumanoidCharacterProfile(), 3);
            await db.SaveSelectedCharacterIndexAsync(user, 2);

            var prefs = await db.GetPlayerPreferencesAsync(user);
            Assert.That(prefs!.SelectedCharacterIndex, Is.Zero);
            Assert.That(prefs.Characters.Keys, Is.EquivalentTo(new[] { 0, 3 }));
            Assert.That(prefs.SelectedCharacter.Name, Is.EqualTo("Charlie Charlieson"));
            var reloaded = await db.GetPlayerPreferencesAsync(user);
            Assert.That(reloaded!.SelectedCharacterIndex, Is.Zero);
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestEmptyExistingPreferencesAreRepaired()
        {
            var pair = await PoolManager.GetServerClient();
            var db = GetDb(pair.Server);
            var user = NewUserId();
            await db.InitPrefsAsync(user, CharlieCharlieson());
            await db.SaveCharacterSlotAsync(user, null, 0);
            var prefs = await db.GetPlayerPreferencesAsync(user);
            Assert.That(prefs, Is.Not.Null);
            Assert.That(prefs!.Characters.Keys, Is.EquivalentTo(new[] { 0 }));
            Assert.That(prefs.SelectedCharacter, Is.TypeOf<HumanoidCharacterProfile>());
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestNoPendingDatabaseChanges()
        {
            var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var db = GetDb(server);
            Assert.That(async () => await db.HasPendingModelChanges(), Is.False,
                "The database has pending model changes. Add a new migration to apply them. See https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations");
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task FactionSheetPersistsPerRoleAndChecksTheSpawnRank()
        {
            await using var pair = await PoolManager.GetServerClient();
            var map = await pair.CreateTestMap();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var entities = pair.Server.ResolveDependency<IEntityManager>();
            var db = GetDb(pair.Server);
            var user = NewUserId();
            const string knight = "BoSKnight";
            const string helmet = "N14ClothingHeadHatBrotherhoodHelmet";
            var profile = CharlieCharlieson().WithRoleLoadout(knight, new[]
            {
                new LoadoutPreference("LoadoutReclamationPlushieLizard", customName: "Lucky") { Selected = true },
            }, prototypes).WithRoleGear(knight, new()
            {
                new("Primary", "N14WeaponShotgunNeosteadBoS"), // requires head knight
                new("Helmet", helmet),
            });
            await db.InitPrefsAsync(user, profile);
            var preferences = await db.GetPlayerPreferencesAsync(user);
            var loaded = (HumanoidCharacterProfile)preferences!.SelectedCharacter;
            Assert.That(loaded.RoleGear(knight), Is.EqualTo(profile.RoleGear(knight)));
            Assert.That(loaded.HasRoleLoadout("NCRCadet"), Is.False);
            var pointPick = loaded.RoleLoadouts(knight, prototypes).Single();
            Assert.That(pointPick.Selected, Is.True);
            Assert.That(pointPick.CustomName, Is.EqualTo("Lucky"));

            await pair.Server.WaitAssertion(() =>
            {
                var wearer = entities.SpawnEntity("MobHuman", map.GridCoords);
                var inventory = entities.System<InventorySystem>();
                var times = new Dictionary<string, TimeSpan>();
                var catalog = LoadoutKitPrototype.ForJob(prototypes, knight)!;
                Assert.That(catalog.Allows(knight, "Primary", "N14WeaponShotgunNeosteadBoS", playtime: times), Is.False);
                entities.System<LoadoutKitSystem>().ApplyKit(wearer, knight, loaded, times);
                Assert.That(inventory.TryGetSlotEntity(wearer, "head", out var equipped), Is.True);
                Assert.That(entities.GetComponent<MetaDataComponent>(equipped!.Value).EntityPrototype?.ID, Is.EqualTo(helmet));
                Assert.That(inventory.TryGetSlotEntity(wearer, "suitstorage", out _), Is.False);
                entities.DeleteEntity(wearer);
            });
            await pair.CleanReturnAsync();
        }

        private static NetUserId NewUserId()
        {
            return new(Guid.NewGuid());
        }
    }
}
