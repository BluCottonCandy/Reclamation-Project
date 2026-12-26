using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.Institute.Files;
using Content.Server.Emp;
using Content.Server.Power.EntitySystems;
using Content.Server.PowerCell;
using Content.Server.Radio;
using Content.Shared._ReclamationProject.Institute.Jammer;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Administration.Logs;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Components;
using Content.Shared.PDA;
using Content.Shared.Popups;
using Content.Shared.PowerCell.Components;
using Content.Shared.Radio;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;

namespace Content.Server._ReclamationProject.Institute.Jammer;

/// <summary>
/// #Reclamation Project - the signal jammer in Institute tablets (user, 2026-12-25). Near a jammer that is on:
///   - radios don't send or receive, unless it's the Institute's own channel or an Institute member's radio;
///   - Pip-Boy messages don't get out or in;
///   - other factions' Overwatch loses its feed, and their maps lose the blip. Institute Overwatch and maps keep working.
/// It keeps going when the tablet is pocketed or dropped, until it's switched off, runs dry or gets hit by an EMP.
/// </summary>
public sealed class InstituteJammerSystem : EntitySystem
{
    [Dependency] private readonly BatterySystem _battery = default!;
    [Dependency] private readonly InstituteFilesSystem _files = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly PowerCellSystem _cells = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    /// <summary>Channels only the Institute hands out. These always get through.</summary>
    private static readonly HashSet<string> InstituteChannels = new() { "InstituteRadio", DirectorChannelSystem.ChannelId };

    private const float UpdateTime = 1f;
    private float _wait;

