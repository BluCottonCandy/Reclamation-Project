// #Reclamation Project - how the pop-out arm guns look on your arm, and the window to change it.
using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>One look for the pop-out arm guns. The states in arm_looks.rsi are named after its ID.</summary>
[Prototype]
public sealed partial class CyberArmLookPrototype : IPrototype
{
    public const string Rsi = "/Textures/_ReclamationProject/Objects/Weapons/Augments/arm_looks.rsi";

    /// <summary>The parts of the sprite, bottom to top. The first keeps its own colours.</summary>
    public static readonly string[] Layers = { "base", "metal", "light" };

    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    /// <summary>Place in the list.</summary>
    [DataField]
    public int Order;

    [DataField(required: true)]
    public Color Metal;

    [DataField(required: true)]
    public Color LaserLight;

    [DataField(required: true)]
    public Color RifleLight;

    public Color Light(bool laser) => laser ? LaserLight : RifleLight;

    public static string State(string look, bool laser, string layer, bool left) =>
        $"{look}-{(laser ? "laser" : "rifle")}-{layer}-{(left ? "left" : "right")}";
}

/// <summary>On a pop-out arm gun: how it looks on the arm.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CyberArmLookComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<CyberArmLookPrototype> Look = "OpenArm";

    /// <summary>Null uses the look's own colour.</summary>
    [DataField, AutoNetworkedField]
    public Color? Metal;

    [DataField, AutoNetworkedField]
    public Color? Light;

    /// <summary>The arm laser. Otherwise it's the arm rifle.</summary>
    [DataField]
    public bool Laser;

    /// <summary>The character whose saved look was already put on.</summary>
    [DataField]
    public string? LoadedFor;
}

/// <summary>Hotbar button on an arm gun augment: open the look window.</summary>
public sealed partial class OpenCyberArmLookEvent : InstantActionEvent;

[Serializable, NetSerializable]
public enum CyberArmLookUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CyberArmLookState(NetEntity augment, bool laser, string look, Color? metal, Color? light) : BoundUserInterfaceState
{
    public readonly NetEntity Augment = augment;
    public readonly bool Laser = laser;
    public readonly string Look = look;
    public readonly Color? Metal = metal;
    public readonly Color? Light = light;
}

[Serializable, NetSerializable]
public sealed class CyberArmLookSaveMessage(NetEntity augment, ProtoId<CyberArmLookPrototype> look, Color? metal, Color? light) : BoundUserInterfaceMessage
{
    public readonly NetEntity Augment = augment;
    public readonly ProtoId<CyberArmLookPrototype> Look = look;
    public readonly Color? Metal = metal;
    public readonly Color? Light = light;
}
