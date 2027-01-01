using System.Numerics;
using Content.Server._ReclamationProject.Minutemen;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Shared._ReclamationProject.Pack;
using Content.Server.Chat.Systems;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Shared._NC.Mountable;
using Content.Shared._NC.Mountable.Components;
using Content.Shared._Misfits.NPC;
using Content.Shared._Misfits.NPC.Components;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Prototypes;
using Content.Shared.Chat;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Pointing;
using Content.Shared.Projectiles;
using Content.Server.Weapons.Ranged.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Systems
{

    /// <summary>
    ///     Handles NPC followers every tick
    ///     Its update methods and inits are called right after
    ///     <see cref="NPCSystem"/>
    ///
    ///     Organized into a partial class
    ///     just to logically seperate what it and the NPCsystem class does
    ///
    /// </summary>
    // TODO: make this its own enitity system to decouple from NPC system
    public sealed partial class NPCSystem : EntitySystem
    {
        [Dependency] private readonly ChatSystem _chat = default!;
        [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
        [Dependency] private readonly NpcFactionSystem _npcFaction = default!;
        [Dependency] private readonly NPCRetaliationSystem _npcRetaliation = default!;
        [Dependency] private readonly SharedPopupSystem _popup = default!;
        [Dependency] private readonly SharedSpecialSystem _special = default!;
        [Dependency] private readonly SharedTransformSystem _transform = default!;
        [Dependency] private readonly NPCSteeringSystem _companionSteering = default!;
        private float _companionTimer;
        private const string IdleTimeKey = "IdleTime";
        private const string FollowIdleTargetKey = "FollowIdleTarget";
        private const string HoldPositionCompoundId = "HoldPositionCompound";
        private const float AutoHoldResumeRange = 3f;
        private const float NeutralDetectionInterval = 0.5f;
        private const float NeutralDetectionRange = 8f;
        private float _neutralDetectionAccumulator;
        private void FollowerSystemInit()
        {
            BuildCompoundFamilies();

            SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

            SubscribeLocalEvent<GetVerbsEvent<Verb>>(AddNpcOrderVerbs);
            SubscribeLocalEvent<FollowerCommanderComponent, AttackAttemptEvent>(OnCommanderAttackAttempt);
            SubscribeLocalEvent<FollowerCommanderComponent, DamageChangedEvent>(OnCommanderDamaged);
            SubscribeLocalEvent<FollowerCommanderComponent, DisarmedEvent>(OnCommanderDisarmed);
            SubscribeLocalEvent<FollowerCommanderComponent, AfterPointedAtEvent>(OnCommanderPointedAt);
            SubscribeLocalEvent<ProjectileComponent, AfterProjectileHitEvent>(OnCommanderProjectileHit);
            SubscribeLocalEvent<FollowerCommanderComponent, HitscanHitEntityEvent>(OnCommanderHitscanHit);
            SubscribeLocalEvent<RecruitedFollowerComponent, DamageChangedEvent>(OnFollowerDamaged);
            SubscribeLocalEvent<RecruitedFollowerComponent, ComponentShutdown>(OnRecruitedFollowerShutdown);
            SubscribeLocalEvent<RecruitedFollowerComponent, MountMovementControlAttemptEvent>(OnFollowerMountMovementControlAttempt);
            SubscribeLocalEvent<FollowerCommanderComponent, ComponentStartup>(OnCommanderStartup);
            SubscribeAllEvent<IssueFollowerOrderMessage>(OnIssueFollowerOrder);
            SubscribeLocalEvent<BrotherhoodHoundmasterComponent, ComponentStartup>(OnHoundmasterStartup);
            SubscribeLocalEvent<BrotherhoodHoundCrateComponent, Content.Shared.Interaction.ActivateInWorldEvent>(OnOpenHoundCrate);
            SubscribeLocalEvent<FollowerAutoRecruitComponent, ComponentStartup>(OnFollowerAutoRecruitStartup);
        }

        private List<EntityUid>? _followersToHold;

        private readonly Dictionary<string, (string Follow, string Passive, string Neutral)> _compoundFamilies = new();


        private void FollowerUpdate(float frameTime)
        {
            UpdateFollowerNoPathTimeout(frameTime);
            UpdateAutoHeldFollowers();
            UpdateNeutralEscortDetection(frameTime);
            UpdateGridTeleports(frameTime);

        }

        private void UpdateCompanion(EntityUid uid, RecruitedFollowerComponent recruited, HTNComponent htn)
        {
            var owner = recruited.Commander;
            if (TerminatingOrDeleted(owner) || !_mobState.IsAlive(owner) || !_mobState.IsAlive(uid) ||
                HasComp<ActorComponent>(uid) || Transform(owner).ParentUid == uid ||
                (TryComp<MountableComponent>(uid, out var mount) && mount.RiderControlsMovement))
            {
                recruited.LastOwnerPosition = null;
                recruited.FailedFollowPaths = 0;
                return;
            }

            var ownerTransform = Transform(owner);
            var position = _transform.GetMapCoordinates(owner, ownerTransform);
            var jumped = CompanionMovement.OwnerMoved(recruited.LastOwnerPosition, recruited.LastOwnerGrid,
                position, ownerTransform.GridUid);
            recruited.LastOwnerPosition = position;
            recruited.LastOwnerGrid = ownerTransform.GridUid;

            var current = _transform.GetMapCoordinates(uid, Transform(uid));
            var fighting = HasComp<NPCMeleeCombatComponent>(uid) || HasComp<NPCRangedCombatComponent>(uid);
            var following = TryComp<NPCSteeringComponent>(uid, out var path) && path.Coordinates.EntityId == owner;
            recruited.RetryDelay -= CompanionMovement.Interval;
            if (!fighting && following && path!.Status == SteeringStatus.NoPath && recruited.RetryDelay <= 0)
            {
                _companionSteering.Unregister(uid, path);
                if (HasComp<NPCSteeringComponent>(uid))
                    return;
                path = null;
                following = false;
            }

            if (jumped || current.MapId != position.MapId ||
                (!fighting && CompanionMovement.NeedsCatchUp(current, position, recruited.FailedFollowPaths)))
            {
                _transform.SetMapCoordinates(uid, position);
                OnFollowerWarped(uid);
                return;
            }

            // Let the existing order planner own pursuit and obstacle interactions.
            if (fighting || (path != null && path.Coordinates.EntityId != owner))
            {
                recruited.FailedFollowPaths = 0;
                return;
            }

            if (CompanionMovement.Settled(current, position, following))
            {
                recruited.FailedFollowPaths = 0;
                if (following)
                    _companionSteering.Unregister(uid, path);
                return;
            }

            if (!IsAwake(uid))
                WakeNPC(uid, htn);
            if (!following)
                CompanionMovement.Follow(_companionSteering, uid, owner);
            else
                path!.Range = CompanionMovement.StopRange;
        }

        private void UpdateFollowerNoPathTimeout(float frameTime)
        {
            _companionTimer -= frameTime;
            var updateCompanions = _companionTimer <= 0;
            if (updateCompanions)
                _companionTimer = CompanionMovement.Interval;

            var query = EntityQueryEnumerator<RecruitedFollowerComponent, HTNComponent>();
            while (query.MoveNext(out var follower, out var recruited, out var htn))
            {
                if (!CanCommandAnimalFollower(recruited.Commander, follower))
                {
                    StopFollowingUser(follower, recruited.Commander, htn, showPopup: false);
                    continue;
                }
                if (recruited.Order == FollowerOrderType.HoldPosition)
                {
                    recruited.NoPathAccumulator = 0f;
                    continue;
                }

                // Militia responders retain their original timeout and grid-transfer behavior.
                if (!HasComp<MilitiaResponderComponent>(follower))
                {
                    if (updateCompanions)
                        UpdateCompanion(follower, recruited, htn);
                    continue;
                }

                if (TryComp<NPCSteeringComponent>(follower, out var steering) &&
                    steering.Status == SteeringStatus.NoPath)
                {
                    recruited.NoPathAccumulator += frameTime;
                }
                else
                {
                    recruited.NoPathAccumulator = 0f;
                }

                if (recruited.NoPathAccumulator >= recruited.NoPathTimeoutSeconds)
                {
                    _followersToHold ??= new List<EntityUid>();
                    _followersToHold.Add(follower);
                }
            }

            if (_followersToHold == null)
                return;

            foreach (var follower in _followersToHold)
            {
                if (!TryComp<RecruitedFollowerComponent>(follower, out var recruited) ||
                    !TryComp<HTNComponent>(follower, out var htn))
                    continue;

                recruited.NoPathAccumulator = 0f;
                ApplyFollowerOrder(follower, recruited.Commander, htn, recruited, FollowerOrderType.HoldPosition);
                recruited.WasAutoHeld = true;
                _popup.PopupEntity(Loc.GetString("npc-follower-lost"), follower, recruited.Commander, PopupType.Small);
            }

            _followersToHold.Clear();
        }

        private void UpdateNeutralEscortDetection(float frameTime)
        {
            _neutralDetectionAccumulator += frameTime;
            if (_neutralDetectionAccumulator < NeutralDetectionInterval)
                return;
            _neutralDetectionAccumulator = 0f;

            var commanders = new Dictionary<EntityUid, (Vector2 Pos, NpcFactionMemberComponent? Faction)>();
            var followerQuery = EntityQueryEnumerator<RecruitedFollowerComponent>();
            while (followerQuery.MoveNext(out _, out var recruited))
            {
                if (recruited.Order != FollowerOrderType.Neutral || commanders.ContainsKey(recruited.Commander))
                    continue;
                if (TerminatingOrDeleted(recruited.Commander))
                    continue;
                TryComp<NpcFactionMemberComponent>(recruited.Commander, out var commanderFaction);
                commanders[recruited.Commander] = (_transform.GetWorldPosition(recruited.Commander), commanderFaction);
            }

            if (commanders.Count == 0)
                return;

            var handled = new HashSet<EntityUid>();
            var targetQuery = EntityQueryEnumerator<NpcFactionMemberComponent, MobStateComponent>();
            while (targetQuery.MoveNext(out var target, out var targetFaction, out _))
            {
                if (handled.Count == commanders.Count)
                    break;
                if (!_mobState.IsAlive(target))
                    continue;

                var targetPos = _transform.GetWorldPosition(target);

                foreach (var (commander, (commanderPos, commanderFaction)) in commanders)
                {
                    if (handled.Contains(commander) || target == commander)
                        continue;
                    if ((targetPos - commanderPos).Length() > NeutralDetectionRange)
                        continue;
                    if (!_npcFaction.IsEntityHostile((target, targetFaction), (commander, commanderFaction)))
                        continue;

                    IssueNeutralEscortTarget(commander, target, "ProximityDetection");
                    handled.Add(commander);
                }
            }
        }

        private void UpdateAutoHeldFollowers()
        {
            var query = EntityQueryEnumerator<RecruitedFollowerComponent, HTNComponent>();
            while (query.MoveNext(out var follower, out var recruited, out var htn))
            {
                if (!recruited.WasAutoHeld || recruited.Order != FollowerOrderType.HoldPosition)
                    continue;
                if (TerminatingOrDeleted(recruited.Commander))
                    continue;
                var dist = (_transform.GetWorldPosition(follower) - _transform.GetWorldPosition(recruited.Commander)).Length();
                if (dist <= AutoHoldResumeRange)
                    ApplyFollowerOrder(follower, recruited.Commander, htn, recruited, FollowerOrderType.Follow);
            }
        }

        public void OnFollowerWarped(EntityUid follower)
        {
            if (!TryComp<RecruitedFollowerComponent>(follower, out var recruited) ||
                !TryComp<HTNComponent>(follower, out var htn))
                return;

            if (!HasComp<MilitiaResponderComponent>(follower))
            {
                _companionSteering.Unregister(follower, force: true);
                recruited.LastOwnerPosition = null;
                recruited.FailedFollowPaths = 0;
                recruited.RetryDelay = 0;
                if (!HasComp<ActorComponent>(follower) && !IsAwake(follower) &&
                    !(TryComp<MountableComponent>(follower, out var mount) && mount.RiderControlsMovement))
                    WakeNPC(follower, htn);
            }

            if (recruited.WasAutoHeld)
                ApplyFollowerOrder(follower, recruited.Commander, htn, recruited, FollowerOrderType.Follow);
            else
                _htn.Replan(htn);
        }

        private void AddPackReleaseVerbs(GetVerbsEvent<Verb> args)
        {
            if (!HasComp<PackMemberComponent>(args.User))
                return;

            var category = new VerbCategory("pack-release-animal");
            var query = AllEntityQuery<RecruitedFollowerComponent>();
            var index = 0;
            while (query.MoveNext(out var follower, out var recruited))
            {
                if (recruited.Commander != args.User || !HasComp<PackAnimalComponent>(follower) ||
                    TerminatingOrDeleted(follower))
                    continue;

                var animal = follower;
                args.Verbs.Add(new Verb
                {
                    Category = category,
                    Text = Loc.GetString("pack-release-animal-entry", ("animal", Name(animal)), ("number", ++index)),
                    Act = () => ReleasePackAnimal(args.User, animal),
                });
            }
        }

        private void ReleasePackAnimal(EntityUid commander, EntityUid animal)
        {
            if (!HasComp<PackMemberComponent>(commander) ||
                !TryComp<RecruitedFollowerComponent>(animal, out var recruited) || recruited.Commander != commander ||
                TerminatingOrDeleted(animal))
                return;

            if (TryComp<HTNComponent>(animal, out var htn))
                StopFollowingUser(animal, commander, htn, showPopup: false);
            else
                RemComp<RecruitedFollowerComponent>(animal);

            _popup.PopupEntity(Loc.GetString("pack-animal-released", ("animal", Name(animal))), commander, commander);
        }

        private void AddNpcOrderVerbs(GetVerbsEvent<Verb> args)
        {
            if (!args.CanAccess || !args.CanInteract)
                return;

            if (args.User == args.Target)
            {
                AddPackReleaseVerbs(args);
                AddMilitiaReleaseVerbs(args);
                return;
            }

            if (HasComp<ActorComponent>(args.Target))
                return;

            if (TryComp<NpcFactionMemberComponent>(args.Target, out var member)
                    && member.FriendlyOrderable
                    && _npcFaction.IsEntityFriendly(args.Target, args.User))
            {
                var start = new Verb()
                {
                    Text = Loc.GetString("npc-order-start"),
                    Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/sentient.svg.192dpi.png")),
                    Act = () => WakeNPC(args.Target)
                };

                var stop = new Verb()
                {
                    Text = Loc.GetString("npc-order-stop"),
                    Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/sentient.svg.192dpi.png")),
                    Act = () => SleepNPC(args.Target, removeSound: false)
                };

                if (IsAwake(args.Target))
                {
                    args.Verbs.Add(stop);
                }
                else
                {
                    args.Verbs.Add(start);
                }
            }

            if (!TryComp<HTNComponent>(args.Target, out var htn) ||
                !TryComp<NpcFactionMemberComponent>(args.Target, out member))
            {
                return;
            }

            if (TryComp<RecruitedFollowerComponent>(args.Target, out var recruited))
            {
                if (recruited.Commander != args.User)
                    return;

                if (TryComp<BrotherhoodHoundComponent>(args.Target, out var dog) && dog.Waiting)
                {
                    args.Verbs.Add(new Verb
                    {
                        Text = Loc.GetString("npc-order-follow-neutral"),
                        Act = () => CallWaitingHound(args.User, args.Target)
                    });
                    return;
                }

                var stopFollowing = new Verb
                {
                    Text = Loc.GetString("npc-order-stop-following-neutral"),
                    Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/close.svg.192dpi.png")),
                    Act = () => StopFollowingUser(args.Target, args.User, htn)
                };

                args.Verbs.Add(stopFollowing);
                return;
            }

            if (!CanRecruitNeutralFollower(args.User, args.Target, htn, member))
                return;

            var currentCount = GetFollowerCountForCommander(args.User);
            var maxCount = GetNeutralFollowerCapacity(args.User);

            var follow = new Verb()
            {
                Text = Loc.GetString("npc-order-follow-neutral"),
                Message = Loc.GetString("npc-order-follow-neutral-count", ("current", currentCount), ("max", maxCount)),
                Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/open.svg.192dpi.png")),
                Act = () => StartFollowingUser(args.Target, args.User, htn)
            };

            args.Verbs.Add(follow);
        }

        private bool IsPackAnimal(EntityUid animal) =>
            HasComp<PackAnimalComponent>(animal) || _npcFaction.IsMember(animal, "PackMenagerie");

        private readonly Dictionary<string, bool> _deathclawFollowerPrototypes = new();

        public bool CanCommandAnimalFollower(EntityUid commander, EntityUid follower)
        {
            if (HasComp<BrotherhoodHoundComponent>(follower))
                return TryComp<BrotherhoodHoundmasterComponent>(commander, out var handler) &&
                       Array.IndexOf(handler.Hounds, follower) >= 0;

            if (TryComp<Content.Server._ReclamationProject.Cryptids.HunterBrahdoComponent>(follower, out var horse) && horse.Keeper != null)
                return horse.Keeper == commander;

            // Settlers answer only their Forged escort orders after branding.
            if (HasComp<Content.Server._ReclamationProject.Minutemen.SettlementResidentComponent>(follower))
                return false;

            TryComp<Content.Shared._ReclamationProject.Pack.PackMemberComponent>(commander, out var pack);
            if (MetaData(follower).EntityPrototype is not { } prototype)
                return true;
            if (prototype.ID == "PackGhoulrillaKing")
                return pack?.CanCommandKing == true;
            if (_deathclawFollowerPrototypes.TryGetValue(prototype.ID, out var cachedDeathclaw))
                return !cachedDeathclaw || pack?.CanCommandDeathclaw == true;
            var deathclaw = false;
            foreach (var (id, _) in _prototypeManager.EnumerateAllParents<EntityPrototype>(prototype.ID, includeSelf: true))
            {
                if (id != "N14MobDeathclaw")
                    continue;
                deathclaw = true;
                break;
            }
            _deathclawFollowerPrototypes[prototype.ID] = deathclaw;
            return !deathclaw || pack?.CanCommandDeathclaw == true;
        }

        private bool CanRecruitNeutralFollower(EntityUid user, EntityUid target, HTNComponent htn, NpcFactionMemberComponent targetFaction)
        {
            if (!CanCommandAnimalFollower(user, target))
                return false;

            if (HasComp<BrotherhoodHoundmasterComponent>(user) && !HasComp<BrotherhoodHoundComponent>(target))
                return false;

            if (TryComp<Content.Server._ReclamationProject.Cryptids.HunterBrahdoComponent>(target, out var horse) && horse.Keeper != null)
                return horse.Keeper == user && !HasComp<RecruitedFollowerComponent>(target);

            if (HasComp<Content.Shared._ReclamationProject.Intelligence.OverriddenRobotComponent>(target))
                return false;

            if (!TryComp<NpcFactionMemberComponent>(user, out var userFaction))
                return false;

            if (HasComp<BrotherhoodHoundComponent>(target))
                return _mobState.IsAlive(target) && !HasComp<RecruitedFollowerComponent>(target);

            var packMember = HasComp<Content.Shared._ReclamationProject.Pack.PackMemberComponent>(user);
            var packCompanion = packMember &&
                HasComp<Content.Shared._ReclamationProject.Pack.PackAnimalComponent>(target) &&
                _npcFaction.ContainsFaction(target, "Pack", targetFaction);

            if (packMember && !packCompanion &&
                _special.GetEffective(user, SpecialStat.Charisma) < _special.GetTuning().CharismaNeutralFollowerMinimum)
                return false;

            if (TryComp<RecruitedFollowerComponent>(target, out var recruited) &&
                recruited.Commander != user)
            {
                return false;
            }

            var followerCount = GetFollowerCountForCommander(user);
            var followerCapacity = GetNeutralFollowerCapacity(user);
            if (followerCount >= followerCapacity)
                return false;

            // An additional faction or temporary aggro can make the generic hostility
            // check reject an allied Pack companion after its follow order is cleared.
            if (!packCompanion &&
                (_npcFaction.IsEntityHostile((target, null), (user, userFaction)) ||
                 _npcFaction.IsEntityHostile((user, null), (target, targetFaction))))
            {
                return false;
            }

            var rootTask = htn.RootTask.Task;
            if (!SupportsOrderedFollowRoot(rootTask))
                return false;

            return true;
        }

        public void BindHunterMount(EntityUid target, EntityUid user)
        {
            Comp<Content.Server._ReclamationProject.Cryptids.HunterBrahdoComponent>(target).Keeper = user;
            StartFollowingUser(target, user, Comp<HTNComponent>(target));
        }

        private void StartFollowingUser(EntityUid target, EntityUid user, HTNComponent htn)
        {
            if (!CanCommandAnimalFollower(user, target))
                return;

            if (TryComp<RecruitedFollowerComponent>(target, out var existingRecruited))
            {
                if (existingRecruited.Commander != user)
                    return;

                return;
            }

            var followerCount = GetFollowerCountForCommander(user);
            var followerCapacity = GetNeutralFollowerCapacity(user);
            if (followerCount >= followerCapacity && !HasComp<BrotherhoodHoundComponent>(target) &&
                !(TryComp<Content.Server._ReclamationProject.Cryptids.HunterBrahdoComponent>(target, out var mount) && mount.Keeper == user))
            {
                _popup.PopupEntity(Loc.GetString("npc-order-follow-cap-reached"), target, user, PopupType.Small);
                return;
            }

            if (!TryComp<NpcFactionMemberComponent>(target, out var targetFaction) ||
                !CanRecruitNeutralFollower(user, target, htn, targetFaction))
                return;

            _npcFaction.AddFriendlyEntity(target, user);
            _npcFaction.IgnoreEntity(target, user);
            var recruited = EnsureComp<RecruitedFollowerComponent>(target);
            recruited.Commander = user;
            if (string.IsNullOrEmpty(recruited.OriginalRootTask))
                recruited.OriginalRootTask = htn.RootTask.Task;

            ApplyFollowerOrder(target, user, htn, recruited, FollowerOrderType.Follow);
            EstablishCoFollowerIgnores(target, user);
            UpdateCommanderFollowerCount(user);
            if (HasComp<Content.Server._ReclamationProject.Cryptids.HunterBrahdoComponent>(target))
                return;
            _popup.PopupEntity(Loc.GetString("npc-order-followed-neutral"), target, user, PopupType.Small);
            _chat.TrySendInGameICMessage(user, Loc.GetString("npc-order-response-recruit"), InGameICChatType.Speak, false);
        }

        public void RecruitMilitiaResponder(EntityUid soldier, EntityUid leader)
        {
            var htn = Comp<HTNComponent>(soldier);
            _npcFaction.AddFriendlyEntity(soldier, leader);
            _npcFaction.IgnoreEntity(soldier, leader);
            var follower = EnsureComp<RecruitedFollowerComponent>(soldier);
            follower.Commander = leader;
            follower.OriginalRootTask = htn.RootTask.Task;
            ApplyFollowerOrder(soldier, leader, htn, follower, FollowerOrderType.MilitiaGuard);
            EstablishCoFollowerIgnores(soldier, leader);
            UpdateCommanderFollowerCount(leader);
            var command = Comp<FollowerCommanderComponent>(leader);
            command.MilitiaResponders++;
            Dirty(leader, command);
        }

        private void AddMilitiaReleaseVerbs(GetVerbsEvent<Verb> args)
        {
            if (!TryComp<FollowerCommanderComponent>(args.User, out var leader) || leader.MilitiaResponders == 0)
                return;
            var category = new VerbCategory("mm-soldier-dismiss");
            var soldiers = EntityQueryEnumerator<MilitiaResponderComponent, RecruitedFollowerComponent>();
            var index = 0;
            while (soldiers.MoveNext(out var uid, out _, out var follower))
            {
                if (follower.Commander != args.User || TerminatingOrDeleted(uid))
                    continue;
                var soldier = uid;
                args.Verbs.Add(new Verb
                {
                    Category = category,
                    Text = Loc.GetString("pack-release-animal-entry", ("animal", Name(uid)), ("number", ++index)),
                    Act = () =>
                    {
                        if (TryComp<RecruitedFollowerComponent>(soldier, out var current) && current.Commander == args.User)
                            QueueDel(soldier);
                    },
                });
            }
        }

        private void OnFollowerAutoRecruitStartup(Entity<FollowerAutoRecruitComponent> ent, ref ComponentStartup args)
        {
            var pet = ent.Owner;
            var commander = ent.Comp.Commander;
            RemCompDeferred<FollowerAutoRecruitComponent>(ent);

            if (!CanCommandAnimalFollower(commander, pet))
                return;

            if (TryComp<Content.Shared._ReclamationProject.Pack.PackMemberComponent>(commander, out var pack) &&
                GetFollowerCountForCommander(commander) >= GetNeutralFollowerCapacity(commander))
                return;

            if (!TryComp<HTNComponent>(pet, out var htn))
                return;

            _npcFaction.AddFriendlyEntity(pet, commander);
            _npcFaction.IgnoreEntity(pet, commander);

            var recruited = EnsureComp<RecruitedFollowerComponent>(pet);
            recruited.Commander = commander;
            if (string.IsNullOrEmpty(recruited.OriginalRootTask))
                recruited.OriginalRootTask = htn.RootTask.Task;

            var initialOrder = TryComp<BrotherhoodHoundComponent>(pet, out var dog) && dog.Waiting
                ? FollowerOrderType.HoldPosition
                : FollowerOrderType.Follow;
            ApplyFollowerOrder(pet, commander, htn, recruited, initialOrder);
            EstablishCoFollowerIgnores(pet, commander);
            UpdateCommanderFollowerCount(commander);
        }

        private void StopFollowingUser(EntityUid target, EntityUid user, HTNComponent htn, bool showPopup = true)
        {
            if (!TryComp<RecruitedFollowerComponent>(target, out var recruited) ||
                recruited.Commander != user)
            {
                return;
            }

            if (HasComp<MilitiaResponderComponent>(target))
            {
                QueueDel(target);
                return;
            }

            _companionSteering.Unregister(target, force: true);
            SleepNPC(target, htn);
            htn.Blackboard.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
            ClearFollowBlackboardState(htn);
            if (!string.IsNullOrEmpty(recruited.OriginalRootTask))
                htn.RootTask.Task = recruited.OriginalRootTask;

            CleanupCoFollowerIgnores(target, user);
            _npcFaction.RemoveFriendlyEntity(target, user);
            _npcFaction.UnignoreEntity(target, user);
            RemComp<RecruitedFollowerComponent>(target);
            if (_mobState.IsAlive(target))
            {
                _htn.Replan(htn);
                WakeNPC(target, htn);
            }
            if (showPopup)
                _popup.PopupEntity(Loc.GetString("npc-order-stopped-following-neutral"), target, user, PopupType.Small);
        }

        private void BuildCompoundFamilies()
        {
            _compoundFamilies.Clear();
            foreach (var proto in _prototypeManager.EnumeratePrototypes<HTNCompoundPrototype>())
            {
                if (proto.FollowerFollow == null)
                    continue;

                var follow = proto.FollowerFollow;
                var passive = proto.FollowerPassive ?? follow;
                var neutral = proto.FollowerNeutral ?? follow;
                var entry = (follow, passive, neutral);

                _compoundFamilies[proto.ID] = entry;
                _compoundFamilies[follow] = entry;
                _compoundFamilies[passive] = entry;
                _compoundFamilies[neutral] = entry;
            }
        }

        private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
        {
            if (args.WasModified<EntityPrototype>())
                _deathclawFollowerPrototypes.Clear();

            BuildCompoundFamilies();
        }

        private bool SupportsOrderedFollowRoot(string rootTask)
        {
            return _compoundFamilies.ContainsKey(rootTask);
        }

        private void ClearFollowBlackboardState(HTNComponent htn)
        {
            htn.Blackboard.Remove<float>(IdleTimeKey);
            htn.Blackboard.Remove<EntityCoordinates>(FollowIdleTargetKey);
            htn.Blackboard.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
            htn.Blackboard.Remove<EntityCoordinates>(NPCBlackboard.MovementTarget);
            htn.Blackboard.Remove<EntityCoordinates>(NPCBlackboard.OwnerCoordinates);
            htn.Blackboard.Remove<EntityUid>("Target");
            htn.Blackboard.Remove<EntityCoordinates>("TargetCoordinates");
            htn.Blackboard.Remove<PathResultEvent>("TargetPathfind");
            htn.Blackboard.Remove<PathResultEvent>(NPCBlackboard.PathfindKey);

            if (TryComp<FactionExceptionComponent>(htn.Owner, out var factionException) && factionException.Hostiles.Count > 0)
            {
                var hostilesToClear = new List<EntityUid>(factionException.Hostiles);
                foreach (var hostile in hostilesToClear)
                    _npcFaction.DeAggroEntity((htn.Owner, factionException), hostile);
            }
        }

        private void OnRecruitedFollowerShutdown(Entity<RecruitedFollowerComponent> ent, ref ComponentShutdown args)
        {
            if (Deleted(ent.Comp.Commander) ||
                !TryComp<FollowerCommanderComponent>(ent.Comp.Commander, out var commander))
            {
                return;
            }

            if (ent.Comp.OriginalRootTask == "MilitiaResponderCompound")
            {
                commander.MilitiaResponders = Math.Max(0, commander.MilitiaResponders - 1);
                Dirty(ent.Comp.Commander, commander);
            }

            if (commander.FollowerCount <= 1)
            {
                if (commander.InnateFollowerCapacity <= 0)
                {
                    RemCompDeferred<FollowerCommanderComponent>(ent.Comp.Commander);
                    return;
                }

                commander.FollowerCount = 0;
                Dirty(ent.Comp.Commander, commander);
                return;
            }

            commander.FollowerCount--;
            Dirty(ent.Comp.Commander, commander);
        }

        private void OnFollowerMountMovementControlAttempt(Entity<RecruitedFollowerComponent> ent, ref MountMovementControlAttemptEvent args)
        {
            if (args.Rider != ent.Comp.Commander)
                args.Cancelled = true;
        }

        private void OnIssueFollowerOrder(IssueFollowerOrderMessage msg, EntitySessionEventArgs args)
        {
            if (args.SenderSession.AttachedEntity is { } commander)
                IssueFollowerOrder(commander, msg.Order);
        }

        public void IssueFollowerOrder(EntityUid commander, FollowerOrderType order)
        {
            var packOrder = order is FollowerOrderType.PackGuard or FollowerOrderType.PackHunt;
            if (packOrder && !HasComp<PackMemberComponent>(commander) && !HasComp<BrotherhoodHoundmasterComponent>(commander))
                return;

            var followers = new List<(EntityUid Uid, HTNComponent Htn, RecruitedFollowerComponent Recruited)>();
            var query = EntityQueryEnumerator<RecruitedFollowerComponent, HTNComponent>();
            while (query.MoveNext(out var uid, out var recruited, out var htn))
            {
                if (recruited.Commander != commander || (packOrder && (!IsPackAnimal(uid) || HasComp<ActorComponent>(uid))))
                    continue;

                if (HasComp<MilitiaResponderComponent>(uid) != (order is FollowerOrderType.MilitiaGuard or FollowerOrderType.MilitiaDefend))
                    continue;
                followers.Add((uid, htn, recruited));
            }

            if (followers.Count == 0)
            {
                _popup.PopupEntity(Loc.GetString(packOrder ? "pack-animal-order-none" : "npc-order-command-no-followers"), commander, commander, PopupType.Small);
                return;
            }

            foreach (var (uid, htn, recruited) in followers)
            {
                ApplyFollowerOrder(uid, commander, htn, recruited, order);
            }
            _chat.TrySendInGameICMessage(commander, Loc.GetString(GetFollowerOrderSpeech(order)), InGameICChatType.Speak, false);
            _popup.PopupEntity(Loc.GetString(GetFollowerOrderPopup(order)), commander, commander, PopupType.Small);
        }

        private void ApplyFollowerOrder(EntityUid target, EntityUid commander, HTNComponent htn, RecruitedFollowerComponent recruited, FollowerOrderType order)
        {
            if (!CanCommandAnimalFollower(commander, target))
            {
                StopFollowingUser(target, commander, htn, showPopup: false);
                return;
            }

            if (TryComp<BrotherhoodHoundComponent>(target, out var dog) && dog.Waiting)
            {
                if (order == FollowerOrderType.Follow)
                    dog.Waiting = false;
                else if (order != FollowerOrderType.HoldPosition)
                    return;
            }

            // Guard and Hunt are active follow orders. Reissuing either also releases Passive or Hold.
            var packOrder = order is FollowerOrderType.PackGuard or FollowerOrderType.PackHunt;
            if (packOrder)
            {
                if (order == FollowerOrderType.PackGuard)
                    EnsureComp<PackAnimalGuardComponent>(target);
                else
                    RemComp<PackAnimalGuardComponent>(target);
                order = FollowerOrderType.Follow;
            }

            if (order is FollowerOrderType.MilitiaGuard or FollowerOrderType.MilitiaDefend)
            {
                var sentry = Comp<ScribeFieldTurretComponent>(target);
                sentry.TrackAssailants = order == FollowerOrderType.MilitiaDefend;
                sentry.WitnessedAttacks?.Clear();
                order = FollowerOrderType.Follow;
            }

            if (!HasComp<MilitiaResponderComponent>(target))
            {
                _companionSteering.Unregister(target, force: true);
                recruited.LastOwnerPosition = null;
                recruited.FailedFollowPaths = 0;
                recruited.RetryDelay = 0;
            }

            recruited.Order = order;
            recruited.WasAutoHeld = false;
            recruited.NoPathAccumulator = 0f;
            SleepNPC(target, htn);
            ClearFollowBlackboardState(htn);

            var newRoot = packOrder ? "N14RangedFollowHostileCompound" : MapRootForFollowerOrder(recruited.OriginalRootTask, order);
            htn.RootTask.Task = newRoot;

            if (order is FollowerOrderType.Follow or FollowerOrderType.Passive or FollowerOrderType.Neutral)
                SetBlackboard(target, NPCBlackboard.FollowTarget, new EntityCoordinates(commander, Vector2.Zero), htn);
            else
                htn.Blackboard.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);

            _htn.Replan(htn);
            EnsureComp<InputMoverComponent>(target);

            if (TryComp<MountableComponent>(target, out var mountable) &&
                mountable.RiderControlsMovement)
            {
                return;
            }

            WakeNPC(target, htn);
        }

        private void UpdateCommanderFollowerCount(EntityUid commander)
        {
            var count = GetFollowerCountForCommander(commander);
            var hasCommanderComponent = TryComp<FollowerCommanderComponent>(commander, out var component);

            if (count <= 0)
            {
                if (!hasCommanderComponent)
                    return;

                if (component!.InnateFollowerCapacity <= 0)
                {
                    RemCompDeferred<FollowerCommanderComponent>(commander);
                    return;
                }

                if (component.FollowerCount == 0)
                    return;

                component.FollowerCount = 0;
                Dirty(commander, component);
                return;
            }

            component ??= EnsureComp<FollowerCommanderComponent>(commander);
            if (component.FollowerCount == count)
                return;

            component.FollowerCount = count;
            Dirty(commander, component);
        }

        public int GetFollowerCountForCommander(EntityUid commander)
        {
            var count = 0;
            var query = EntityQueryEnumerator<RecruitedFollowerComponent>();
            while (query.MoveNext(out _, out var recruited))
            {
                if (recruited.Commander == commander)
                    count++;
            }

            return count;
        }

        public int GetNeutralFollowerCapacity(EntityUid commander, FollowerCommanderComponent? component = null)
        {
            if (TryComp<BrotherhoodHoundmasterComponent>(commander, out var handler))
                return handler.Hounds.Length;

            var innateCapacity = Resolve(commander, ref component, false) ? component.InnateFollowerCapacity : 0;
            if (HasComp<Content.Shared._ReclamationProject.Pack.PackMemberComponent>(commander))
                return innateCapacity;

            var charismaCapacity = GetCharismaFollowerCapacity(_special.GetEffective(commander, SpecialStat.Charisma), _special.GetTuning());
            return charismaCapacity + innateCapacity;
        }

        private static int GetCharismaFollowerCapacity(int charisma, SpecialTuningPrototype tuning)
        {
            if (charisma < tuning.CharismaNeutralFollowerMinimum)
                return 0;

            return charisma - tuning.CharismaNeutralFollowerMinimum + 1;
        }

        private static string GetFollowerOrderPopup(FollowerOrderType order)
        {
            return order switch
            {
                FollowerOrderType.Follow => "npc-order-command-follow",
                FollowerOrderType.Passive => "npc-order-command-passive",
                FollowerOrderType.HoldPosition => "npc-order-command-hold-position",
                FollowerOrderType.Neutral => "npc-order-command-neutral",
                FollowerOrderType.PackGuard => "pack-animal-guarding",
                FollowerOrderType.MilitiaGuard => "mm-soldier-guard",
                FollowerOrderType.MilitiaDefend => "mm-soldier-defend",
                FollowerOrderType.PackHunt => "pack-animal-hunting",
                _ => "npc-order-command-follow",
            };
        }

        private static string GetFollowerOrderSpeech(FollowerOrderType order)
        {
            return order switch
            {
                FollowerOrderType.Follow => "npc-order-response-follow",
                FollowerOrderType.Passive => "npc-order-response-passive",
                FollowerOrderType.HoldPosition => "npc-order-response-hold-position",
                FollowerOrderType.Neutral => "npc-order-response-neutral",
                FollowerOrderType.PackGuard => "pack-animal-speech-guard",
                FollowerOrderType.MilitiaGuard => "mm-soldier-order-guard",
                FollowerOrderType.MilitiaDefend => "mm-soldier-order-defend",
                FollowerOrderType.PackHunt => "pack-animal-speech-hunt",
                _ => "npc-order-response-follow",
            };
        }

        private string MapRootForFollowerOrder(string originalRootTask, FollowerOrderType order)
        {
            if (order == FollowerOrderType.HoldPosition)
                return HoldPositionCompoundId;

            if (!_compoundFamilies.TryGetValue(originalRootTask, out var family))
                return originalRootTask;

            return order switch
            {
                FollowerOrderType.Follow => family.Follow,
                FollowerOrderType.Passive => family.Passive,
                FollowerOrderType.Neutral => family.Neutral,
                _ => originalRootTask,
            };
        }

        private void OnCommanderStartup(Entity<FollowerCommanderComponent> ent, ref ComponentStartup args)
        {
            ent.Comp.LastKnownGrid = Transform(ent.Owner).GridUid;
        }

        private void UpdateGridTeleports(float frameTime)
        {
            var query = EntityQueryEnumerator<FollowerCommanderComponent>();
            while (query.MoveNext(out var commander, out var comp))
            {
                var commanderXform = Transform(commander);

                var newGrid = commanderXform.GridUid;
                if (newGrid != comp.LastKnownGrid)
                {
                    var oldGrid = comp.LastKnownGrid;
                    comp.LastKnownGrid = newGrid;

                    if (oldGrid != null && newGrid != null)
                        comp.GridTeleportAccumulator = FollowerCommanderComponent.GridTeleportDelaySeconds;
                }

                if (comp.GridTeleportAccumulator <= 0f)
                    continue;

                comp.GridTeleportAccumulator -= frameTime;
                if (comp.GridTeleportAccumulator > 0f)
                    continue;

                comp.GridTeleportAccumulator = 0f;

                var commanderMapCoords = _transform.GetMapCoordinates(commander, commanderXform);
                var followerQuery = EntityQueryEnumerator<RecruitedFollowerComponent>();
                while (followerQuery.MoveNext(out var follower, out var recruited))
                {
                    if (recruited.Commander != commander || recruited.Order == FollowerOrderType.HoldPosition)
                        continue;

                    if (!HasComp<MilitiaResponderComponent>(follower) || commanderXform.ParentUid == follower)
                        continue;

                    _transform.SetMapCoordinates(follower, commanderMapCoords);
                }
            }
        }

        private void OnCommanderAttackAttempt(Entity<FollowerCommanderComponent> ent, ref AttackAttemptEvent args)
        {
            if (args.Disarm || args.Target is not { } target)
                return;

            IssueNeutralEscortTarget(ent.Owner, target, "CommanderAttack");
        }

        private void OnCommanderProjectileHit(Entity<ProjectileComponent> ent, ref AfterProjectileHitEvent args)
        {
            if (ent.Comp.Shooter is not { } shooter || !HasComp<FollowerCommanderComponent>(shooter))
                return;

            IssueNeutralEscortTarget(shooter, args.Target, "CommanderGunshot");
        }

        private void OnCommanderHitscanHit(Entity<FollowerCommanderComponent> ent, ref HitscanHitEntityEvent args)
        {
            IssueNeutralEscortTarget(ent.Owner, args.Target, "CommanderHitscan");
        }

        private void OnCommanderDamaged(Entity<FollowerCommanderComponent> ent, ref DamageChangedEvent args)
        {
            if (!args.DamageIncreased || args.Origin is not { } attacker)
                return;

            IssueNeutralEscortTarget(ent.Owner, attacker, "CommanderDamaged");
        }

        private void OnCommanderDisarmed(Entity<FollowerCommanderComponent> ent, ref DisarmedEvent args)
        {
            IssueNeutralEscortTarget(ent.Owner, args.Source, "CommanderDisarmed");
        }

        private void OnCommanderPointedAt(Entity<FollowerCommanderComponent> ent, ref AfterPointedAtEvent args)
        {
            IssueNeutralEscortTarget(ent.Owner, args.Pointed, "CommanderPointed");
        }

        private void OnFollowerDamaged(Entity<RecruitedFollowerComponent> ent, ref DamageChangedEvent args)
        {
            if (!args.DamageIncreased ||
                args.Origin is not { } attacker ||
                ent.Comp.Order != FollowerOrderType.Neutral)
            {
                return;
            }

            // Don't issue a co-follower as an escort target.
            if (TryComp<RecruitedFollowerComponent>(attacker, out var attackerRecruited) &&
                attackerRecruited.Commander == ent.Comp.Commander)
                return;

            IssueNeutralEscortTarget(ent.Comp.Commander, attacker, "FollowerDamaged");
        }

        private void IssueNeutralEscortTarget(EntityUid commander, EntityUid target, string reason)
        {
            if (!HasComp<MobStateComponent>(target))
                return;

            var query = EntityQueryEnumerator<RecruitedFollowerComponent, HTNComponent>();
            while (query.MoveNext(out var follower, out var recruited, out var htn))
            {
                if (recruited.Commander != commander || recruited.Order != FollowerOrderType.Neutral)
                    continue;

                SetNeutralEscortTarget(follower, commander, target, htn, reason);
            }
        }

        private void EstablishCoFollowerIgnores(EntityUid newFollower, EntityUid commander)
        {
            var query = EntityQueryEnumerator<RecruitedFollowerComponent>();
            while (query.MoveNext(out var existing, out var recruited))
            {
                if (existing == newFollower || recruited.Commander != commander)
                    continue;
                _npcFaction.IgnoreEntity(newFollower, existing);
                _npcFaction.IgnoreEntity(existing, newFollower);
            }
        }

        private void CleanupCoFollowerIgnores(EntityUid leavingFollower, EntityUid commander)
        {
            var query = EntityQueryEnumerator<RecruitedFollowerComponent>();
            while (query.MoveNext(out var existing, out var recruited))
            {
                if (existing == leavingFollower || recruited.Commander != commander)
                    continue;
                _npcFaction.UnignoreEntity(leavingFollower, existing);
                _npcFaction.UnignoreEntity(existing, leavingFollower);
            }
        }

        private void SetNeutralEscortTarget(EntityUid follower, EntityUid commander, EntityUid target, HTNComponent htn, string reason)
        {
            if (target == follower || target == commander || _npcFaction.IsProtectedFromPackGuard(follower, target))
                return;
            if (TryComp<RecruitedFollowerComponent>(target, out var targetRecruited) && targetRecruited.Commander == commander)
                return;

            if (!_mobState.IsAlive(target))
                return;

            _npcFaction.AggroEntity(follower, target);
            SetBlackboard(follower, NPCBlackboard.CurrentOrderedTarget, target, htn);

            if (TryComp<NPCRetaliationComponent>(follower, out var retaliation))
                _npcRetaliation.TryRetaliate((follower, retaliation), target);
            else
                _htn.Replan(htn);
        }

    }
}
