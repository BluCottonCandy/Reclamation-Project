using Content.Shared.Access;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Minutemen;

[RegisterComponent]
public sealed partial class SettlementBeaconComponent : Component
{
    [DataField] public int ResidentSeconds;
    [DataField] public int ResidentSupportSeconds;
    public EntityUid? DistressFlare;
    [DataField] public int RaidSeconds = 1200;
    [DataField] public int PendingAttackers;
    [DataField] public EntProtoId? RaidMob;
    [DataField] public List<EntProtoId> Raiders = new();
}

[RegisterComponent]
public sealed partial class SettlementArchiveComponent : Component;

[RegisterComponent]
public sealed partial class SettlementSignalComponent : Component
{
    [DataField] public string? DistressCallSign;
}

[RegisterComponent]
public sealed partial class EmergencyFlareComponent : Component;

[RegisterComponent]
public sealed partial class OutpostMachineComponent : Component
{
    [DataField] public int FailureDamage = 80;
    [DataField] public int Steel;
    [DataField] public int Wood;
}

[RegisterComponent]
public sealed partial class SettlementProjectComponent : Component
{
    [DataField] public int SupportPerMinute = 1;
    [DataField] public int WorkSeconds;
    [DataField] public int WaterPerMinute;
    [DataField] public List<EntProtoId> Crops = new();
    [DataField] public int HarvestSeconds = 180;
    [DataField] public int HarvestPlots = 1;
    [DataField] public int GrowthSeconds;
    [DataField] public int GrowthMinutes;
    [DataField] public bool Ripe;
}

[RegisterComponent]
public sealed partial class CaravanDepotComponent : Component
{
    [DataField] public ProtoId<AccessLevelPrototype> DispatchAccess = "Minutemen";
    [DataField] public EntityUid? Outstanding;
    [DataField] public int CooldownSeconds;
    public readonly Dictionary<Content.Shared._NC.Trade.NcStoreListingDef, int> RegularPrices = new();
}

[RegisterComponent]
public sealed partial class OutpostRaiderComponent : Component
{
    [DataField] public EntityUid Objective;
}

[RegisterComponent]
public sealed partial class RaidBarricadeComponent : Component;

// Field kits keep their accumulated work while their deployed systems are offline.
[RegisterComponent]
public sealed partial class PackedSettlementEquipmentComponent : Component
{
    [DataField] public int RepairSteel;
    [DataField] public int RepairWood;
    [DataField] public int WorkSeconds;
    [DataField] public int GrowthMinutes;
    [DataField] public bool Ripe;
    [DataField] public int ResidentSeconds;
    [DataField] public int ResidentSupportSeconds;
    [DataField] public int? RaidSeconds;
    [DataField] public int PendingAttackers;
    [DataField] public EntProtoId? RaidMob;
    [DataField] public string CallSign = string.Empty;
    [DataField] public EntityUid? Shipment;
    [DataField] public int GrowthSeconds;
    [DataField] public int DispatchCooldown;
    [DataField] public Dictionary<string, int>? DepotStock;
}

[RegisterComponent]
public sealed partial class SettlementHospitalComponent : Component;

[RegisterComponent]
public sealed partial class SettlementWindPowerComponent : Component;
