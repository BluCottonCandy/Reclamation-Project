using System.Numerics;
using Content.Server.Roles;
using Content.Server.Roles.Jobs;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Shared.Mind;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Robust.Shared.Prototypes;
using Content.Shared.DoAfter;
using Content.Server.NPC.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server.Popups;
using Content.Shared.Atmos;
using Content.Shared.Chat;
using Content.Shared.Dataset;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Pointing;
using Content.Shared.RatKing;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.RatKing
{
    [RegisterComponent]
    public sealed partial class AntAgonizerAntComponent : Component
    {
        [DataField] public float RangedDistance;
        public EntityUid? Target;
        public MapCoordinates? LastOwnerPosition;
        public EntityUid? LastOwnerGrid;
        public float RetryDelay;
        public int FailedFollowPaths;
        public int ScanPhase;
    }

    /// <inheritdoc/>
    public sealed class RatKingSystem : SharedRatKingSystem
    {
        [Dependency] private readonly AtmosphereSystem _atmos = default!;
        [Dependency] private readonly ChatSystem _chat = default!;
        [Dependency] private readonly HTNSystem _htn = default!;
        [Dependency] private readonly HungerSystem _hunger = default!;
        [Dependency] private readonly NPCSystem _npc = default!;
        [Dependency] private readonly PopupSystem _popup = default!;

        [Dependency] private readonly NPCSteeringSystem _steering = default!;
        [Dependency] private readonly MobStateSystem _mobs = default!;
        [Dependency] private readonly NpcFactionSystem _factions = default!;
        [Dependency] private readonly SharedTransformSystem _transform = default!;
        [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
        [Dependency] private readonly InventorySystem _inventory = default!;
        [Dependency] private readonly SharedHandsSystem _hands = default!;
        [Dependency] private readonly SharedStackSystem _stacks = default!;
        [Dependency] private readonly SharedMindSystem _minds = default!;
        [Dependency] private readonly RoleSystem _roles = default!;
        [Dependency] private readonly JobSystem _jobs = default!;
        private const int TrophyCost = 5;
        private float _antTimer;
        private const int ScanPhases = 5;
        private const float CatchUpDistance = 14f;
        private const int MaxFollowFailures = 3;
        private int _scanPhase;
        private int _nextPhase;

        public override void Initialize()
        {
            base.Initialize();

            SubscribeLocalEvent<RatKingComponent, RatKingRaiseArmyActionEvent>(OnRaiseArmy);
            SubscribeLocalEvent<RatKingComponent, CommanderSummonDoAfterEvent>(OnSummonComplete);
            SubscribeLocalEvent<RatKingComponent, RatKingDomainActionEvent>(OnDomain);
            SubscribeLocalEvent<RatKingComponent, AfterPointedAtEvent>(OnPointedAt);
        }

        /// <summary>
        /// Summons an allied rat servant at the King, costing a small amount of hunger
        /// </summary>
        private void OnRaiseArmy(EntityUid uid, RatKingComponent component, RatKingRaiseArmyActionEvent args)
        {
            if (args.Handled)
                return;

            if (component.AntCommander)
            {
                if (args.Ranged && !CheckTrophies(uid, component, false))
                {
                    args.Handled = true;
                    return;
                }

                args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid,
                    TimeSpan.FromSeconds(10), new CommanderSummonDoAfterEvent { Ranged = args.Ranged }, uid)
                {
                    BlockDuplicate = true,
                    CancelDuplicate = false,
                });
                return;
            }

            if (!TryComp<HungerComponent>(uid, out var hunger))
                return;

            //make sure the hunger doesn't go into the negatives
            if (hunger.CurrentHunger < component.HungerPerArmyUse)
            {
                _popup.PopupEntity(Loc.GetString("rat-king-too-hungry"), uid, uid);
                return;
            }
            args.Handled = true;
            _hunger.ModifyHunger(uid, -component.HungerPerArmyUse, hunger);
            SpawnServant(uid, component);
        }

        private void OnSummonComplete(EntityUid uid, RatKingComponent component, CommanderSummonDoAfterEvent args)
        {
            if (args.Cancelled || args.Handled || !component.AntCommander || !_mobs.IsAlive(uid))
                return;

            args.Handled = true;
            if (args.Ranged && !CheckTrophies(uid, component, true))
                return;

            SpawnServant(uid, component, args.Ranged ? component.RangedServant : null);
        }

        public bool TryDropTrophy(EntityUid user, EntityUid corpse)
        {
            if (!TryComp<RatKingComponent>(user, out var commander) || !commander.AntCommander ||
                commander.CommanderTrophy is not { } trophy)
                return false;

            // A copied ability, borrowed tool or commander corpse does not confer a role.
            // Resolve the butcher's current mind when the knife action actually finishes.
            if (!_minds.TryGetMind(user, out var mindId, out _))
                return false;

            var permitted = trophy.Id switch
            {
                "AntPheromones" => _jobs.MindHasJobWithId(mindId, "AntAgonizer") ||
                    _roles.MindHasRole<AntAgonizerRoleComponent>(mindId),
                "MechanistNeuralProcessor" => _jobs.MindHasJobWithId(mindId, "Mechanist") ||
                    _roles.MindHasRole<MechanistRoleComponent>(mindId),
                _ => false,
            };
            if (!permitted)
                return false;

            Spawn(trophy, Transform(corpse).Coordinates);
            return true;
        }

        // Recount after the do-after so interruption or dropping the items cannot spend a partial cost.
        private bool CheckTrophies(EntityUid uid, RatKingComponent commander, bool consume)
        {
            if (commander.CommanderTrophy is not { } trophy || commander.RangedServant is null)
                return false;

            var carried = new HashSet<EntityUid>();
            void Include(EntityUid item)
            {
                if (!carried.Add(item) || !TryComp<StorageComponent>(item, out var storage))
                    return;
                foreach (var child in storage.Container.ContainedEntities)
                    Include(child);
            }

            foreach (var held in _hands.EnumerateHeld(uid))
                Include(held);
            if (_inventory.TryGetContainerSlotEnumerator(uid, out var slots))
                while (slots.NextItem(out var equipped))
                    Include(equipped);

            var remaining = TrophyCost;
            var payment = new List<(EntityUid Item, int Count)>();
            foreach (var item in carried)
            {
                if (TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) ||
                    MetaData(item).EntityPrototype?.ID != trophy.Id || !TryComp<StackComponent>(item, out var stack))
                    continue;
                var take = Math.Min(remaining, stack.Count);
                payment.Add((item, take));
                remaining -= take;
                if (remaining != 0)
                    continue;
                if (consume)
                    foreach (var (source, count) in payment)
                        _stacks.Use(source, count);
                return true;
            }

            _popup.PopupEntity(Loc.GetString("commander-missing-trophies",
                ("count", TrophyCost), ("item", PrototypeManager.Index<EntityPrototype>(trophy.Id).Name)), uid, uid);
            return false;
        }

        private void SpawnServant(EntityUid uid, RatKingComponent component, EntProtoId? advanced = null)
        {
            var servant = Spawn(advanced ?? component.ArmyMobSpawnId, Transform(uid).Coordinates);
            var comp = EnsureComp<RatKingServantComponent>(servant);
            comp.King = uid;
            Dirty(servant, comp);

            component.Servants.Add(servant);
            if (component.AntCommander)
            {
                Comp<AntAgonizerAntComponent>(servant).ScanPhase = _nextPhase;
                _nextPhase = (_nextPhase + 1) % ScanPhases;
                _factions.AddFriendlyEntity(servant, uid);
                _factions.IgnoreEntity(servant, uid);
            }
            _npc.SetBlackboard(servant, NPCBlackboard.FollowTarget, new EntityCoordinates(uid, Vector2.Zero));
            UpdateServantNpc(servant, component.CurrentOrder);
        }

        /// <summary>
        /// uses hunger to release a specific amount of ammonia into the air. This heals the rat king
        /// and his servants through a specific metabolism.
        /// </summary>
        private void OnDomain(EntityUid uid, RatKingComponent component, RatKingDomainActionEvent args)
        {
            if (args.Handled || component.AntCommander)
                return;

            if (!TryComp<HungerComponent>(uid, out var hunger))
                return;

            //make sure the hunger doesn't go into the negatives
            if (hunger.CurrentHunger < component.HungerPerDomainUse)
            {
                _popup.PopupEntity(Loc.GetString("rat-king-too-hungry"), uid, uid);
                return;
            }
            args.Handled = true;
            _hunger.ModifyHunger(uid, -component.HungerPerDomainUse, hunger);

            _popup.PopupEntity(Loc.GetString("rat-king-domain-popup"), uid);
            var tileMix = _atmos.GetTileMixture(uid, excite: true);
            tileMix?.AdjustMoles(Gas.Ammonia, component.MolesAmmoniaPerDomain);
        }

        private void OnPointedAt(EntityUid uid, RatKingComponent component, ref AfterPointedAtEvent args)
        {
            if (component.CurrentOrder != RatKingOrderType.CheeseEm)
                return;

            foreach (var servant in component.Servants)
            {
                if (component.AntCommander)
                {
                    if (TryComp<AntAgonizerAntComponent>(servant, out var ant) &&
                        ValidTarget(servant, uid, args.Pointed))
                        ant.Target = args.Pointed;
                    continue;
                }

                _npc.SetBlackboard(servant, NPCBlackboard.CurrentOrderedTarget, args.Pointed);
            }
        }

        public override void UpdateServantNpc(EntityUid uid, RatKingOrderType orderType)
        {
            base.UpdateServantNpc(uid, orderType);
            if (TryComp<AntAgonizerAntComponent>(uid, out var ant))
            {
                StopAnt(uid, ant);
                return;
            }

            if (!TryComp<HTNComponent>(uid, out var htn))
                return;

            if (htn.Plan != null)
                _htn.ShutdownPlan(htn);

            _npc.SetBlackboard(uid, NPCBlackboard.CurrentOrders, orderType);
            _htn.Replan(htn);
        }

        private bool ValidTarget(EntityUid ant, EntityUid owner, EntityUid target) =>
            ValidTarget(ant, owner, target, out _);

        private bool ValidTarget(EntityUid ant, EntityUid owner, EntityUid target, out float distance)
        {
            distance = 0f;
            if (target == owner || target == ant || TerminatingOrDeleted(target) ||
                !HasComp<MobStateComponent>(target) || !_mobs.IsAlive(target) ||
                TryComp<RatKingServantComponent>(target, out var sibling) && sibling.King == owner)
                return false;

            return Transform(ant).Coordinates.TryDistance(EntityManager, Transform(target).Coordinates,
                out distance) && distance <= 14f;
        }

        private void StopAnt(EntityUid uid, AntAgonizerAntComponent ant)
        {
            ant.Target = null;
            ant.FailedFollowPaths = 0;
            RemComp<NPCMeleeCombatComponent>(uid);
            RemComp<NPCRangedCombatComponent>(uid);
            _steering.Unregister(uid, force: true);
        }

        public override void Update(float frameTime)
        {
            base.Update(frameTime);
            _antTimer -= frameTime;
            if (_antTimer > 0)
                return;
            _antTimer = 0.2f;
            _scanPhase = (_scanPhase + 1) % ScanPhases;

            var ants = EntityQueryEnumerator<AntAgonizerAntComponent, RatKingServantComponent>();
            while (ants.MoveNext(out var uid, out var ant, out var servant))
            {
                if (_mobs.IsDead(uid))
                {
                    QueueDel(uid);
                    continue;
                }

                if (servant.King is not { } owner || !TryComp<RatKingComponent>(owner, out var commander) ||
                    !_mobs.IsAlive(uid) || !_mobs.IsAlive(owner) || commander.CurrentOrder == RatKingOrderType.Stay)
                {
                    ant.LastOwnerPosition = null;
                    if (ant.Target != null || HasComp<NPCMeleeCombatComponent>(uid) || HasComp<NPCSteeringComponent>(uid))
                        StopAnt(uid, ant);
                    continue;
                }

                var ownerTransform = Transform(owner);
                var position = _transform.GetMapCoordinates(owner, ownerTransform);
                if (ant.LastOwnerPosition is { } last && ownerTransform.ParentUid != uid &&
                    (last.MapId != position.MapId || ant.LastOwnerGrid != ownerTransform.GridUid ||
                     Vector2.DistanceSquared(last.Position, position.Position) > 64f))
                {
                    StopAnt(uid, ant);
                    _transform.SetMapCoordinates(uid, position);
                }
                ant.LastOwnerPosition = position;
                ant.LastOwnerGrid = ownerTransform.GridUid;

                // Register reuses the same owner-relative destination, including a terminal NoPath state.
                ant.RetryDelay -= 0.2f;
                if (ant.RetryDelay <= 0 && TryComp<NPCSteeringComponent>(uid, out var path) &&
                    path.Status == SteeringStatus.NoPath)
                {
                    if (ant.Target == null)
                        ant.FailedFollowPaths++;
                    _steering.Unregister(uid);
                    ant.RetryDelay = 1f;
                }

                if (ant.Target is { } previous && !ValidTarget(uid, owner, previous))
                    StopAnt(uid, ant);

                // Check the actual gap before hunting, even if the owner walked away gradually.
                var current = ant.Target == null ? _transform.GetMapCoordinates(uid, Transform(uid)) : default;
                if (ant.Target == null && ownerTransform.ParentUid != uid)
                {
                    if (current.MapId != position.MapId ||
                        Vector2.DistanceSquared(current.Position, position.Position) > CatchUpDistance * CatchUpDistance ||
                        ant.FailedFollowPaths >= MaxFollowFailures)
                    {
                        StopAnt(uid, ant);
                        _transform.SetMapCoordinates(uid, position);
                        continue;
                    }
                }

                if (commander.CurrentOrder == RatKingOrderType.Loose && ant.Target == null &&
                    ant.ScanPhase == _scanPhase)
                {
                    const float huntRange = 9f;
                    var nearest = huntRange;
                    foreach (var candidate in _factions.GetCommanderHuntTargets(uid, huntRange))
                    {
                        if (!ValidTarget(uid, owner, candidate, out var distance) || distance > nearest)
                            continue;

                        nearest = distance;
                        ant.Target = candidate;
                    }
                }

                // Stop per-tick steering when settled. A wider restart radius prevents
                // the entire group re-registering whenever the commander takes a step.
                if (ant.Target == null)
                {
                    var following = TryComp<NPCSteeringComponent>(uid, out var steering);
                    var radius = following ? 1.5f : 2.25f;
                    if (current.MapId == position.MapId &&
                        Vector2.DistanceSquared(current.Position, position.Position) <= radius * radius)
                    {
                        ant.FailedFollowPaths = 0;
                        if (following)
                            _steering.Unregister(uid, steering);
                        continue;
                    }

                    if (following && _npc.IsAwake(uid))
                        continue;
                }

                if (!_npc.IsAwake(uid))
                    _npc.WakeNPC(uid);

                // NPCCombatSystem handles pursuit, attack cooldowns and line of sight.
                if (ant.Target is { } target)
                {
                    ant.FailedFollowPaths = 0;
                    if (ant.RangedDistance > 0)
                    {
                        var ranged = EnsureComp<NPCRangedCombatComponent>(uid);
                        if (ranged.Target != target)
                        {
                            _steering.Unregister(uid, force: true);
                            ranged.Target = target;
                            ranged.TargetInLOS = false;
                            ranged.LOSAccumulator = 0f;
                            ranged.ShootAccumulator = 0f;
                        }

                        // Close the gap around cover, then stop pathfinding once in firing range.
                        var range = ranged.TargetInLOS ? ant.RangedDistance : 1f;
                        if (Transform(uid).Coordinates.TryDistance(EntityManager,
                                Transform(target).Coordinates, out var gap) && gap > range)
                            _steering.Register(uid, new EntityCoordinates(target, Vector2.Zero)).Range = range;
                        else if (HasComp<NPCSteeringComponent>(uid))
                            _steering.Unregister(uid);
                        continue;
                    }

                    // Following stops outside bite range. Clear that path before pursuit.
                    if (!TryComp<NPCMeleeCombatComponent>(uid, out var combat) ||
                        combat.Target != target)
                        _steering.Unregister(uid, force: true);
                    else if (combat.Status == CombatStatus.TargetUnreachable && ant.RetryDelay <= 0)
                    {
                        _steering.Unregister(uid);
                        ant.RetryDelay = 1f;
                    }
                    EnsureComp<NPCMeleeCombatComponent>(uid).Target = target;
                }
                else
                    _steering.Register(uid, new EntityCoordinates(owner, Vector2.Zero)).Range = 1.5f;
            }
        }

        public override void DoCommandCallout(EntityUid uid, RatKingComponent component)
        {
            base.DoCommandCallout(uid, component);
            if (component.AntCommander)
            {
                var order = component.CurrentOrder switch
                {
                    RatKingOrderType.Stay => "antagonizer-stay",
                    RatKingOrderType.Follow => "antagonizer-follow",
                    RatKingOrderType.CheeseEm => "antagonizer-attack",
                    _ => "antagonizer-loose",
                };
                _chat.TrySendInGameICMessage(uid, Loc.GetString(order), InGameICChatType.Speak, true);
                return;
            }

            if (!component.OrderCallouts.TryGetValue(component.CurrentOrder, out var datasetId) ||
                !PrototypeManager.TryIndex<DatasetPrototype>(datasetId, out var datasetPrototype))
                return;

            var msg = Random.Pick(datasetPrototype.Values);
            _chat.TrySendInGameICMessage(uid, msg, InGameICChatType.Speak, true);
        }
    }
}
