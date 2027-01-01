// #Reclamation Project - fitting a part by hand takes a moment.
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.GunPlatforms;

[Serializable, NetSerializable]
public sealed partial class GunPlatformFitDoAfterEvent : SimpleDoAfterEvent;
