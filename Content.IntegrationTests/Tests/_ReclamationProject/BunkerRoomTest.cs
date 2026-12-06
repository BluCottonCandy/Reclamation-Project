using System.Numerics;
using Content.Client._ReclamationProject.Bunker;
using Content.Server._ReclamationProject.Bunker;
using Content.Shared._ReclamationProject.Bunker;
using Content.Shared.Doors.Components;
using Robust.Server.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BunkerRoomTest
{
    [Test]
    public async Task VisitorCanOpenDoorPickUpBottleAndReturn()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.ResolveDependency<IEntityManager>();
        var players = server.ResolveDependency<IPlayerManager>();
        var session = players.Sessions.Single();
        var size = new Vector2i(800, 600);
        EntityUid user = default, grid = default, door = default, bottle = default;
        EntityCoordinates home = default;

        await server.WaitAssertion(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            home = new EntityCoordinates(map, Vector2.Zero);
            user = entities.SpawnEntity("MobHuman", home);
            players.SetAttachedEntity(session, user);
            server.System<BunkerRoomSystem>().Toggle(user);
            grid = entities.GetComponent<TransformComponent>(user).GridUid!.Value;
            var room = entities.GetComponent<BunkerRoomComponent>(grid);
            door = room.Door!.Value;
            bottle = room.Bottle!.Value;
        });
        await pair.RunTicksSync(20);
        await client.WaitAssertion(() =>
        {
            var view = client.System<BunkerViewSystem>();
            Assert.That(view.Active, Is.True);
            view.Use(new Vector2(400, 300), size);
        });
        await pair.RunTicksSync(55);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Open));
            server.System<SharedTransformSystem>().SetCoordinates(user, new EntityCoordinates(grid, 4.5f, 5.6f));
        });
        await pair.RunTicksSync(15);
        await client.WaitAssertion(() => client.System<BunkerViewSystem>().Use(new Vector2(400, 375), size));
        await pair.RunTicksSync(8);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<TransformComponent>(bottle).ParentUid, Is.EqualTo(user));
            server.System<BunkerRoomSystem>().Toggle(user);
            Assert.That(entities.GetComponent<TransformComponent>(user).Coordinates, Is.EqualTo(home));
        });
        await pair.RunTicksSync(10);
        await client.WaitAssertion(() => Assert.That(client.System<BunkerViewSystem>().Active, Is.False));
        await pair.CleanReturnAsync();
    }
}
