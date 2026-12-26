// #Reclamation Project - the augment screen ("ripperdoc" view) opened from the bio-monitor's AUGMENTS button.
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>Client to server: show the augments of the body the bio-monitor is looking at.</summary>
[Serializable, NetSerializable]
public sealed class CyberAugmentScreenRequest : EntityEventArgs
{
    public NetEntity Target;
}

/// <summary>Server to client: everything the augment screen draws.</summary>
[Serializable, NetSerializable]
public sealed class CyberAugmentScreenState : EntityEventArgs
{
    public NetEntity Target;
    public string Name = string.Empty;
    /// <summary>What the body looks like it is (Augmented Humans, Gen 3s and Coursers show as human).</summary>
    public string Species = string.Empty;
    /// <summary>Robots, super mutants and nightkin can't take augments at all.</summary>
    public bool CanHaveAugments = true;
    /// <summary>A Scan Blocker is jamming the scan: nothing else is filled in.</summary>
    public bool Blocked;
    public bool BrainLinkOnline;
    /// <summary>2nd slots open (Augmented Human or a Body Expander dose).</summary>
    public bool SecondSlots;
    public bool Overloaded;
    public int Used;
    public int Capacity;
    public int BaseCapacity;
    public int NeuralBonus;
    public int ExpanderBonus;
    public List<CyberScreenAugment> Augments = new();
}

[Serializable, NetSerializable]
public sealed class CyberScreenAugment
{
    public NetEntity Entity;
    public string Prototype = string.Empty;
    public string Name = string.Empty;
    public string Description = string.Empty;
    /// <summary>The slot it shows in. "Arm" augments are put on whichever arm they fill.</summary>
    public CyberSlot Slot;
    public bool Advanced;
    public int Cost;
    public bool Active;
    public bool Broken;
    public bool ShutDown;
    /// <summary>#Reclamation Project - a 2nd-slot augment fitted without a Body Expander: it's what puts you over the limit.</summary>
    public bool NeedsExpander;
}

/// <summary>Server to client: someone wants to scan your augments. Answer with <see cref="CyberAugmentConsentReply"/>.</summary>
[Serializable, NetSerializable]
public sealed class CyberAugmentConsentAsk : EntityEventArgs
{
    public int Id;
    public string Asker = string.Empty;
}

[Serializable, NetSerializable]
public sealed class CyberAugmentConsentReply : EntityEventArgs
{
    public int Id;
    public bool Yes;
}

// #Reclamation Project - the Augment chamber window: the patient's augment screen + what's in the chamber.
[Serializable, NetSerializable]
public enum CyberChamberUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CyberChamberItem
{
    public NetEntity Item;
    public string Name = string.Empty;
    public string? Prototype;
    public bool CanInstall;
    public string? Reason;
}

[Serializable, NetSerializable]
public sealed class CyberChamberState : BoundUserInterfaceState
{
    /// <summary>Null when nobody is strapped in.</summary>
    public CyberAugmentScreenState? Patient;
    public List<CyberChamberItem> Items = new();
    public bool Working;
    /// <summary>#Reclamation Project - false = the craftable augment table (green window, its own words).</summary>
    public bool Institute = true;
}

/// <summary>Take this one augment out of the patient. It comes out loaded in its implanter, into the chamber.</summary>
[Serializable, NetSerializable]
public sealed class CyberChamberRemoveMessage : BoundUserInterfaceMessage
{
    public NetEntity Augment;

    public CyberChamberRemoveMessage(NetEntity augment)
    {
        Augment = augment;
    }
}

/// <summary>Install this one item, or everything inside when <see cref="Item"/> is null.</summary>
[Serializable, NetSerializable]
public sealed class CyberChamberInstallMessage : BoundUserInterfaceMessage
{
    public NetEntity? Item;

    public CyberChamberInstallMessage(NetEntity? item)
    {
        Item = item;
    }
}
