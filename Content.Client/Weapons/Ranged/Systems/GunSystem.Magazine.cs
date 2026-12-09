using Content.Shared.Weapons.Ranged.Systems;
using Content.Client.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Content.Shared.Weapons.Ranged;

namespace Content.Client.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    protected override void InitializeMagazine()
    {
        base.InitializeMagazine();
        SubscribeLocalEvent<MagazineAmmoProviderComponent, UpdateAmmoCounterEvent>(OnMagazineAmmoUpdate);
        SubscribeLocalEvent<MagazineAmmoProviderComponent, AmmoCounterControlEvent>(OnMagazineControl);
        SubscribeLocalEvent<MagazineAmmoProviderComponent, AppearanceChangeEvent>(OnMagazineCountChanged);
    }

    private void OnMagazineCountChanged(EntityUid uid, MagazineAmmoProviderComponent component, ref AppearanceChangeEvent args)
    {
        if (TryComp<AmmoCounterComponent>(uid, out var counter) && counter.ShowCount && counter.Control != null)
            UpdateAmmoCount(uid, counter);
    }

    private void OnMagazineAmmoUpdate(EntityUid uid, MagazineAmmoProviderComponent component, UpdateAmmoCounterEvent args)
    {
        // The gun replicates its loaded count even when the rounds inside a magazine
        // are only predicted locally. Use that same value for the numeric readout.
        if (args.Control is DefaultStatusControl numeric && TryComp<AmmoCounterComponent>(uid, out var counter)
            && counter.ShowCount && Appearance.TryGetData<bool>(uid, AmmoVisuals.MagLoaded, out var loaded))
        {
            Appearance.TryGetData<int>(uid, AmmoVisuals.AmmoCount, out var rounds);
            Appearance.TryGetData<int>(uid, AmmoVisuals.AmmoMax, out var capacity);
            numeric.Update(loaded ? rounds : 0, loaded ? capacity : 0);
            return;
        }

        var ent = GetMagazineEntity(uid);

        if (ent == null)
        {
            if (args.Control is DefaultStatusControl control)
            {
                control.Update(0, 0);
            }

            return;
        }

        RaiseLocalEvent(ent.Value, args, false);
    }

    private void OnMagazineControl(EntityUid uid, MagazineAmmoProviderComponent component, AmmoCounterControlEvent args)
    {
        var ent = GetMagazineEntity(uid);
        if (ent == null)
            return;
        RaiseLocalEvent(ent.Value, args, false);
    }
}
