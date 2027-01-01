// #Reclamation Project - Draw DNA (user, 2026-12-23): stab somebody living for a little DNA, without killing them.
// 10 from any living mob, player or not. The quiet one gives the same, but nobody notices (user, 2026-12-24).
using Content.Server._ReclamationProject.SkinWalker;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Store.Components;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>Stabbed for DNA not long ago. Stops one victim from being used over and over.</summary>
[RegisterComponent]
public sealed partial class ChangelingDrawnComponent : Component
{
    [ViewVariables] public TimeSpan Again;
}

public sealed partial class ChangelingCellsSystem
{
    public const int DrawnDna = 10;

    /// <summary>How long before the same victim gives DNA again, to anybody.</summary>
    public static readonly TimeSpan DrawAgain = TimeSpan.FromMinutes(5);
    private static readonly DamageSpecifier DrawDamage = new() { DamageDict = { ["Piercing"] = 5 } };

    private void InitializeDraw()
    {
        SubscribeLocalEvent<ChangelingCellsComponent, ChangelingDrawDnaEvent>((Entity<ChangelingCellsComponent> ent, ref ChangelingDrawDnaEvent args) => OnDraw(ent, ref args));
        SubscribeLocalEvent<SkinWalkerPredatorComponent, ChangelingDrawDnaEvent>((Entity<SkinWalkerPredatorComponent> ent, ref ChangelingDrawDnaEvent args) => OnDraw(ent, ref args));
    }

    private void OnDraw(EntityUid uid, ref ChangelingDrawDnaEvent args)
    {
        if (!args.Handled && args.Performer == uid)
            args.Handled = Draw(uid, args.Target, args.Quiet) > 0;
    }

    /// <summary>The implant that holds this body's DNA. A Shapeshifter in a borrowed body shares the DNA of their real one.</summary>
    private EntityUid? Wallet(EntityUid uid) =>
        CompOrNull<ChangelingCellsComponent>(uid)?.Implant ?? CompOrNull<SkinWalkerPredatorComponent>(AwayFrom(uid) ?? uid)?.Organ;

    /// <summary>Returns how much DNA it gave.</summary>
    public int Draw(EntityUid uid, EntityUid target, bool quiet = false)
    {
        if (uid == target || !_mobs.IsAlive(uid) || !HasComp<MobStateComponent>(target) || _mobs.IsDead(target) ||
            Wallet(uid) is not { } wallet || !TryComp<StoreComponent>(wallet, out var store) ||
            !_interaction.InRangeUnobstructed(uid, target, 1.5f))
            return 0;

        if (TryComp<ChangelingDrawnComponent>(target, out var drawn) && _timing.CurTime < drawn.Again)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-draw-again"), uid, uid);
            return 0;
        }

        EnsureComp<ChangelingDrawnComponent>(target).Again = _timing.CurTime + DrawAgain;
        _store.TryAddCurrency(new Dictionary<string, FixedPoint2> { [Dna] = DrawnDna }, wallet, store);
        if (!quiet)
        {
            _damage.TryChangeDamage(target, DrawDamage, origin: uid);
            _audio.PlayPvs(DrawSound, target);
            _popup.PopupEntity(Loc.GetString("changeling-cells-draw-victim"), target, target, PopupType.MediumCaution);
        }
        _popup.PopupEntity(Loc.GetString("changeling-cells-draw-done", ("amount", DrawnDna)), uid, uid);
        return DrawnDna;
    }

    private static readonly Robust.Shared.Audio.SoundSpecifier DrawSound = new Robust.Shared.Audio.SoundPathSpecifier(Sounds + "devour_suck.ogg", Robust.Shared.Audio.AudioParams.Default.WithVolume(-6f)); // a little quieter (user, 2026-12-24)
}
