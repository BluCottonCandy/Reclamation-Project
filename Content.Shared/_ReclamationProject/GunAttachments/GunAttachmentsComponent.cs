using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.GunAttachments;

/// <summary>Removable muzzle, grip and light attachments fitted to a handheld gun.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class GunAttachmentsComponent : Component
{
    /// <summary>
    /// How big attachments are drawn while the gun is in somebody's hands. Guns whose item picture is drawn at twice the
    /// size of their held one need about half. The stock is part of the held pictures, so it is not drawn as an attachment too.
    /// </summary>
    [DataField] public float? HeldScale;

    [DataField] public ItemSlot MuzzleSlot = new() { Name = "gun-attachment-muzzle-slot" };
    [DataField] public ItemSlot GripSlot = new()
    {
        Name = "gun-attachment-grip-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunGrip" } },
    };
    [DataField] public ItemSlot LightSlot = new()
    {
        Name = "gun-attachment-light-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunLight" } },
    };
    [DataField] public ItemSlot StockSlot = new()
    {
        Name = "gun-attachment-stock-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunStock" } },
    };
    [DataField] public ItemSlot LaserSlot = new()
    {
        Name = "gun-attachment-laser-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunLaserSight" } },
    };
    [DataField] public ItemSlot HoloSlot = new()
    {
        Name = "gun-attachment-holo-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunHoloSight" } },
    };
    /// <summary>Inside the receiver: anything that changes how fast the gun cycles.</summary>
    [DataField] public ItemSlot BoltSlot = new()
    {
        Name = "gun-attachment-bolt-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunBolt" } },
    };
    /// <summary>Under the barrel, in place of a grip: a launcher or a second shotgun.</summary>
    [DataField] public ItemSlot UnderSlot = new()
    {
        Name = "gun-attachment-under-slot",
        Whitelist = new EntityWhitelist { Tags = new() { "ReclamationGunUnderbarrel" } },
    };
    [DataField, AutoNetworkedField] public EntityUid? UnderbarrelAction;
    [DataField, AutoNetworkedField] public bool StockFolded;
    /// <summary>Climbs with every shot through a light bolt, and bleeds off between them.</summary>
    [DataField] public float BoltHeat;
    [DataField] public TimeSpan BoltHeatTime;
    /// <summary>A hot light bolt sticks. The gun will not fire until this moment.</summary>
    [DataField, AutoNetworkedField] public TimeSpan BoltJammedUntil;
    /// <summary>A held trigger asks many times a second. Say why it will not fire once, not every time.</summary>
    [ViewVariables] public TimeSpan NextRefusal;
    [DataField, AutoNetworkedField] public EntityUid? BipodAction;
    [DataField, AutoNetworkedField] public bool BipodDeployed;
    [DataField, AutoNetworkedField] public EntityUid? LightAction;

    // Saved so removing a bayonet restores the original gun even after a map save/load.
    [DataField] public bool Applied;
    [DataField] public bool HadMelee;
    [DataField] public DamageSpecifier? OriginalDamage;
    [DataField] public float OriginalRange;
    [DataField] public float OriginalAttackRate;
    [DataField] public Angle OriginalAngle;
    [DataField] public int OriginalMaxTargets;
    [DataField] public float OriginalHeavyRangeModifier;
    [DataField] public float OriginalHeavyRateModifier;
    [DataField] public bool OriginalDisableHeavy;
    [DataField] public bool OriginalCanWideSwing;
    [DataField] public EntProtoId OriginalAnimation = "WeaponArcPunch";
    [DataField] public EntProtoId OriginalWideAnimation = "WeaponArcSlash";
    [DataField] public Angle OriginalWideRotation;
    [DataField] public SoundSpecifier? OriginalSoundHit;
}
