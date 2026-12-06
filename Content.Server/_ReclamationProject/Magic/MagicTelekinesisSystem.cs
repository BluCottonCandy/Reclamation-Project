using Content.Shared._Misfits.Interaction;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Actions;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Popups;
using Content.Shared.Weapons.Misc;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - the Telekinesis spell works like the Telekinesis mutation: for a while (30 s, longer
/// Empowered) the caster can reach things at range and gets the mind tether (grab an item or a person and drag it,
/// use it on someone else to hurl what you hold). When it ends, only what the spell added is taken away, so a real
/// Telekinesis mutation is never stripped. The tether (spell or mutation) also grabs fusion cores instantly: out of
/// someone's worn power armour, out of an empty suit, or a loose core straight into your hand.
/// </summary>
public sealed class MagicTelekinesisSystem : EntitySystem
{
    [Dependency] private readonly MagicSystem _magic = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedTetherGunSystem _tether = default!;
    [Dependency] private readonly Content.Server._ReclamationProject.PowerArmor.FusionCorePoweredSystem _fusionCore = default!;
    [Dependency] private readonly Content.Shared.Hands.EntitySystems.SharedHandsSystem _hands = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly Content.Shared.Tag.TagSystem _tag = default!;
    [Dependency] private readonly Robust.Shared.Containers.SharedContainerSystem _containers = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;

    private const string Action = "ActionMutationTelekinesis";
    private static readonly Color TetherColor = Color.FromHex("#b77bff");
    private static readonly Robust.Shared.Prototypes.ProtoId<Content.Shared.Tag.TagPrototype> FusionCoreTag = "N14FusionCore";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicTelekinesisSpellEvent>(OnCast);
        // Before the mutation's own handler, so a power armour target loses its core instead of being dragged.
        // On every Telekinesis user (spell or mutation): both have the mind tether. (The mutation system already
        // owns TelekinesisComponent + this event, and the engine allows one handler per component and event.)
        SubscribeLocalEvent<TetherGunComponent, TelekinesisActionEvent>(OnTether,
            before: new[] { typeof(TelekinesisSystem) });
    }

    private void OnCast(MagicTelekinesisSpellEvent args)
    {
        if (args.Handled)
            return;
        var user = args.Performer;
        // A real Telekinesis mutation already does all of this: nothing to add, nothing paid.
        if (HasComp<TelekinesisComponent>(user) && !HasComp<MagicGrantedTelekinesisComponent>(user))
        {
            _magic.Notify(user, Loc.GetString("magic-telekinesis-already"));
            return;
        }
        if (!_magic.TryPayForSpell(args.Action, user))
            return;
        args.Handled = true;

        var power = TryComp<MagicCasterComponent>(user, out var caster) ? caster.LastPower : 1f;
        var granted = EnsureComp<MagicGrantedTelekinesisComponent>(user);
        granted.End = _timing.CurTime + TimeSpan.FromSeconds(args.Seconds * power);
        if (!HasComp<TelekinesisComponent>(user))
        {
            AddComp<TelekinesisComponent>(user);
            granted.AddedTelekinesis = true;
        }
        if (!HasComp<TetherGunComponent>(user))
        {
            var gun = AddComp<TetherGunComponent>(user);
            gun.LineColor = TetherColor;
            Dirty(user, gun);
            granted.AddedTether = true;
        }
        if (granted.Action == null)
            _actions.AddAction(user, ref granted.Action, Action);
        _magic.CastFlash(user, MagicClass.Psychic);
        _magic.Notify(user, Loc.GetString("magic-telekinesis-start", ("seconds", (int) (args.Seconds * power))), PopupType.Medium);
    }

    /// <summary>
    /// The tether grabs fusion cores instantly: from someone's worn power armour, from a suit nobody is wearing,
    /// or a loose core. The core flies into your hand and nothing is dragged.
    /// </summary>
    private void OnTether(Entity<TetherGunComponent> ent, ref TelekinesisActionEvent args)
    {
        var user = args.Performer;
        var target = args.Target;
        if (target == user)
            return;

        if (_fusionCore.YankCoreFromWearer(target, user) is { } core)
        {
            _hands.TryPickupAnyHand(user, core);
            _magic.Notify(target, Loc.GetString("magic-telekinesis-core-yanked"), PopupType.LargeCaution);
            _adminLog.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(user):player} tore the fusion core out of {ToPrettyString(target):target}'s power armour with Telekinesis");
        }
        else if (_fusionCore.TryRemoveCoreFromSuit(target, user))
        {
            _magic.Notify(user, Loc.GetString("magic-telekinesis-core-grabbed"));
            _adminLog.Add(LogType.Action, LogImpact.Low,
                $"{ToPrettyString(user):player} pulled the fusion core out of {ToPrettyString(target):target} with Telekinesis");
        }
        else if (_tag.HasTag(target, FusionCoreTag) && !_containers.IsEntityInContainer(target)
                 && _hands.TryPickupAnyHand(user, target))
        {
            _magic.Notify(user, Loc.GetString("magic-telekinesis-core-grabbed"));
        }
        else
        {
            return;
        }

        // Aim the mutation's handler at the caster: it treats that as "let go", so nothing is dragged too.
        args.Target = user;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var ending = new List<(EntityUid, MagicGrantedTelekinesisComponent)>();
        var query = EntityQueryEnumerator<MagicGrantedTelekinesisComponent>();
        while (query.MoveNext(out var uid, out var granted))
        {
            if (now >= granted.End)
                ending.Add((uid, granted));
        }
        foreach (var (uid, granted) in ending)
            End(uid, granted);
    }

    /// <summary>The spell wears off: only what it added is removed.</summary>
    private void End(EntityUid uid, MagicGrantedTelekinesisComponent granted)
    {
        if (granted.AddedTether && TryComp<TetherGunComponent>(uid, out var gun))
        {
            _tether.StopTether(uid, gun);
            RemComp<TetherGunComponent>(uid);
        }
        if (granted.AddedTelekinesis)
            RemComp<TelekinesisComponent>(uid);
        if (granted.Action != null)
            _actions.RemoveAction(uid, granted.Action);
        RemComp<MagicGrantedTelekinesisComponent>(uid);
        _magic.Notify(uid, Loc.GetString("magic-telekinesis-end"));
    }
}

/// <summary>Telekinesis given by the spell (not a mutation): what was added, and when it wears off.</summary>
[RegisterComponent]
public sealed partial class MagicGrantedTelekinesisComponent : Component
{
    [ViewVariables] public TimeSpan End;
    [ViewVariables] public bool AddedTelekinesis;
    [ViewVariables] public bool AddedTether;
    [ViewVariables] public EntityUid? Action;
}
