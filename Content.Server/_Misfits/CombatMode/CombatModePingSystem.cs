// Misfits Change - Plays a short local-area ping when a player or NPC activates combat mode.
// Anti-spam cooldown prevents rapidly toggling the sound by flicking combat mode on and off.
// Cleans up stale entries for deleted entities to prevent memory leaks over long rounds.
using Content.Server.NPC.HTN;
using Content.Shared.CombatMode;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Stealth.Components;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.CombatMode;

/// <summary>
/// Raised on an entity (server-only) when its combat mode transitions from OFF to ON.
/// </summary>
public sealed class CombatModeActivatedEvent : EntityEventArgs { }

/// <summary>
/// Plays a positional ping sound (audible within voice range, ~10 tiles) whenever
/// an entity activates combat mode. For NPCs the cooldown is longer to avoid audio spam
/// flooding the network send buffer during large engagements.
/// <para>
/// A per-entity cooldown blocks the sound from replaying if combat mode is toggled rapidly.
/// Stale dictionary entries are pruned periodically to prevent memory leaks on long rounds.
/// </para>
/// </summary>
public sealed class CombatModePingSystem : EntitySystem
{
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly ComponentTogglerSystem _componentToggler = default!;
    [Dependency] private readonly ItemToggleSystem _itemToggle = default!;

    // #Misfits Tweak - Cooldown raised to 10 s for both players and NPCs to reduce audio spam
    // during large engagements; players were previously 3 s which could flood nearby clients.
    private const float PingCooldownSeconds = 10f;
    private const float NpcPingCooldownSeconds = 10f;

    // Voice range in world units — matches SharedChatSystem.VoiceRange (10).
    private const float PingMaxDistance = 10f;

    // The sound that plays on combat mode activation.
    private const string PingSound = "/Audio/Effects/toggleoncombat.ogg";

    // Per-entity timestamp of when the ping last played, used to enforce the cooldown.
    private readonly Dictionary<EntityUid, TimeSpan> _lastPingTime = new();

    // #Misfits Fix - Accumulator for periodic cleanup of stale entries (dead/deleted entities).
    private float _cleanupAccumulator;
    private const float CleanupIntervalSeconds = 60f;

    public override void Initialize()
    {
        base.Initialize();

        // Misfits Fix - Subscribe to our custom event (raised by CombatModeSystem.SetInCombatMode)
        // instead of (CombatModeComponent, ToggleCombatActionEvent), which is exclusively owned
        // by SharedCombatModeSystem and cannot have a second subscriber.
        SubscribeLocalEvent<CombatModeComponent, CombatModeActivatedEvent>(OnCombatModeActivated);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _lastPingTime.Clear();
    }

    // #Misfits Fix - Periodically prune entries for entities that no longer exist.
    // Prevents the dictionary from growing unbounded during 3+ hour rounds with mob churn.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _cleanupAccumulator += frameTime;
        if (_cleanupAccumulator < CleanupIntervalSeconds)
            return;

        _cleanupAccumulator -= CleanupIntervalSeconds;

        // Remove entries for entities that have been deleted.
        var toRemove = new List<EntityUid>();
        foreach (var uid in _lastPingTime.Keys)
        {
            if (!Exists(uid))
                toRemove.Add(uid);
        }

        foreach (var uid in toRemove)
            _lastPingTime.Remove(uid);
    }

    private bool HasActiveCloak(EntityUid uid)
    {
        if (TryComp<StealthComponent>(uid, out var stealth) && stealth.Enabled)
            return true;

        // Check the worn cloak's switch as well as the effect on the wearer.
        return TryComp<InventoryComponent>(uid, out var inventory)
            && _inventory.TryGetSlotEntity(uid, "head", out var helmet, inventory)
            && TryComp<ComponentTogglerComponent>(helmet, out var toggler)
            && _componentToggler.AppliesToParent(toggler, "Stealth")
            && TryComp<ItemToggleComponent>(helmet, out var toggle)
            && _itemToggle.IsActivated((helmet.Value, toggle));
    }

    private void OnCombatModeActivated(EntityUid uid, CombatModeComponent comp, CombatModeActivatedEvent args)
    {
        // #Misfits Fix — Async HTN plan jobs queued before death can complete after the mob dies
        // and re-add NPCMeleeCombatComponent, which calls SetInCombatMode(true) and fires this event.
        // Guard here so dead mobs do not emit the combat-mode ping.
        if (TryComp<MobStateComponent>(uid, out var mobState) && mobState.CurrentState != MobState.Alive)
            return;

        // Silent activations must not start the ping cooldown.
        if (HasActiveCloak(uid))
            return;

        var isNpc = HasComp<HTNComponent>(uid);

        // Use a longer cooldown for NPCs to avoid saturating the network send buffer.
        var cooldown = isNpc ? NpcPingCooldownSeconds : PingCooldownSeconds;

        // Enforce anti-spam cooldown.
        var now = _timing.CurTime;
        if (_lastPingTime.TryGetValue(uid, out var lastPing) &&
            (now - lastPing).TotalSeconds < cooldown)
            return;

        _lastPingTime[uid] = now;

        // Play positional ping audible within local/voice range (~10 tiles).
        _audio.PlayPvs(
            new SoundPathSpecifier(PingSound),
            uid,
            AudioParams.Default.WithMaxDistance(PingMaxDistance));
    }
}
