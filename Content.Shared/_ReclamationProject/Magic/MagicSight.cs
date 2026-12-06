using Content.Shared.Actions;
using Content.Shared.Actions.Events;
using Content.Shared.Interaction;
using Content.Shared.Magic.Components;
using Content.Shared.Physics;

namespace Content.Shared._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - spells reach anything the caster can SEE. Walls block them; windows, glass doors and grilles
/// don't. Spell actions turn the game's "can you touch it" check off (checkCanAccess: false) and this checks sight
/// instead (the same as Blink):
/// <list type="bullet">
/// <item>spells aimed at a person or thing (Blood Boil, Crimson Rend, Swap...);</item>
/// <item>spells aimed at a spot that land right there: teleports (Storm Step, Shadow Step, Blood Step) and circle zones.</item>
/// </list>
/// Bolts and cones/lines aimed at a spot only use it as a direction, so they are left alone.
/// </summary>
public sealed class MagicSightSystem : EntitySystem
{
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicComponent, ValidateActionEntityTargetEvent>(OnEntityTarget);
        SubscribeLocalEvent<MagicComponent, ValidateActionWorldTargetEvent>(OnWorldTarget);
    }

    private void OnEntityTarget(Entity<MagicComponent> ent, ref ValidateActionEntityTargetEvent args)
    {
        if (!args.Cancelled && args.User != args.Target && !CanSee(args.User, args.Target))
            args.Cancelled = true;
    }

    private void OnWorldTarget(Entity<MagicComponent> ent, ref ValidateActionWorldTargetEvent args)
    {
        if (args.Cancelled || !TryComp<WorldTargetActionComponent>(ent, out var world) || !LandsOnTheSpot(world.Event))
            return;
        if (!_interaction.InRangeUnobstructed(args.User, args.Target, range: 1000f, collisionMask: CollisionGroup.Opaque, popup: false))
            args.Cancelled = true;
    }

    /// <summary>Nothing that blocks sight (a wall, a closed solid door) between the two. Windows don't count.</summary>
    public bool CanSee(EntityUid user, EntityUid target) =>
        _interaction.InRangeUnobstructed(user, target, range: 1000f, collisionMask: CollisionGroup.Opaque, popup: false);

    private static bool LandsOnTheSpot(WorldTargetActionEvent? ev) => ev switch
    {
        MagicBlinkSpellEvent => true,
        MagicZoneSpellEvent zone => zone.Special is MagicSpecial.TeleportCaster or MagicSpecial.TeleportCasterDark
            || zone.Shape == MagicShape.Circle,
        _ => false,
    };
}
