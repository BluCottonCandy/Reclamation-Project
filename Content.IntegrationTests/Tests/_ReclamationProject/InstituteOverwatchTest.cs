using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Chat.Systems;
using Content.Server.Radio.Components;
using Content.Server.Radio.EntitySystems;
using Content.Shared._ReclamationProject.Institute;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Chat;
using Content.Shared.Mind;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Institute Overwatch: every Institute uplink gets the Overwatch button. While the window is
/// open, the viewer's log picks up what Gen 3 Synths, Coursers and Augmented Humans hear (talking, whispers, radio),
/// with who heard it and who said it. The log is kept while the window is closed, the Director is never listed or
/// listened through, the viewer can watch one person (or themselves) to narrow the log down without losing the rest,
/// and the person being watched gets nothing that tells them.
/// </summary>
[TestFixture]
public sealed class InstituteOverwatchTest
{
    [Test]
    public async Task OverwatchHearsWhatTheSynthsHear()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var session = pair.Player!;
        EntityUid synth = default, synth2 = default, director = default, talker = default, far = default, member = default, implant = default;
        IReadOnlyList<string> Log() => em.System<InstituteOverwatchSystem>().GetLog(implant);

        await server.WaitAssertion(() =>
        {
            member = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(session, member);
            implant = em.System<InstituteUplinkSystem>().GiveUplink(member, 0)!.Value;
            Assert.That(em.GetComponent<InstituteOverwatchComponent>(implant).Action, Is.Not.Null,
                "an Institute uplink has no Overwatch button");

            synth = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            synth2 = em.SpawnEntity("MobGen3Synth", map.GridCoords.Offset(new Vector2(0, 80)));
            director = em.SpawnEntity("MobGen3Synth", map.GridCoords.Offset(new Vector2(-40, 0)));
            talker = em.SpawnEntity("MobHuman", map.GridCoords); // the test map is one tile
            far = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(40, 0)));
            var meta = em.System<MetaDataSystem>();
            meta.SetEntityName(synth, "X6-88");
            meta.SetEntityName(synth2, "Z2-47");
            meta.SetEntityName(director, "Father");
            meta.SetEntityName(talker, "Bob");
            meta.SetEntityName(far, "Faraway Fred");

