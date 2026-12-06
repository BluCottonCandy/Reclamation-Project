using Content.Shared.Drugs;
using Content.Shared._ReclamationProject.Drugs;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace Content.Client.Drugs;

/// <summary>
///     System to handle drug related overlays.
/// </summary>
public sealed class DrugOverlaySystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IOverlayManager _overlayMan = default!;

    private RainbowOverlay _overlay = default!;
    private RainbowOverlay _cannabisOverlay = default!; // #Reclamation Project - weed high

    public static string RainbowKey = "SeeingRainbows";
    public static string CannabisKey = "CannabisHigh"; // #Reclamation Project

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SeeingRainbowsComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<SeeingRainbowsComponent, ComponentShutdown>(OnShutdown);

        SubscribeLocalEvent<SeeingRainbowsComponent, LocalPlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<SeeingRainbowsComponent, LocalPlayerDetachedEvent>(OnPlayerDetached);

        _overlay = new();

        // #Reclamation Project - weed high: same rainbow screen, separate status effect.
        SubscribeLocalEvent<CannabisHighComponent, ComponentInit>((uid, _, _) => Show(uid, _cannabisOverlay));
        SubscribeLocalEvent<CannabisHighComponent, ComponentShutdown>((uid, _, _) => Hide(uid, _cannabisOverlay));
        SubscribeLocalEvent<CannabisHighComponent, LocalPlayerAttachedEvent>((_, _, _) => _overlayMan.AddOverlay(_cannabisOverlay));
        SubscribeLocalEvent<CannabisHighComponent, LocalPlayerDetachedEvent>((_, _, _) => Reset(_cannabisOverlay));
        _cannabisOverlay = new(CannabisKey, typeof(CannabisHighComponent));
    }

    // #Reclamation Project - helpers for the weed overlay.
    private void Show(EntityUid uid, RainbowOverlay overlay)
    {
        if (_player.LocalEntity == uid)
            _overlayMan.AddOverlay(overlay);
    }

    private void Hide(EntityUid uid, RainbowOverlay overlay)
    {
        if (_player.LocalEntity == uid)
            Reset(overlay);
    }

    private void Reset(RainbowOverlay overlay)
    {
        overlay.Intoxication = 0;
        overlay.TimeTicker = 0;
        _overlayMan.RemoveOverlay(overlay);
    }

    private void OnPlayerAttached(EntityUid uid, SeeingRainbowsComponent component, LocalPlayerAttachedEvent args)
    {
        _overlayMan.AddOverlay(_overlay);
    }

    private void OnPlayerDetached(EntityUid uid, SeeingRainbowsComponent component, LocalPlayerDetachedEvent args)
    {
        _overlay.Intoxication = 0;
        _overlay.TimeTicker = 0;
        _overlayMan.RemoveOverlay(_overlay);
    }

    private void OnInit(EntityUid uid, SeeingRainbowsComponent component, ComponentInit args)
    {
        if (_player.LocalEntity == uid)
            _overlayMan.AddOverlay(_overlay);
    }

    private void OnShutdown(EntityUid uid, SeeingRainbowsComponent component, ComponentShutdown args)
    {
        if (_player.LocalEntity == uid)
        {
            _overlay.Intoxication = 0;
            _overlay.TimeTicker = 0;
            _overlayMan.RemoveOverlay(_overlay);
        }
    }
}
