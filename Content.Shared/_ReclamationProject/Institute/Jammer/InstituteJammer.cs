// #Reclamation Project - the signal jammer inside every Institute tablet (user, 2026-12-25). While it's on, nobody near it
// can use a radio or be seen on any faction's Overwatch or map, except the Institute. It runs on a power cell.
using Robust.Shared.Audio;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Jammer;

[RegisterComponent]
public sealed partial class InstituteJammerComponent : Component
{
    [DataField]
    public bool On;

    /// <summary>Which of the settings below is picked.</summary>
    [DataField]
    public int Setting;

    [DataField]
    public List<InstituteJammerSetting> Settings = new()
    {
        new() { Name = "institute-jammer-small", Range = 8f, Watts = 1f },
        new() { Name = "institute-jammer-medium", Range = 15f, Watts = 2f },
        new() { Name = "institute-jammer-large", Range = 25f, Watts = 6f },
    };

    [DataField]
    public SoundSpecifier Sound = new SoundPathSpecifier("/Audio/Machines/button.ogg");
}

[DataDefinition]
public sealed partial class InstituteJammerSetting
{
    [DataField]
    public LocId Name;

    /// <summary>In tiles.</summary>
    [DataField]
    public float Range;

    /// <summary>Charge used each second.</summary>
    [DataField]
    public float Watts;
}

[Serializable, NetSerializable]
public enum InstituteJammerUiKey : byte
{
    Key,
}

/// <summary>The "Signal jammer" button on an Institute tablet's home screen.</summary>
[Serializable, NetSerializable]
public sealed class PdaShowJammerMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class InstituteJammerToggleMessage(bool on) : BoundUserInterfaceMessage
{
    public readonly bool On = on;
}

[Serializable, NetSerializable]
public sealed class InstituteJammerSettingMessage(int setting) : BoundUserInterfaceMessage
{
    public readonly int Setting = setting;
}

[Serializable, NetSerializable]
public sealed class InstituteJammerEjectMessage : BoundUserInterfaceMessage;

/// <param name="charge">0 to 1, or null without a power cell.</param>
/// <param name="secondsLeft">How long the cell lasts at the picked setting.</param>
[Serializable, NetSerializable]
public sealed class InstituteJammerBuiState(bool on, int setting, List<(string Name, float Range)> settings, float? charge, int secondsLeft)
    : BoundUserInterfaceState
{
    public readonly bool On = on;
    public readonly int Setting = setting;
    public readonly List<(string Name, float Range)> Settings = settings;
    public readonly float? Charge = charge;
    public readonly int SecondsLeft = secondsLeft;
}
