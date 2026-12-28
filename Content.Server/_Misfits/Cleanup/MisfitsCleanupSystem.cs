// #Misfits Add - NPC corpse cleanup system to prevent entity accumulation over long sessions
// #Misfits Fix - use TerminatingOrDeleted + TryComp to prevent NRE on dying entities

using Content.Server.NPC.HTN;
using Content.Server.NPC.Components;
using Content.Server._ReclamationProject.Cryptids;
using Content.Shared._ReclamationProject.Pack;
using Content.Shared.NPC.Systems;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Robust.Shared.Spawners;

namespace Content.Server._Misfits.Cleanup;

// Only remove the exact timer installed by corpse cleanup. Other systems can
// replace it or give temporary NPCs their own lifetime before death.
[RegisterComponent]
public sealed partial class NpcCorpseTimerComponent : Component
{
    public TimedDespawnComponent? Timer;
}

public sealed class MisfitsCleanupSystem : EntitySystem
{
    [Dependency] private readonly NpcFactionSystem _factions = default!;

    private const float NpcCorpseLifetime = 1200f;
    private const float WildCorpseLifetime = 300f;

    private bool UseShortTimer(EntityUid uid)
    {
        if (HasComp<RecruitedFollowerComponent>(uid) || HasComp<PackAnimalComponent>(uid) ||
            HasComp<HunterBrahdoComponent>(uid) || _factions.IsMember(uid, "PackMenagerie"))
            return false;

        // Unclaimed ghost-role pets may still have a wild parent's faction.
        var id = MetaData(uid).EntityPrototype?.ID;
        if (id != null && (id.StartsWith("N14MobPet", StringComparison.Ordinal) ||
                           id.StartsWith("MisfitsMobPet", StringComparison.Ordinal)))
            return false;

        return _factions.IsMember(uid, "WastelandAnimal") ||
               _factions.IsMember(uid, "WastelandInsect") ||
               _factions.IsMember(uid, "Raider") ||
               _factions.IsMember(uid, "Feral") ||
               _factions.IsMember(uid, "SuperMutant");
    }

    public override void Initialize()
    {
        base.Initialize();

        // Broadcast subscription — directed is unavailable because HTNSystem already
        // subscribes <HTNComponent, MobStateChangedEvent> and the engine forbids duplicates.
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        var uid = args.Target;

        // TerminatingOrDeleted is the strongest lifecycle guard — catches fully deleted,
        // mid-termination, and recycled-slot entities that Deleted() alone can miss.
        if (TerminatingOrDeleted(uid))
            return;

        if (args.NewMobState != MobState.Dead)
        {
            if (args.OldMobState == MobState.Dead && TryComp<NpcCorpseTimerComponent>(uid, out var cleanup))
            {
                if (TryComp<TimedDespawnComponent>(uid, out var current) && ReferenceEquals(current, cleanup.Timer))
                    RemComp<TimedDespawnComponent>(uid);

                RemComp<NpcCorpseTimerComponent>(uid);
            }
            return;
        }

        // TryComp is null-safe for edge-case entities; HasComp can NRE internally.
        // HTNComponent is the only concrete NPC component (NPCComponent is abstract).
        if (!TryComp<HTNComponent>(uid, out _))
            return;

        // Player-controlled NPCs (possessed mobs) should not be auto-despawned.
        if (TryComp<MindContainerComponent>(uid, out var mindContainer) && mindContainer.HasMind)
            return;

        if (HasComp<TimedDespawnComponent>(uid))
            return;

        var despawn = AddComp<TimedDespawnComponent>(uid);
        despawn.Lifetime = UseShortTimer(uid) ? WildCorpseLifetime : NpcCorpseLifetime;
        EnsureComp<NpcCorpseTimerComponent>(uid).Timer = despawn;
    }
}
