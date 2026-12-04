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
/// Telekinesis mutation is never stripped. The tether also tears the fusion core out of someone's power armour.
/// </summary>
public sealed class MagicTelekinesisSystem : EntitySystem
{
    [Dependency] private readonly MagicSystem _magic = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedTetherGunSystem _tether = default!;
    [Dependency] private readonly Content.Server._ReclamationProject.PowerArmor.FusionCorePoweredSystem _fusionCore = default!;
    [Dependency] private readonly Content.Shared.Hands.EntitySystems.SharedHandsSystem _hands = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;

    private const string Action = "ActionMutationTelekinesis";
    private static readonly Color TetherColor = Color.FromHex("#b77bff");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicTelekinesisSpellEvent>(OnCast);
        // Before the mutation's own handler, so a power armour target loses its core instead of being dragged.
        SubscribeLocalEvent<MagicGrantedTelekinesisComponent, TelekinesisActionEvent>(OnTether,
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

    /// <summary>The tether on someone in power armour: the fusion core flies into your hand instead.</summary>
    private void OnTether(Entity<MagicGrantedTelekinesisComponent> ent, ref TelekinesisActionEvent args)
    {
        if (args.Target == args.Performer || _fusionCore.YankCoreFromWearer(args.Target, args.Performer) is not { } core)
            return;
        _hands.TryPickupAnyHand(args.Performer, core);
        _magic.Notify(args.Target, Loc.GetString("magic-telekinesis-core-yanked"), PopupType.LargeCaution);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.Performer):player} tore the fusion core out of {ToPrettyString(args.Target):target}'s power armour with Telekinesis");
        // Aim the mutation's handler at the caster: it treats that as "let go", so the wearer isn't dragged too.
        args.Target = args.Performer;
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
