using Content.Client.Alerts;
using Content.Shared._ReclamationProject.PowerArmor;

namespace Content.Client._ReclamationProject.PowerArmor;

public sealed class FusionCorePoweredSystem : SharedFusionCorePoweredSystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FusionCoreChargeDisplayComponent, UpdateAlertSpriteEvent>(OnChargeAlert);
    }

    private void OnChargeAlert(Entity<FusionCoreChargeDisplayComponent> wearer, ref UpdateAlertSpriteEvent args)
    {
        if (args.Alert.ID != "ReclamationFusionCoreCharge")
            return;

        var value = wearer.Comp.Percent;
        var sprite = args.SpriteViewEnt.Comp;
        sprite.LayerSetState("core-meter", value < 0 ? "missing" : $"charge{(value + 9) / 10}");
        sprite.LayerSetVisible("core-hundreds", value == 100);
        sprite.LayerSetVisible("core-tens", value >= 10);
        sprite.LayerSetVisible("core-ones", value >= 0);
        if (value >= 0)
        {
            sprite.LayerSetState("core-tens", (value / 10 % 10).ToString());
            sprite.LayerSetState("core-ones", (value % 10).ToString());
        }
    }
}
