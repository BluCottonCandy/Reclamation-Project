// #Reclamation Project - tells the server which way your gun points while combat mode is on, for threat sense (user, 2026-12-25).
using Content.Shared._ReclamationProject.Powers;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._ReclamationProject.Powers;

public sealed class GunAimSystem : EntitySystem
{
    private static readonly TimeSpan Fastest = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan Slowest = TimeSpan.FromSeconds(1);

    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private Angle _sent;
    private TimeSpan _sentAt;

    public override void FrameUpdate(float frameTime)
    {
        var now = _timing.RealTime;
        if (now - _sentAt < Fastest || _players.LocalEntity is not { } me || !_combat.IsInCombatMode(me)
            || !_hands.TryGetActiveItem(me, out var held) || !HasComp<GunComponent>(held) || !_input.MouseScreenPosition.IsValid)
            return;

        var mouse = _eye.PixelToMap(_input.MouseScreenPosition);
        var at = _transform.GetMapCoordinates(me);
        if (mouse.MapId == MapId.Nullspace || mouse.MapId != at.MapId || (mouse.Position - at.Position).LengthSquared() < 0.01f)
            return;

        var angle = (mouse.Position - at.Position).ToWorldAngle();
        if (now - _sentAt < Slowest && Math.Abs(Angle.ShortestDistance(angle, _sent).Degrees) < 2)
            return;
        _sent = angle;
        _sentAt = now;
        RaiseNetworkEvent(new GunAimEvent(angle));
    }
}
