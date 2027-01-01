// #Reclamation Project - overpressure rounds kick harder than the normal load, in any gun of that calibre.
namespace Content.Shared._ReclamationProject.GunPlatforms;

/// <summary>Sits on a cartridge. Every one that fires throws the gun a bit further off target.</summary>
[RegisterComponent]
public sealed partial class OverpressureRoundComponent : Component
{
    /// <summary>Extra climb for each shot, as a share of what the gun already climbs.</summary>
    [DataField] public float Kick = 0.5f;
}
