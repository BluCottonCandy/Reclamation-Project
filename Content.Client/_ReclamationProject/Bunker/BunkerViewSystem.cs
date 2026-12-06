using System.Numerics;
using Content.Shared._ReclamationProject.Bunker;
using Content.Shared.Doors.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.Bunker;

/// <summary>Renders the one fixed test room using its actual player's, door's and bottle's states.</summary>
public sealed class BunkerViewSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private ShaderInstance? _shader;
    private EntityUid? _viewer;
    private float _yaw;
    private float _pitch;
    private bool _lookChanged;
    private float _lastSend;
    private const float EyeHeight = 0.78f;
    private const float VerticalFovScale = 0.65f;

    private bool GetScene(out Vector2 eye, out BunkerRoomComponent room)
    {
        eye = default;
        room = default!;
        if (_players.LocalEntity is not {} player ||
            !TryComp<BunkerVisitorComponent>(player, out var visitor) ||
            !TryComp<TransformComponent>(player, out var xform) ||
            !TryComp<BunkerRoomComponent>(xform.ParentUid, out var currentRoom))
        {
            _viewer = null;
            return false;
        }

        if (_viewer != player)
        {
            _viewer = player;
            _yaw = visitor.Yaw;
            _pitch = 0;
            _lookChanged = false;
        }

        room = currentRoom;
        eye = xform.LocalPosition;
        return true;
    }

    public bool Active => GetScene(out _, out _);

    public void Look(Vector2 delta)
    {
        _yaw = MathF.IEEERemainder(_yaw + delta.X * 0.006f, MathF.Tau);
        _pitch = Math.Clamp(_pitch - delta.Y * 0.006f, -1.20f, 1.20f);
        _lookChanged = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        _lastSend += frameTime;
        if (!_lookChanged || _lastSend < 0.05f || !Active)
            return;

        RaisePredictiveEvent(new BunkerLookEvent(_yaw));
        _lastSend = 0;
        _lookChanged = false;
    }

    private Vector3 BottlePosition(BunkerRoomComponent room)
    {
        if (!TryComp<TransformComponent>(room.Bottle, out var bottle) || bottle.ParentUid != Transform(_viewer!.Value).ParentUid)
            return new Vector3(-100, -100, -100);

        var pos = bottle.LocalPosition;
        var onTable = MathF.Abs(pos.X - 4.5f) <= 0.5f && MathF.Abs(pos.Y - 6.5f) <= 0.5f;
        return new Vector3(pos, onTable ? 0.48f : 0f);
    }

    public bool Draw(DrawingHandleScreen handle, Vector2i size)
    {
        if (size.X <= 0 || size.Y <= 0 || !GetScene(out var eye, out var room))
            return false;

        _shader ??= _prototypes.Index<ShaderPrototype>("ReclamationBunkerView").InstanceUnique();
        _shader.SetParameter("Camera", new Vector3(eye, EyeHeight));
        _shader.SetParameter("Look", new Vector2(_yaw, _pitch));
        _shader.SetParameter("Lens", new Vector2((float) size.X / size.Y * VerticalFovScale, VerticalFovScale));
        _shader.SetParameter("Bottle", BottlePosition(room));
        var closed = TryComp<DoorComponent>(room.Door, out var door) && door.State != DoorState.Open && door.State != DoorState.Opening;
        _shader.SetParameter("DoorClosed", closed ? 1f : 0f);
        handle.UseShader(_shader);
        handle.DrawTextureRect(Texture.White, UIBox2.FromDimensions(Vector2.Zero, size));
        handle.UseShader(null);
        return true;
    }

    public void Use(Vector2 pointer, Vector2i size)
    {
        if (size.X == 0 || size.Y == 0 || !GetScene(out var eye, out var room))
            return;

        // Unproject the click with the same lens and camera basis as the shader.
        var screen = (pointer * 2f - (Vector2) size) * VerticalFovScale / size.Y;
        var right = new Vector3(MathF.Cos(_yaw), -MathF.Sin(_yaw), 0f);
        var flat = new Vector3(MathF.Sin(_yaw), MathF.Cos(_yaw), 0f);
        var forward = flat * MathF.Cos(_pitch) + Vector3.UnitZ * MathF.Sin(_pitch);
        var up = Vector3.Cross(right, forward);
        var ray = forward + right * screen.X - up * screen.Y;
        var origin = new Vector3(eye, EyeHeight);
        var bottle = BottlePosition(room);
        var toBottle = bottle + Vector3.UnitZ * 0.15f - origin;
        var t = Vector3.Dot(toBottle, ray) / ray.LengthSquared();
        if (t > 0 && (toBottle - t * ray).LengthSquared() < 0.16f * 0.16f)
        {
            RaiseNetworkEvent(new BunkerUseEvent(true));
            return;
        }

        if (MathF.Abs(ray.Y) < 0.0001f)
            return;
        var distance = (3.5f - eye.Y) / ray.Y;
        var point = origin + distance * ray;
        if (distance > 0 && point.X is >= 4f and <= 5f && point.Z is >= 0f and <= 1.1f)
            RaiseNetworkEvent(new BunkerUseEvent(false));
    }
}
