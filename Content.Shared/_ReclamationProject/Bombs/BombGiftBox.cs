using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Bombs;

/// <summary>On a bomb that comes with one folded box, a present or a plain parcel. It goes in ticking or not.</summary>
[RegisterComponent]
public sealed partial class BombGiftBoxComponent : Component
{
    /// <summary>The box is still there. Opening it rips it.</summary>
    [DataField] public bool HasBox = true;
    [DataField] public EntProtoId Box = "ReclamationGiftBoxBig";
    [DataField] public EntProtoId Parcel = "ReclamationParcelBig";
    [DataField] public TimeSpan WrapTime = TimeSpan.FromSeconds(3);
}

/// <summary>A big gift box with something in it. Opening it leaves what was inside standing there.</summary>
[RegisterComponent]
public sealed partial class BigGiftBoxComponent : Component
{
    public const string Container = "gift";

    [DataField] public TimeSpan OpenTime = TimeSpan.FromSeconds(2);
    [DataField] public EntProtoId Trash = "PresentTrash";
    [DataField] public SoundSpecifier Sound = new SoundPathSpecifier("/Audio/Effects/unwrap.ogg");
}

[Serializable, NetSerializable]
public sealed partial class BombWrapDoAfterEvent : SimpleDoAfterEvent
{
    /// <summary>A plain parcel instead of a present.</summary>
    [DataField] public bool Parcel;
}

[Serializable, NetSerializable]
public sealed partial class BigGiftOpenDoAfterEvent : SimpleDoAfterEvent;