            // Make "Father" the Institute Director, and the viewer a Division Head (heads read the log freely).
            var minds = em.System<SharedMindSystem>();
            var viewerMind = minds.CreateMind(null);
            minds.TransferTo(viewerMind, member);
            em.EnsureComponent<InstituteMemberComponent>(viewerMind).Job = InstituteUplinkSystem.DivisionHead;
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind, director);
            em.EnsureComponent<InstituteMemberComponent>(mind).Job = InstituteUplinkSystem.Director;

            var radio = em.EnsureComponent<ActiveRadioComponent>(synth);
            radio.Channels.Add("CentCom");
        });
        await pair.RunTicksSync(5);

        // Window closed: it's still noted down (user, 2026-12-19).
        await server.WaitAssertion(() =>
        {
            em.System<ChatSystem>().TrySendInGameICMessage(talker, "said while nobody looks", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            em.EventBus.RaiseLocalEvent(implant, new OpenInstituteOverwatchEvent { Performer = member });
            Assert.That(em.System<UserInterfaceSystem>().IsUiOpen(implant, InstituteOverwatchUiKey.Key), "the window didn't open");
            Assert.That(string.Join("\n", Log()), Does.Contain("nobody looks"), "the log missed what was said while the window was closed");

            var chat = em.System<ChatSystem>();
            chat.TrySendInGameICMessage(talker, "the eagle has landed", InGameICChatType.Speak, false);
            chat.TrySendInGameICMessage(talker, "quiet words", InGameICChatType.Whisper, false);
            chat.TrySendInGameICMessage(far, "nobody can hear this", InGameICChatType.Speak, false);
            em.System<RadioSystem>().SendRadioMessage(talker, "radio words", "CentCom", talker);
            chat.TrySendInGameICMessage(director, "the director speaks", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var lines = Log();
            var all = string.Join("\n", lines);
            Assert.That(lines.Any(l => l.Contains("X6-88") && l.Contains("eagle has landed")), // "via A, B" order varies
                "talking near the synth isn't in the log:\n" + all);
            Assert.That(lines.Any(l => l.Contains("whispers") && l.Contains("uiet words")),
                "a whisper next to the synth isn't in the log:\n" + all);
            Assert.That(lines.Any(l => l.Contains("CentCom") && l.Contains("adio words")),
                "radio the synth hears isn't in the log:\n" + all);
            Assert.That(all, Does.Not.Contain("can hear this"), "something said far away got in the log");
            Assert.That(all, Does.Not.Contain("director speaks"), "Overwatch listened through the Director");
        });

        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            var comp = em.GetComponent<InstituteOverwatchComponent>(implant);
            Assert.That(overwatch.SetWatching((implant, comp), director), Is.False, "the Director can be watched");
            Assert.That(overwatch.SetWatching((implant, comp), member), Is.True, "you can't watch yourself");

            // Watching Z2-47 (far away): only what Z2-47 hears, and Z2-47 gets nothing added.
            var before = em.GetComponents(synth2).Select(c => c.GetType()).ToHashSet();
            Assert.That(overwatch.SetWatching((implant, comp), synth2), Is.True, "can't watch a synth");
            var after = em.GetComponents(synth2).Select(c => c.GetType()).ToHashSet();
            Assert.That(after.Except(before), Is.Empty, "watching someone put something on them");
            Assert.That(string.Join("\n", Log()), Does.Not.Contain("eagle has landed"), "watching Z2-47 still shows what X6-88 heard");

            // Fred walks over to Z2-47.
            var xform = em.System<SharedTransformSystem>();
            xform.SetMapCoordinates(far, xform.GetMapCoordinates(synth2));
            var chat = em.System<ChatSystem>();
            chat.TrySendInGameICMessage(talker, "near the first synth", InGameICChatType.Speak, false);
            chat.TrySendInGameICMessage(far, "near the second synth", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            var all = string.Join("\n", Log());
            Assert.That(all, Does.Contain("ear the second synth"), "watching Z2-47 doesn't show what they hear:\n" + all);
            Assert.That(all, Does.Not.Contain("ear the first synth"), "watching Z2-47 still shows what X6-88 hears:\n" + all);
        });

        // Back to everyone: nothing was lost. Closing the window keeps the log too.
        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            Assert.That(overwatch.SetWatching((implant, em.GetComponent<InstituteOverwatchComponent>(implant)), null), Is.True);
            var all = string.Join("\n", Log());
            Assert.That(all, Does.Contain("eagle has landed"), "going back to everyone lost the old lines:\n" + all);
            Assert.That(all, Does.Contain("ear the first synth"), "going back to everyone lost what X6-88 heard while watching Z2-47:\n" + all);
            em.System<UserInterfaceSystem>().CloseUi(implant, InstituteOverwatchUiKey.Key);
            Assert.That(all, Is.EqualTo(string.Join("\n", Log())), "closing the window changed the log");
            Assert.That(em.GetComponent<InstituteOverwatchComponent>(implant).Watching, Is.Null, "still watching after closing");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// #Reclamation Project - only the Director, Division Heads, the Elite Courser and the SRB Handler read the log freely. Anyone else asks (with a reason), a head
    /// approves (or denies, or takes it back later). People tracked only through an Advanced augment get their own section.
    /// </summary>
    [Test]
    public async Task OnlyHeadsHearWithoutApproval()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid scientist = default, head = default, sciImplant = default, headImplant = default, sciMind = default, talker = default;

        await server.WaitAssertion(() =>
        {
            var uplink = em.System<InstituteUplinkSystem>();
            var minds = em.System<SharedMindSystem>();
            scientist = em.SpawnEntity("MobHuman", map.GridCoords);
            head = em.SpawnEntity("MobHuman", map.GridCoords);
            sciImplant = uplink.GiveUplink(scientist, 0)!.Value;
            headImplant = uplink.GiveUplink(head, 0)!.Value;
            sciMind = minds.CreateMind(null);
            minds.TransferTo(sciMind, scientist);
            em.EnsureComponent<InstituteMemberComponent>(sciMind).Job = "InstituteScientist";
            var headMind = minds.CreateMind(null);
            minds.TransferTo(headMind, head);
            em.EnsureComponent<InstituteMemberComponent>(headMind).Job = InstituteUplinkSystem.DivisionHead;
            em.SpawnEntity("MobGen3Synth", map.GridCoords);
            talker = em.SpawnEntity("MobHuman", map.GridCoords);

            var overwatch = em.System<InstituteOverwatchSystem>();
            var sci = (sciImplant, em.GetComponent<InstituteOverwatchComponent>(sciImplant));
            var hd = (headImplant, em.GetComponent<InstituteOverwatchComponent>(headImplant));
            Assert.That(overwatch.CanHear(hd), "a Division Head can't read the log");
            Assert.That(overwatch.CanHear(sci), Is.False, "a scientist reads the log without approval");
            Assert.That(overwatch.DecideAccess(sci, sciMind, true), Is.False, "a scientist can approve access");
            // Locked out: no camera at all, not even on themselves (user, 2026-12-21).
            Assert.That(overwatch.SetWatching(sci, scientist), Is.False, "a locked-out scientist can use the camera");

            // #Reclamation Project - the Secretary and Adjudicator now have to ask like everyone else (user, 2026-12-21).
            var secretary = em.SpawnEntity("MobHuman", map.GridCoords);
            var secImplant = uplink.GiveUplink(secretary, 0)!.Value;
            var secMind = minds.CreateMind(null);
            minds.TransferTo(secMind, secretary);
            em.EnsureComponent<InstituteMemberComponent>(secMind).Job = InstituteUplinkSystem.Secretary;
            var sec = (secImplant, em.GetComponent<InstituteOverwatchComponent>(secImplant));
            Assert.That(overwatch.CanHear(sec), Is.False, "the Secretary reads the log without asking");
            Assert.That(overwatch.IsHead(sec), Is.False, "the Secretary can answer requests");

            var adjudicator = em.SpawnEntity("MobHuman", map.GridCoords);
            var adjImplant = uplink.GiveUplink(adjudicator, 0)!.Value;
            var adjMind = minds.CreateMind(null);
            minds.TransferTo(adjMind, adjudicator);
            em.EnsureComponent<InstituteMemberComponent>(adjMind).Job = InstituteUplinkSystem.Adjudicator;
            var adj = (adjImplant, em.GetComponent<InstituteOverwatchComponent>(adjImplant));
            Assert.That(overwatch.CanHear(adj), Is.False, "the Adjudicator reads the log without asking");
            Assert.That(overwatch.IsHead(adj), Is.False, "the Adjudicator can answer requests");

            // The SRB Handler (senior SRB job) reads the log freely, but doesn't answer requests. Plain Coursers don't.
            foreach (var (job, free) in new[] { (InstituteUplinkSystem.SRBHandler, true), (InstituteUplinkSystem.LeadCourser, false), (InstituteUplinkSystem.Courser, false) })
            {
                var body = em.SpawnEntity("MobHuman", map.GridCoords);
                var imp = uplink.GiveUplink(body, 0)!.Value;
                var m = minds.CreateMind(null);
                minds.TransferTo(m, body);
                em.EnsureComponent<InstituteMemberComponent>(m).Job = job;
                var ow = (imp, em.GetComponent<InstituteOverwatchComponent>(imp));
                Assert.That(overwatch.CanHear(ow), Is.EqualTo(free), $"{job}: wrong free access");
                Assert.That(overwatch.IsHead(ow), Is.False, $"{job} can answer requests");
            }

            // Elite Coursers read the log freely, but don't answer requests.
            var elite = em.SpawnEntity("MobHuman", map.GridCoords);
            var eliteImplant = uplink.GiveUplink(elite, 0)!.Value;
            var eliteMind = minds.CreateMind(null);
            minds.TransferTo(eliteMind, elite);
            em.EnsureComponent<InstituteMemberComponent>(eliteMind).Job = InstituteUplinkSystem.X9;
            var el = (eliteImplant, em.GetComponent<InstituteOverwatchComponent>(eliteImplant));
            Assert.That(overwatch.CanHear(el), "an elite Courser can't read the log");
            Assert.That(overwatch.IsHead(el), Is.False, "an elite Courser can answer requests");

            em.EventBus.RaiseLocalEvent(sciImplant, new OpenInstituteOverwatchEvent { Performer = scientist });
            em.System<ChatSystem>().TrySendInGameICMessage(talker, "locked words", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            var sci = (sciImplant, em.GetComponent<InstituteOverwatchComponent>(sciImplant));
            var hd = (headImplant, em.GetComponent<InstituteOverwatchComponent>(headImplant));
            Assert.That(overwatch.GetLog(sciImplant), Is.Empty, "an unapproved scientist's log noted something");

            Assert.That(overwatch.RequestAccess(sci, "   "), Is.False, "asked without saying why");
            Assert.That(overwatch.RequestAccess(sci, "Tracking a runaway synth"), "can't ask for access");
            Assert.That(overwatch.RequestAccess(sci, "again"), Is.False, "asked twice");
            Assert.That(overwatch.DecideAccess(hd, sciMind, true), "the head can't approve");
            Assert.That(overwatch.CanHear(sci), "approved, but still locked");
            em.System<ChatSystem>().TrySendInGameICMessage(talker, "approved words", InGameICChatType.Speak, false);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var overwatch = em.System<InstituteOverwatchSystem>();
            var sci = (sciImplant, em.GetComponent<InstituteOverwatchComponent>(sciImplant));
            var hd = (headImplant, em.GetComponent<InstituteOverwatchComponent>(headImplant));
            Assert.That(string.Join("\n", overwatch.GetLog(sciImplant)), Does.Contain("pproved words"), "approved, but the log is empty");

            Assert.That(overwatch.DecideAccess(hd, sciMind, false), "the head can't take access back");
            Assert.That(overwatch.CanHear(sci), Is.False, "revoked, but still hears");
            Assert.That(overwatch.GetLog(sciImplant), Is.Empty, "revoked, but the log was kept");

            // Ask again and get denied.
            Assert.That(overwatch.RequestAccess(sci, "please"), "can't ask again after a revoke");
            Assert.That(overwatch.DecideAccess(hd, sciMind, false), "the head can't deny");
            Assert.That(overwatch.CanHear(sci), Is.False, "denied, but hears");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// #Reclamation Project - the Institute's own cameras and its fission charges show up on Overwatch, each in its
    /// own section, and any Institute member can look through them like a relay pad (user, 2026-12-27).
    /// </summary>
    [Test]
    public async Task CamerasAndChargesAreOnOverwatch()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var session = pair.Player!;
        await server.WaitAssertion(() =>
        {
            var member = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(session, member);
            var implant = em.System<InstituteUplinkSystem>().GiveUplink(member, 0)!.Value;
            var overwatch = em.System<InstituteOverwatchSystem>();

            var camera = em.SpawnEntity("InstituteCamera", map.GridCoords);
            var charge = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);

            var targets = overwatch.BuildTargets(member);
            var cam = targets.FirstOrDefault(t => t.Entity == em.GetNetEntity(camera));
            var bomb = targets.FirstOrDefault(t => t.Entity == em.GetNetEntity(charge));

            Assert.Multiple(() =>
            {
                Assert.That(cam, Is.Not.Null, "the camera is not on Overwatch");
                Assert.That(cam!.Camera, Is.True, "the camera is not marked as one");
                Assert.That(cam.Section, Is.EqualTo(3), "cameras have their own section");

                Assert.That(bomb, Is.Not.Null, "the charge is not on Overwatch");
                Assert.That(bomb!.Charge, Is.True, "the charge is not marked as one");
                Assert.That(bomb.Section, Is.EqualTo(4), "charges have their own section");
                Assert.That(bomb.Name, Does.Contain("not armed"), "the charge says what it is doing");
            });

            // Hardware is watchable by any Institute member, like a relay pad, without log access.
            var ent = (implant, em.GetComponent<InstituteOverwatchComponent>(implant));
            Assert.That(em.System<InstituteOverwatchSystem>().CanHear(ent), Is.False, "a plain member can read the log");
            Assert.That(overwatch.SetWatching(ent, camera), "a member cannot look through an Institute camera");
            Assert.That(overwatch.SetWatching(ent, charge), "a member cannot watch a charge");

            // Both need an eye for the feed to point at them.
            Assert.That(em.HasComponent<EyeComponent>(camera), "the camera has no eye to look through");
            Assert.That(em.HasComponent<EyeComponent>(charge), "the charge has no eye to look through");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The picture stays up after a charge goes off (user, 2026-12-28): whoever was watching it keeps watching the spot
    /// for half a minute, then the signal is lost and they are back to nothing.
    /// </summary>
    [Test]
    public async Task OverwatchKeepsWatchingAfterTheBlast()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var overwatch = em.System<InstituteOverwatchSystem>();
        EntityUid member = default, charge = default, spot = default;
        InstituteOverwatchComponent comp = default!;
        await server.WaitAssertion(() =>
        {
            member = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, member);
            var implant = em.System<InstituteUplinkSystem>().GiveUplink(member, 0)!.Value;
            comp = em.GetComponent<InstituteOverwatchComponent>(implant);
            charge = em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords);
            Assert.That(overwatch.SetWatching((implant, comp), charge));
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(charge);
        });
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(charge), "the charge is gone");
            Assert.That(comp.Watching, Is.Not.Null, "the picture went with it");
            spot = comp.Watching!.Value;
            Assert.That(em.HasComponent<EyeComponent>(spot), "there is nothing to look through");
            var despawn = em.GetComponent<Robust.Shared.Spawners.TimedDespawnComponent>(spot);
            Assert.That(despawn.Lifetime, Is.InRange(28f, 30f), "half a minute");
            var line = overwatch.BuildTargets(member).FirstOrDefault(t => t.Entity == em.GetNetEntity(spot));
            Assert.That(line, Is.Not.Null, "the spot is not in the list");
            Assert.That(line!.Name, Does.Contain("detonated").And.Not.Contain("\""));
            despawn.Lifetime = 0.2f;
        });
        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(spot), "it clears itself away");
            Assert.That(comp.Watching, Is.Null, "and lets go of whoever was watching");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A camera goes on the wall that is clicked, on the side the user stands, and turned to fit it (user, 2026-12-28).
    /// Turned to the wall is how every camera sits: that is the edge of the tile its sprite is drawn on.
    /// </summary>
    [Test]
    [TestCase(0, -1, Direction.South)]
    [TestCase(1, 0, Direction.East)]
    [TestCase(0, 1, Direction.North)]
    [TestCase(-1, 0, Direction.West)]
    public async Task CamerasFitTheWall(int x, int y, Direction side)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var tiles = pair.Server.ResolveDependency<Robust.Shared.Map.ITileDefinitionManager>();
        var map = await pair.CreateTestMap();
        var maps = em.System<SharedMapSystem>();
        var middle = Vector2i.Zero;
        EntityUid user = default, item = default, wall = default;
        Robust.Shared.Map.EntityCoordinates At(Vector2i tile) => maps.GridTileToLocal(map.Grid, map.Grid.Comp, tile);
        List<EntityUid> Cameras()
        {
            var found = new List<EntityUid>();
            var query = em.EntityQueryEnumerator<InstituteWatchedComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.MapUid == map.MapUid)
                    found.Add(uid);
            }

            return found;
        }

        void Use(EntityUid? target, Robust.Shared.Map.EntityCoordinates click)
            => em.EventBus.RaiseLocalEvent(item, new Content.Shared.Interaction.AfterInteractEvent(user, item, target, click, true));

        await pair.Server.WaitAssertion(() =>
        {
            for (var i = -2; i <= 2; i++)
            {
                for (var j = -2; j <= 2; j++)
                    maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(i, j), new Robust.Shared.Map.Tile(tiles["Plating"].TileId));
            }

            user = em.SpawnEntity("MobHuman", At(middle));
            item = em.SpawnEntity("InstituteCameraItem", At(middle));
            Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().TryPickupAnyHand(user, item));
            Use(null, At(middle));
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Cameras(), Is.Empty, "it doesn't go in the middle of a room");
            wall = em.SpawnEntity("WallSolid", At(new Vector2i(x, y)));
            Use(wall, At(new Vector2i(x, y)));
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            var camera = Cameras().Single();
            var xform = em.GetComponent<TransformComponent>(camera);
            Assert.That(maps.TileIndicesFor(map.Grid, map.Grid.Comp, xform.Coordinates), Is.EqualTo(middle), "on the floor in front of the wall");
            Assert.That(xform.LocalRotation.GetCardinalDir(), Is.EqualTo(side), "turned to the wall");
            Assert.That(xform.Anchored);
            Assert.That(em.Deleted(item), "the item is used up");

            // A click on the floor beside the wall does the same.
            em.DeleteEntity(camera);
            item = em.SpawnEntity("InstituteCameraItem", At(middle));
            Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().TryPickupAnyHand(user, item));
            Use(null, At(middle));
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<TransformComponent>(Cameras().Single()).LocalRotation.GetCardinalDir(), Is.EqualTo(side));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A camera can hide itself, and an Institute member can splice somebody else's camera into Overwatch with a
    /// multitool (user, 2026-12-27). Outsiders can do neither.
    /// </summary>
    [Test]
    public async Task CamerasHideAndOtherCamerasCanBeSpliced()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var sys = em.System<Content.Server._ReclamationProject.Institute.InstituteCameraSystem>();
            var cam = em.SpawnEntity("InstituteCamera", map.GridCoords);

            // It is invisible from the start, and does not glow (user, 2026-12-29).
            Assert.That(em.HasComponent<Content.Shared.Stealth.Components.StealthComponent>(cam), "it can cloak at all");
            var lights = em.System<Robust.Shared.GameObjects.SharedPointLightSystem>();
            bool Glows() => lights.TryGetLight(cam, out var light) && light.Enabled;
            Assert.That(sys.IsHidden(cam), "it starts out invisible");
            Assert.That(Glows(), Is.False, "its light gives it away");

            // Overwatch turns that off and on again.
            var member = em.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, member);
            var implant = em.System<InstituteUplinkSystem>().GiveUplink(member, 0)!.Value;
            void Press(bool hidden) => em.EventBus.RaiseLocalEvent(implant,
                new InstituteOverwatchHideCameraMessage(em.GetNetEntity(cam), hidden) { Actor = member, UiKey = InstituteOverwatchUiKey.Key });
            bool? Shown() => em.System<InstituteOverwatchSystem>().BuildTargets(member).First(t => t.Entity == em.GetNetEntity(cam)).Hidden;
            Assert.That(Shown(), Is.True, "Overwatch says it is invisible");
            Press(false);
            Assert.That(sys.IsHidden(cam), Is.False, "Overwatch did not show it");
            Assert.That(Shown(), Is.False);
            Assert.That(Glows(), "and its light is back on");
            Press(true);
            Assert.That(Glows(), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(sys.IsHidden(cam), "hidden now");
                Assert.That(em.System<Content.Shared.Stealth.SharedStealthSystem>().GetVisibility(cam),
                    Is.LessThan(0f), "and it really is near invisible");
            });
            sys.SetHidden(cam, false);
            Assert.That(sys.IsHidden(cam), Is.False, "and back again");

            em.DeleteEntity(cam);
        });
        await pair.CleanReturnAsync();
    }
}
