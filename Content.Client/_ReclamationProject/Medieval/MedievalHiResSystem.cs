// #Reclamation Project - medieval weapons: in-hand and worn sprites drawn from the full-detail art.
using System.Numerics;
using System.Linq;
using Content.Client.Clothing;
using Content.Client.Items.Systems;
using Content.Shared._ReclamationProject.Medieval;
using Content.Shared.Clothing;
using Content.Shared.Hands;
using Robust.Shared.GameObjects;
using Robust.Client.GameObjects;

namespace Content.Client._ReclamationProject.Medieval;

public sealed class MedievalHiResSystem : EntitySystem
{
    [Dependency] private readonly SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MedievalHiResComponent, HeldVisualsUpdatedEvent>(OnHeldLayersUpdated);
        SubscribeLocalEvent<MedievalHiResComponent, GetInhandVisualsEvent>(OnInhand, after: new[] { typeof(ItemSystem) });
        SubscribeLocalEvent<MedievalHiResComponent, GetEquipmentVisualsEvent>(OnEquipped, after: new[] { typeof(ClientClothingSystem) });
    }

    private void OnInhand(EntityUid uid, MedievalHiResComponent comp, GetInhandVisualsEvent args) => Shrink(args.Layers, comp.Scale);

    private void OnEquipped(EntityUid uid, MedievalHiResComponent comp, GetEquipmentVisualsEvent args) => Shrink(args.Layers, comp.Scale);

    private void OnHeldLayersUpdated(EntityUid uid, MedievalHiResComponent comp, HeldVisualsUpdatedEvent args)
    {
        if (args.RevealedLayers.Count != 1 || !TryComp<SpriteComponent>(args.User, out var holder))
            return;

        // Only poses whose RSI supplies a matching rear state have a second layer.
        // The hands system removes both keys on unwield, a hand swap, or a drop.
        var key = args.RevealedLayers.First();
        if (!_sprites.LayerMapTryGet((args.User, holder), key, out var index, false))
            return;
        var rsi = _sprites.LayerGetEffectiveRsi((args.User, holder), index);
        var state = _sprites.LayerGetRsiState((args.User, holder), index);
        var rearState = $"{state.Name}-behind";
        if (rsi == null || !rsi.TryGetState(rearState, out _))
            return;

        var rearKey = $"{key}-behind";
        var rearIndex = _sprites.AddLayer((args.User, holder), new PrototypeLayerData
        {
            RsiPath = rsi.Path.ToString(),
            State = rearState,
            Scale = new Vector2(comp.Scale),
        }, 0);
        _sprites.LayerMapSet((args.User, holder), rearKey, rearIndex);
        args.RevealedLayers.Add(rearKey);
    }

    private static void Shrink(List<(string, PrototypeLayerData)> layers, float scale)
    {
        foreach (var (_, layer) in layers)
            layer.Scale = new Vector2(scale, scale);
    }
}