    // Where the running jammers are. Asked for every radio message, tracked person and map blip, so it's kept ready.
    private readonly List<(MapId Map, Vector2 At, float RangeSquared)> _running = new();
    private uint _runningTick;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteJammerComponent, PdaShowJammerMessage>(OnTabletButton);
        SubscribeLocalEvent<InstituteJammerComponent, InstituteJammerToggleMessage>(OnToggle);
        SubscribeLocalEvent<InstituteJammerComponent, InstituteJammerSettingMessage>(OnSetting);
        SubscribeLocalEvent<InstituteJammerComponent, InstituteJammerEjectMessage>(OnEject);
        SubscribeLocalEvent<InstituteJammerComponent, PowerCellChangedEvent>(OnCellChanged);
        SubscribeLocalEvent<InstituteJammerComponent, EmpPulseEvent>(OnEmp);
        SubscribeLocalEvent<InstituteJammerComponent, DroppedEvent>(OnDropped);
        SubscribeLocalEvent<InstituteJammerComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<RadioSendAttemptEvent>(OnRadioSend);
        SubscribeLocalEvent<RadioReceiveAttemptEvent>(OnRadioReceive);
    }

    public override void Update(float frameTime)
    {
        _wait += frameTime;
        if (_wait < UpdateTime)
            return;

        var passed = _wait;
        _wait = 0f;
        var query = EntityQueryEnumerator<InstituteJammerComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.On && (!_cells.TryGetBatteryFromSlot(uid, out var cell, out var battery) ||
                            !_battery.TryUseCharge(cell.Value, comp.Settings[comp.Setting].Watts * passed, battery)))
            {
                TurnOff((uid, comp), "institute-jammer-dead");
            }

            if (_ui.IsUiOpen(uid, InstituteJammerUiKey.Key))
                SendState((uid, comp));
        }
    }

    #region Is it jammed

    /// <summary>Is this thing or person near a jammer that is on.</summary>
    public bool Jammed(EntityUid uid)
    {
        FindRunning();
        if (_running.Count == 0 || TerminatingOrDeleted(uid))
            return false;

        var at = _transform.GetMapCoordinates(uid);
        foreach (var (map, center, range) in _running)
        {
            if (map == at.MapId && (at.Position - center).LengthSquared() <= range)
                return true;
        }
        return false;
    }

    /// <summary>Is this radio (or Pip-Boy) cut off on this channel. The Institute's never is.</summary>
    public bool Blocks(EntityUid radio, string channel)
    {
        return !InstituteChannels.Contains(channel) && Jammed(radio) && !HasComp<GhostComponent>(radio) && !_tech.KnowsTech(Holder(radio));
    }

    private void FindRunning()
    {
        var tick = EntityManager.CurrentTick.Value;
        if (_runningTick == tick)
            return;

        _runningTick = tick;
        _running.Clear();
        var query = EntityQueryEnumerator<InstituteJammerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (!comp.On)
                continue;
            var at = _transform.GetMapCoordinates(uid, xform);
            var range = comp.Settings[comp.Setting].Range;
            if (at.MapId != MapId.Nullspace)
                _running.Add((at.MapId, at.Position, range * range));
        }
    }

    /// <summary>Whoever carries this, however deep in their bags, or the thing itself.</summary>
    private EntityUid Holder(EntityUid uid)
    {
        for (var at = uid; at.IsValid(); at = Transform(at).ParentUid)
        {
            if (HasComp<MobStateComponent>(at))
                return at;
        }
        return uid;
    }

    private void OnRadioSend(ref RadioSendAttemptEvent args)
    {
        if (args.Cancelled || !Blocks(args.RadioSource, args.Channel.ID))
            return;

        args.Cancelled = true;
        var holder = Holder(args.RadioSource);
        _popup.PopupEntity(Loc.GetString("institute-jammer-static"), holder, holder, PopupType.SmallCaution);
    }

    private void OnRadioReceive(ref RadioReceiveAttemptEvent args)
    {
        if (!args.Cancelled && Blocks(args.RadioReceiver, args.Channel.ID))
            args.Cancelled = true;
    }

    #endregion

    #region Using it

    private void OnTabletButton(Entity<InstituteJammerComponent> ent, ref PdaShowJammerMessage args)
    {
        if (!PdaUiKey.Key.Equals(args.UiKey) || !_files.CanOpen(ent, args.Actor))
            return;
        _ui.OpenUi(ent.Owner, InstituteJammerUiKey.Key, args.Actor);
        SendState(ent);
    }

    private void OnToggle(Entity<InstituteJammerComponent> ent, ref InstituteJammerToggleMessage args)
    {
        if (_files.CanOpen(ent, args.Actor))
            SetOn(ent, args.On, args.Actor);
    }

    /// <summary>Switches it on or off. False if it can't: no power cell, or an empty one.</summary>
    public bool SetOn(Entity<InstituteJammerComponent> ent, bool on, EntityUid? user = null)
    {
        if (ent.Comp.On == on)
            return true;

        if (on && !_cells.HasCharge(ent, ent.Comp.Settings[ent.Comp.Setting].Watts, user: user))
            return false;

        ent.Comp.On = on;
        _runningTick = 0;
        _audio.PlayPvs(ent.Comp.Sound, ent);
        if (user is { } u)
        {
            _popup.PopupEntity(Loc.GetString(on ? "institute-jammer-on" : "institute-jammer-off"), u, u);
            _adminLog.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(u):player} turned the signal jammer in {ToPrettyString(ent)} {(on ? "on" : "off")}");
        }
        SendState(ent);
        return true;
    }

    private void TurnOff(Entity<InstituteJammerComponent> ent, string why)
    {
        if (!ent.Comp.On)
            return;

        ent.Comp.On = false;
        _runningTick = 0;
        var holder = Holder(ent);
        if (_tech.KnowsTech(holder))
            _popup.PopupEntity(Loc.GetString(why), holder, holder, PopupType.MediumCaution);
        SendState(ent);
    }

    private void OnSetting(Entity<InstituteJammerComponent> ent, ref InstituteJammerSettingMessage args)
    {
        if (!_files.CanOpen(ent, args.Actor) || args.Setting < 0 || args.Setting >= ent.Comp.Settings.Count)
            return;
        ent.Comp.Setting = args.Setting;
        _runningTick = 0;
        SendState(ent);
    }

    private void OnEject(Entity<InstituteJammerComponent> ent, ref InstituteJammerEjectMessage args)
    {
        if (_files.CanOpen(ent, args.Actor) && TryComp<PowerCellSlotComponent>(ent, out var cell) &&
            _slots.TryGetSlot(ent, cell.CellSlotId, out var slot))
            _slots.TryEjectToHands(ent, slot, args.Actor);
    }

    private void OnCellChanged(Entity<InstituteJammerComponent> ent, ref PowerCellChangedEvent args)
    {
        if (args.Ejected)
            TurnOff(ent, "institute-jammer-no-cell");
        if (_ui.IsUiOpen(ent.Owner, InstituteJammerUiKey.Key))
            SendState(ent);
    }

    private void OnEmp(Entity<InstituteJammerComponent> ent, ref EmpPulseEvent args)
    {
        if (!ent.Comp.On)
            return;
        args.Affected = true;
        TurnOff(ent, "institute-jammer-emp");
    }

    private void OnDropped(Entity<InstituteJammerComponent> ent, ref DroppedEvent args)
    {
        _ui.CloseUi(ent.Owner, InstituteJammerUiKey.Key);
    }

    private void OnExamined(Entity<InstituteJammerComponent> ent, ref ExaminedEvent args)
    {
        // Outsiders are never told: the tablet may be made to look like a dog tag.
        if (ent.Comp.On && args.IsInDetailsRange && _tech.KnowsTech(args.Examiner))
            args.PushMarkup(Loc.GetString("institute-jammer-examine"));
    }

    private void SendState(Entity<InstituteJammerComponent> ent)
    {
        float? charge = null;
        var left = 0;
        if (_cells.TryGetBatteryFromSlot(ent, out var battery))
        {
            charge = battery.MaxCharge > 0 ? battery.CurrentCharge / battery.MaxCharge : 0f;
            left = (int) (battery.CurrentCharge / ent.Comp.Settings[ent.Comp.Setting].Watts);
        }
        _ui.SetUiState(ent.Owner, InstituteJammerUiKey.Key, new InstituteJammerBuiState(ent.Comp.On, ent.Comp.Setting,
            ent.Comp.Settings.Select(s => (Loc.GetString(s.Name), s.Range)).ToList(), charge, left));
    }

    #endregion
}
