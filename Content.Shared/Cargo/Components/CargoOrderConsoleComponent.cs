using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Content.Shared.Radio;
using Robust.Shared.Prototypes;

namespace Content.Shared.Cargo.Components;

/// <summary>
/// Handles sending order requests to cargo. Doesn't handle orders themselves via shuttle or telepads.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CargoOrderConsoleComponent : Component
{
    [DataField("soundError")] public SoundSpecifier ErrorSound =
        new SoundPathSpecifier("/Audio/Effects/Cargo/buzz_sigh.ogg");

    [DataField("soundConfirm")]
    public SoundSpecifier ConfirmSound = new SoundPathSpecifier("/Audio/Effects/Cargo/ping.ogg");

    /// <summary>
    /// All of the <see cref="CargoProductPrototype.Group"/>s that are supported.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public List<string> AllowedGroups = new() { "market" };

    [DataField] public bool UsesCaps;
    [DataField] public HashSet<ProtoId<CargoProductPrototype>> ExcludedProducts = new();
    [DataField] public Dictionary<ProtoId<CargoProductPrototype>, int> PriceOverrides = new();

    public bool CanOrder(CargoProductPrototype product) =>
        AllowedGroups.Contains(product.Group) && !ExcludedProducts.Contains(product.ID);

    public int GetCost(CargoProductPrototype product) =>
        PriceOverrides.TryGetValue(product.ID, out var cost) ? cost : product.Cost;

    /// <summary>
    /// Radio channel on which order approval announcements are transmitted
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public ProtoId<RadioChannelPrototype> AnnouncementChannel = "Supply";
}

