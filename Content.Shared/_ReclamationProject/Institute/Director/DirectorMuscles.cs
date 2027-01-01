// #Reclamation Project - Director's Muscles: the Director's own augment (user, 2026-12-25). It works in any body and
// carries the Director's powers and eyes with it (user, 2026-12-30, see CyberDirectorPowersSystem).
// While it works, nothing knocks them back or off their feet:
//   - no throws or shoves: explosions, heavy blows, shoves, Piston Fists, spells (ThrowingSystem, MeleeWeaponSystem, RepulseSystem);
//   - no knockdowns: they stay standing and keep hold of what's in their hands, and they don't slip.
// A stun still stops them for as long as it lasts, just on their feet (SharedStunSystem.TryParalyze). Going down hurt,
// falling asleep and lying down on purpose work like for everyone else, and their own dashes and charges still move them.
// The hostage moves (knock out by the head, throw down by the chest) are in HostageSystem.DirectorMuscles.
using Content.Shared._Misfits.MeleeCharge;
using Content.Shared.Slippery;
using Content.Shared.StatusEffect;
using Content.Shared.Weapons.Melee.Components;
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>On whoever has the Director's Muscles, while they work.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DirectorMusclesComponent : Component;

public sealed class DirectorMusclesSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DirectorMusclesComponent, BeforeStatusEffectAddedEvent>(OnStatusEffect);
        SubscribeLocalEvent<DirectorMusclesComponent, SlipAttemptEvent>(OnSlip);
        SubscribeLocalEvent<DirectorMusclesComponent, AttemptMeleeThrowOnHitEvent>(OnMeleeThrow);
    }

    /// <summary>Something wants to throw or shove <paramref name="uid"/>: true if they stay where they are.</summary>
    public static bool HoldsGround(EntityUid uid, EntityUid? by, IEntityManager entMan)
        => by != uid && entMan.HasComponent<DirectorMusclesComponent>(uid)
           && !entMan.HasComponent<MeleeChargeComponent>(uid); // charging with a weapon is their own move

    private void OnStatusEffect(Entity<DirectorMusclesComponent> ent, ref BeforeStatusEffectAddedEvent args)
    {
        if (args.Key == "KnockedDown")
            args.Cancelled = true;
    }

    private void OnSlip(Entity<DirectorMusclesComponent> ent, ref SlipAttemptEvent args)
    {
        args.Cancel();
    }

    private void OnMeleeThrow(Entity<DirectorMusclesComponent> ent, ref AttemptMeleeThrowOnHitEvent args)
    {
        // Also raised on the attacker: only their own body is protected.
        if (args.Hit == ent.Owner)
            args = args with { Cancelled = true, Handled = true };
    }
}
