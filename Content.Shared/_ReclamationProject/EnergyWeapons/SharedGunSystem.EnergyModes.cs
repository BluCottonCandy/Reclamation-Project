using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    /// #Reclamation Project - gives a gun 3-shot bursts, or takes them away again. Bursts fire quicker but then wait, so
    /// the gun doesn't shoot more often over time.
    /// </summary>
    public void SetBurstAvailable(EntityUid uid, bool available, GunComponent? gun = null)
    {
        if (!Resolve(uid, ref gun, false))
            return;

        if (available)
        {
            gun.AvailableModes |= SelectiveFire.Burst;
            var burst = (gun.ShotsPerBurstModified - 1) / gun.BurstFireRate;
            gun.BurstCooldown = Math.Max(0.1f, gun.ShotsPerBurstModified / gun.FireRateModified - burst - 1f / gun.BurstFireRate);
        }
        else if ((gun.AvailableModes & ~SelectiveFire.Burst) != 0)
        {
            gun.AvailableModes &= ~SelectiveFire.Burst;
            if (gun.SelectedMode == SelectiveFire.Burst)
            {
                gun.SelectedMode = (gun.AvailableModes & SelectiveFire.SemiAuto) != 0 ? SelectiveFire.SemiAuto : SelectiveFire.FullAuto;
                gun.BurstActivated = false;
                gun.BurstShotsCount = 0;
            }
        }

        Dirty(uid, gun);
    }
}
