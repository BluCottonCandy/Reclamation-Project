// #Reclamation Project - draws the arm guns on the arm, in the look and colours their owner picked.
using Content.Client.Items.Systems;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.Cyberware;

public sealed class CyberArmLookSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ItemSystem _items = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberArmLookComponent, GetInhandVisualsEvent>(OnInhand, after: [typeof(ItemSystem)]);
        SubscribeLocalEvent<CyberArmLookComponent, AfterAutoHandleStateEvent>((uid, _, _) => _items.VisualsChanged(uid));
    }

    private void OnInhand(Entity<CyberArmLookComponent> ent, ref GetInhandVisualsEvent args)
    {
        if (!_proto.TryIndex(ent.Comp.Look, out var look))
            return;

        var left = args.Location == HandLocation.Left;
        foreach (var layer in CyberArmLookPrototype.Layers)
        {
            args.Layers.Add(($"arm-look-{(left ? "left" : "right")}-{layer}", new PrototypeLayerData
            {
                RsiPath = CyberArmLookPrototype.Rsi,
                State = CyberArmLookPrototype.State(look.ID, ent.Comp.Laser, layer, left),
                Color = layer switch
                {
                    "metal" => ent.Comp.Metal ?? look.Metal,
                    "light" => ent.Comp.Light ?? look.Light(ent.Comp.Laser),
                    _ => null,
                },
                // Lasers glow in the dark. Bullets don't.
                Shader = layer == "light" && ent.Comp.Laser ? "unshaded" : null,
            }));
        }
    }
}
