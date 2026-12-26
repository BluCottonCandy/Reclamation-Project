// #Reclamation Project - the parts of hand to hand fighting the client has to know too, so clicks feel right.
using Content.Shared.Examine;
using Content.Shared.Hands.Components;
using Content.Shared.IdentityManagement;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Timing;

namespace Content.Shared._ReclamationProject.CloseCombat;

public sealed class SharedCloseCombatSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CloseCombatComponent, GetMeleeWeaponEvent>(OnGetWeapon);
        SubscribeLocalEvent<CloseCombatComponent, ExaminedEvent>(OnExamined);
    }

    /// <summary>Holding the gun they just took: right-click is a gun whip, left-click shoots it.</summary>
    public bool CanWhip(EntityUid uid, CloseCombatComponent? comp = null)
        => Resolve(uid, ref comp, false) && comp.WhipGun is { } gun && _timing.CurTime < comp.WhipUntil
           && TryComp<HandsComponent>(uid, out var hands) && hands.ActiveHandEntity == gun;

    // The whip goes through the same click as a shove, so the "weapon" is their own hands.
    private void OnGetWeapon(Entity<CloseCombatComponent> ent, ref GetMeleeWeaponEvent args)
    {
        if (args.Handled || !CanWhip(ent, ent.Comp))
            return;
        args.Weapon = ent.Owner;
        args.Handled = true;
    }

    private void OnExamined(Entity<CloseCombatComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Catching && args.Examiner != ent.Owner)
            args.PushMarkup(Loc.GetString("close-combat-examine", ("user", Identity.Entity(ent, EntityManager))));
    }
}
