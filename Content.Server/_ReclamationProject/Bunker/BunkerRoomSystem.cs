using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Bunker;
using Content.Shared.Administration;
using Content.Shared.Interaction;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Bunker;

public sealed class BunkerRoomSystem : EntitySystem
{
    [Dependency] private readonly MapLoaderSystem _loader = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    private EntityUid? _grid;
    private readonly Dictionary<EntityUid, EntityCoordinates> _homes = new();

    public override void Initialize()
    {
        SubscribeNetworkEvent<BunkerUseEvent>(OnUse);
        SubscribeLocalEvent<BunkerVisitorComponent, ComponentShutdown>((uid, _, _) => _homes.Remove(uid));
    }

    public string Toggle(EntityUid user)
    {
        if (_homes.TryGetValue(user, out var home) && Transform(user).GridUid == _grid)
        {
            if (!home.IsValid(EntityManager))
                return "The original location no longer exists. Use an admin teleport to leave the test room.";

            _transform.SetCoordinates(user, home);
            RemComp<BunkerVisitorComponent>(user);
            return "Returned from the bunker.";
        }

        if (!TryComp<BunkerRoomComponent>(_grid, out _))
        {
            if (!_loader.TryLoadMap(new ResPath("/Maps/Test/reclamation_bunker3d.yml"), out var map, out var grids))
                return "The bunker map could not be loaded.";

            _grid = grids?.FirstOrDefault(g => HasComp<BunkerRoomComponent>(g.Owner)).Owner;
            if (!HasComp<BunkerRoomComponent>(_grid))
            {
                QueueDel(map?.Owner);
                return "The bunker map has no marked grid.";
            }
        }

        _homes[user] = Transform(user).Coordinates;
        var visitor = EnsureComp<BunkerVisitorComponent>(user);
        visitor.Yaw = 0f;
        Dirty(user, visitor);
        _transform.SetCoordinates(user, new EntityCoordinates(_grid!.Value, new Vector2(4.5f, 2.15f)));
        return "Bunker test: WASD to move, right-drag to look, left-click the door or bottle. Run bunker3d again to return.";
    }

    private void OnUse(BunkerUseEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not {} user || !HasComp<BunkerVisitorComponent>(user) ||
            !TryComp<BunkerRoomComponent>(Transform(user).GridUid, out var room))
            return;

        var target = message.Bottle ? room.Bottle : room.Door;
        if (target is not {} uid || !TryComp<TransformComponent>(uid, out var xform) ||
            xform.ParentUid != Transform(user).GridUid || !_interaction.InRangeUnobstructed(user, uid))
            return;

        _interaction.UserInteraction(user, xform.Coordinates, uid);
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class BunkerRoomCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entities = default!;

    public string Command => "bunker3d";
    public string Description => "Enter or leave the first-person bunker test room.";
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 0 || shell.Player?.AttachedEntity is not {} user)
        {
            shell.WriteError("Run bunker3d in-game while controlling a character.");
            return;
        }
        shell.WriteLine(_entities.System<BunkerRoomSystem>().Toggle(user));
    }
}
