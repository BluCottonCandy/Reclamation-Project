using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Events;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Institute.Tech;

/// <summary>#Reclamation Project - keeps <see cref="InstituteTechKnowledgeComponent"/> matching the Institute faction.</summary>
public sealed class InstituteTechKnowledgeSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NpcFactionMemberComponent, MapInitEvent>((uid, _, _) => Sync(uid));
        SubscribeLocalEvent<NpcFactionMemberComponent, NpcFactionRemovedEvent>((uid, _, _) => Sync(uid));
        SubscribeLocalEvent<NpcFactionMemberComponent, NpcFactionAddedEvent>(OnAdded);
        SubscribeLocalEvent<NpcFactionMemberComponent, PlayerAttachedEvent>(OnAttached);
    }

    private void OnAdded(EntityUid uid, NpcFactionMemberComponent comp, NpcFactionAddedEvent args)
    {
        // This can come just before the faction is on the list.
        if (InstituteTechSystem.InstituteFactions.Contains(args.FactionID))
            EnsureComp<InstituteTechKnowledgeComponent>(uid);
    }

    private void OnAttached(EntityUid uid, NpcFactionMemberComponent comp, PlayerAttachedEvent args)
    {
        Sync(uid);
        // It only goes to its owner, so a new owner hasn't had it yet.
        if (TryComp<InstituteTechKnowledgeComponent>(uid, out var known))
            Dirty(uid, known);
    }

    private void Sync(EntityUid uid)
    {
        if (InstituteTechSystem.InInstituteFaction(uid, EntityManager))
            EnsureComp<InstituteTechKnowledgeComponent>(uid);
        else
            RemComp<InstituteTechKnowledgeComponent>(uid);
    }
}
