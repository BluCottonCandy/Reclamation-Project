// #Reclamation Project - lets a fitted part change which fire modes a gun has.
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>Changes what the selector can reach, and moves it off a mode the gun no longer has.</summary>
    public void SetFireModes(Entity<GunComponent> gun, SelectiveFire modes)
    {
        if (modes == SelectiveFire.Invalid || gun.Comp.AvailableModes == modes)
            return;

        gun.Comp.AvailableModes = modes;
        if ((gun.Comp.SelectedMode & modes) == 0)
        {
            foreach (var mode in Enum.GetValues<SelectiveFire>())
            {
                if (mode == SelectiveFire.Invalid || (mode & modes) == 0)
                    continue;
                gun.Comp.SelectedMode = mode;
                break;
            }
        }
        Dirty(gun);
    }

    /// <summary>Throws the gun further off target, by a share of what one of its own shots does. Never past its worst spread.</summary>
    public void AddClimb(Entity<GunComponent> gun, float share)
    {
        gun.Comp.CurrentAngle = new Angle(Math.Min(gun.Comp.MaxAngleModified.Theta,
            gun.Comp.CurrentAngle.Theta + gun.Comp.AngleIncreaseModified.Theta * share));
        Dirty(gun);
    }
}
