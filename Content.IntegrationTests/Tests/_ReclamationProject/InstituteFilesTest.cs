using System.Collections.Generic;
using System.Linq;
using Content.Client._Misfits.Holotape;
using Content.Server._Misfits.Holotape;
using Content.Server._ReclamationProject.Institute.Files;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared._Misfits.Holotape;
using Content.Shared._ReclamationProject.Institute.Files;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Mind;
using Content.Shared.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - Institute computer, the shared files and their log (user, 2026-12-23).</summary>
[TestFixture]
public sealed class InstituteFilesTest
{
    private static EntityUid Staff(IEntityManager em, string mob, string job, EntityCoordinates at)
    {
        var body = em.SpawnEntity(mob, at);
        var minds = em.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind, body);
        em.EnsureComponent<InstituteMemberComponent>(mind).Job = job;
        return body;
    }

    [Test]
    public async Task EveryoneWritesHeadsDeleteAndTheLogKeepsItAll()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var files = em.System<InstituteFilesSystem>();
            var database = em.System<TerminalDatabaseSystem>();
            var computer = em.SpawnEntity("InstituteComputer", map.GridCoords);
            var second = em.SpawnEntity("InstituteComputer", map.GridCoords);
            var ordinary = em.SpawnEntity("N14ComputerTerminalNew", map.GridCoords);
            var tablet = em.SpawnEntity("InstituteScientistTablet", map.GridCoords);
            var scientist = Staff(em, "MobInstituteHuman", "InstituteScientist", map.GridCoords);
            var head = Staff(em, "MobInstituteHuman", InstituteUplinkSystem.DivisionHead, map.GridCoords);
            var director = Staff(em, "MobInstituteDirector", "Wastelander", map.GridCoords);
            var outsider = Staff(em, "MobHuman", "Wastelander", map.GridCoords);

            void Send<T>(EntityUid device, EntityUid who, T message) where T : BoundUserInterfaceMessage
            {
                message.Actor = who;
                em.EventBus.RaiseLocalEvent(device, message);
            }
            TerminalDatabaseState See(EntityUid device, EntityUid who, Guid? doc = null) => database.BuildState(device, who, doc);

            // Who gets in.
            Assert.That(See(computer, outsider).CanRead, Is.False, "an outsider can read the Institute's files");
            var open = new ActivatableUIOpenAttemptEvent(outsider);
            em.EventBus.RaiseLocalEvent(computer, open);
            Assert.That(open.Cancelled, "an outsider can open the Institute computer");
            Assert.That(See(ordinary, scientist).DatabaseId, Is.Not.EqualTo(InstituteFilesSystem.Database), "an ordinary terminal opens the Institute's files");
            Assert.That(See(computer, scientist).Institute);
            Assert.That(files.CanManage(scientist), Is.False);
            Assert.That(files.CanManage(head) && files.CanManage(director), "a Head or the Director race can't manage the files");

            // A scientist writes; the other computer and the tablet show it.
            var before = files.Entries.Count;
            Send(computer, outsider, new CreateDatabaseFolderMessage(null, "Outsider folder", false));
            Assert.That(files.Entries.Count, Is.EqualTo(before), "an outsider made a folder");
            Send(computer, scientist, new CreateDatabaseFolderMessage(null, "Test subjects", false));
            var folder = See(second, scientist).Folders.Single(f => f.Name == "Test subjects");
            Send(computer, scientist, new CreateDatabaseDocumentMessage(folder.FolderId, null, "Pandora", "first text", false));
            DatabaseDocumentSummary Doc(EntityUid device, EntityUid who) => See(device, who).Folders.Single(f => f.FolderId == folder.FolderId).Documents.Single();
            var doc = Doc(tablet, scientist).DocumentId;
            Send(tablet, scientist, new EditDatabaseDocumentMessage(doc, "second text"));
            Assert.That(See(second, scientist, doc).OpenDocument!.Body, Is.EqualTo("second text"));

            // Going back keeps every version.
            Send(computer, scientist, new RollbackDatabaseDocumentMessage(doc, 1));
            var viewed = See(computer, scientist, doc).OpenDocument!;
            Assert.That(viewed.Body, Is.EqualTo("first text"));
            Assert.That(viewed.Revisions, Has.Count.EqualTo(3), "going back to an old version threw one away");

            // Only the Director and Heads protect, delete and erase.
            Send(computer, scientist, new CreateDatabaseFolderMessage(null, "Locked by a scientist", true));
            Assert.That(See(computer, scientist).Folders.Any(f => f.Name == "Locked by a scientist"), Is.False);
            Send(computer, scientist, new DeleteDatabaseDocumentMessage(doc));
            Send(computer, scientist, new PermanentDeleteDatabaseEntryMessage(null, null, null, doc));
            Assert.That(Doc(computer, scientist).Deleted, Is.False, "a scientist deleted a document");
            Send(computer, director, new DeleteDatabaseDocumentMessage(doc));
            Assert.That(Doc(computer, head).Deleted, "the Director couldn't delete a document");
            Send(computer, head, new PermanentDeleteDatabaseEntryMessage(null, null, null, doc));
            Assert.That(See(computer, head).Folders.Single(f => f.FolderId == folder.FolderId).Documents, Is.Empty);

            // The log has every step and still has the text, also after reading it back from the saved file.
            files.LoadLog();
            var mine = files.Entries.Where(e => e.Path.Contains("Test subjects")).ToList();
            Assert.That(mine.Select(e => e.Action), Is.EqualTo(new[]
            {
                InstituteFileAction.FolderMade, InstituteFileAction.DocumentMade, InstituteFileAction.Edited,
                InstituteFileAction.Undone, InstituteFileAction.Deleted, InstituteFileAction.Erased,
            }));
            Assert.That(mine[2].Text, Is.EqualTo("second text"));
            Assert.That(mine[2].Path, Is.EqualTo("Test subjects / Pandora"));
            Assert.That(mine[5].Path, Is.EqualTo("Test subjects / Pandora"), "erasing loses the name in the log");

            // Someone else's locked tablet stays shut.
            var tabletLock = em.GetComponent<InstituteTabletLockComponent>(tablet);
            tabletLock.Owned = true;
            Assert.That(See(tablet, scientist).CanRead, Is.False, "a locked tablet shows the files");
            tabletLock.UnlockedFor = scientist;
            Assert.That(See(tablet, scientist).CanRead);
            Assert.That(See(tablet, head).CanRead, Is.False);

            Send(computer, head, new PermanentDeleteDatabaseEntryMessage(folder.FolderId, null, null, null));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryInstituteTabletHasTheFiles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var protos = server.ResolveDependency<IPrototypeManager>();
            var factory = server.ResolveDependency<IComponentFactory>();
            var em = server.ResolveDependency<IEntityManager>();
            var ui = em.System<SharedUserInterfaceSystem>();
            var tablets = protos.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.TryGetComponent<InstituteTabletLockComponent>(out _, factory)).ToList();
            Assert.That(tablets, Has.Count.GreaterThan(10));
            var missing = new List<string>();
            foreach (var proto in tablets)
            {
                var tablet = em.SpawnEntity(proto.ID, MapCoordinates.Nullspace);
                if (!em.HasComponent<InstituteFilesComponent>(tablet) || !em.HasComponent<TerminalDatabaseAccessComponent>(tablet) ||
                    !ui.HasUi(tablet, HolotapeUiKey.Key))
                    missing.Add(proto.ID);
                em.DeleteEntity(tablet);
            }
            Assert.That(missing, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheWindowShowsFilesAndLog()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var window = new HolotapeWindow();
            var asked = 0;
            window.OnRequestInstituteLog += () => asked++;
            var folders = new List<DatabaseFolderSummary>();
            var head = new TerminalDatabaseState("institute-files", "Institute Files", "#8FE8FF", true, true, true, true, "HEADS ONLY", folders, institute: true);
            var staff = new TerminalDatabaseState("institute-files", "Institute Files", "#8FE8FF", true, true, true, false, "HEADS ONLY", folders, institute: true);

            window.UpdateInstitute(head);
            window.UpdateDatabase(head);
            Assert.That(window.DatabasePanel.Visible, "it doesn't open on the files");
            Assert.That(window.InstituteLogTab.Visible, "a Head has no log tab");

            window.ShowInstituteLog(true);
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(window.DatabasePanel.Visible, Is.False);
            window.SetInstituteLog(Enum.GetValues<InstituteFileAction>()
                .Select((a, i) => new InstituteFileLogEntry(i, DateTime.UtcNow, 1, "Someone", a, "Folder / Document", i % 2 == 0)).ToList());
            Assert.That(window.InstituteLogLines, Has.Length.EqualTo(Enum.GetValues<InstituteFileAction>().Length));
            Assert.That(window.InstituteLogLines, Has.None.Contains("institute-files-"), "a line has missing text");
            window.SetInstituteLogText(0, "[bold]written[/bold]");
            // A refresh while reading the log doesn't throw you out of it.
            window.UpdateInstitute(head);
            window.UpdateDatabase(head);
            Assert.That(window.DatabasePanel.Visible, Is.False);

            window.UpdateInstitute(staff);
            window.UpdateDatabase(staff);
            Assert.That(window.InstituteLogTab.Visible, Is.False, "everyone gets the log tab");
            Assert.That(window.DatabasePanel.Visible);
            window.Orphan();
        });
        await pair.CleanReturnAsync();
    }
}
