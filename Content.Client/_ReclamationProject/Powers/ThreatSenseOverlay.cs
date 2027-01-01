// #Reclamation Project - threat sense: a red arrow around you for everyone aiming a gun at you (user, 2026-12-25).
using System.Numerics;
using Content.Shared._ReclamationProject.Powers;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._ReclamationProject.Powers;

public sealed class ThreatSenseOverlaySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IPlayerManager _players = default!;

    public ThreatSenseArrowsEvent? Arrows;
    public TimeSpan End;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<ThreatSenseArrowsEvent>(OnArrows);
        _overlay.AddOverlay(new ThreatSenseOverlay(EntityManager, _players, _timing, this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ThreatSenseOverlay>();
    }

    private void OnArrows(ThreatSenseArrowsEvent ev)
    {
        Arrows = ev;
        End = _timing.RealTime + TimeSpan.FromSeconds(1); // gone by itself if the server goes quiet
    }
}

public sealed class ThreatSenseOverlay(IEntityManager em, IPlayerManager players, IGameTiming timing, ThreatSenseOverlaySystem system) : Overlay
{
    private const float Distance = 1.15f;
    private static readonly Color Fill = Color.FromHex("#E5352B");
    private static readonly Color Edge = Color.FromHex("#2A0503");
    private readonly Vector2[] _points = new Vector2[3]; // no stackalloc: the client's sandbox refuses it

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (system.Arrows is not { } arrows || arrows.Map != args.MapId || timing.RealTime > system.End
            || players.LocalEntity is not { } me || !em.TryGetComponent<TransformComponent>(me, out var xform) || xform.MapID != args.MapId)
            return;

        var center = em.System<SharedTransformSystem>().GetWorldPosition(xform);
        foreach (var from in arrows.From)
        {
            var dir = from - center;
            if (dir.LengthSquared() < 0.01f)
                continue;
            dir = Vector2.Normalize(dir);
            Arrow(args.WorldHandle, center + dir * Distance, dir, 1.35f, Edge);
            Arrow(args.WorldHandle, center + dir * Distance, dir, 1f, Fill);
        }
    }

    private void Arrow(DrawingHandleWorld handle, Vector2 at, Vector2 dir, float size, Color color)
    {
        var side = new Vector2(-dir.Y, dir.X);
        _points[0] = at + dir * 0.32f * size;
        _points[1] = at - dir * 0.16f * size + side * 0.13f * size;
        _points[2] = at - dir * 0.16f * size - side * 0.13f * size;
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _points, color);
    }
}
