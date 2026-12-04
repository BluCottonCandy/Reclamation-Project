using Robust.Shared.Serialization;

namespace Content.Shared._Misfits.LoadoutKit;

[Serializable, NetSerializable]
[DataRecord]
public sealed partial record LoadoutKitPick(string Slot, string Item)
{
    // picked "Nothing" on a faction that swaps gear, the role spawns with that spot left empty
    public const string Empty = "Empty";
}
