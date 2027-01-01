using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Actions;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._ReclamationProject.EnergyWeapons;

/// <summary>
/// #Reclamation Project - what the parts in a laser or plasma gun do to how it handles: speed, spread, heat and chips.
/// Damage and what happens on a hit are server only.
/// </summary>
public abstract class SharedEnergyWeaponSystem : EntitySystem
{
    [Dependency] protected readonly IPrototypeManager Prototypes = default!;
    [Dependency] protected readonly IGameTiming Timing = default!;
    [Dependency] protected readonly SharedPopupSystem Popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedGunSystem _guns = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;

    private static readonly EntProtoId OverchargeAction = "ActionEnergyWeaponOvercharge";
    private static readonly EntProtoId DialAction = "ActionEnergyWeaponDial";

    /// <summary>A Thermal governor stops here, before the gun locks up, and lets go again at the second number.</summary>
    private const float GovernorStop = 90f;
    private const float GovernorResume = 72f;
    private const float OverheatResume = 40f;

    /// <summary>The gun beeps here, and can beep again after it was below the second number.</summary>
    public const float HotWarning = 75f;
    private const float HotWarningReset = 55f;

    private static readonly SoundSpecifier HotSound = new SoundPathSpecifier("/Audio/Effects/double_beep.ogg", AudioParams.Default.WithVolume(-4f));
    private static readonly SoundSpecifier OverheatSound = new SoundPathSpecifier("/Audio/Effects/extinguish.ogg", AudioParams.Default.WithVolume(-2f).WithMaxDistance(7f));

    public override void Initialize()
    {
        SubscribeLocalEvent<EnergyWeaponComponent, GunResolveHitscanEvent>(OnResolveHitscan);
        SubscribeLocalEvent<EnergyWeaponComponent, GunResolveBoltEvent>(OnResolveBolt);
        SubscribeLocalEvent<EnergyWeaponComponent, GunRefreshModifiersEvent>(OnRefreshModifiers, after: [typeof(WieldableSystem)]);
        SubscribeLocalEvent<EnergyWeaponComponent, GunMuzzleFlashAttemptEvent>(OnMuzzleFlash);
        SubscribeLocalEvent<EnergyWeaponComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<EnergyWeaponComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<EnergyWeaponComponent, HeldRelayedEvent<RefreshMovementSpeedModifiersEvent>>(OnSpeed);
        SubscribeLocalEvent<EnergyWeaponComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<EnergyWeaponComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<EnergyWeaponComponent, EnergyChipActionEvent>(OnChipAction);
        SubscribeLocalEvent<EnergyWeaponComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<EnergyWeaponComponent, UseInHandEvent>(OnUseInHand, before: [typeof(WieldableSystem), typeof(SharedGunSystem)]);
        SubscribeLocalEvent<EnergyPartComponent, ExaminedEvent>(OnPartExamined);
    }

    public bool HasParts(EnergyWeaponComponent gun) => gun.Parts.Count > 0;

    public EnergyPartEffect Effect(EnergyWeaponComponent gun, EnergyPartSlot slot) => EnergyWeaponMath.GetEffect(gun, slot, Prototypes);

    public float Heat(EnergyWeaponComponent gun)
    {
        var seconds = (float) (Timing.CurTime - gun.HeatTime).TotalSeconds;
        // The first moment after a shot counts as still firing.
        var firing = Math.Clamp(seconds, 0f, 0.6f);
        var idle = Math.Max(0f, seconds - 0.6f);
        return gun.Heat * MathF.Exp(-EnergyWeaponMath.CoolRate * (firing + idle * EnergyWeaponMath.IdleCooling));
    }

    /// <summary>Seconds until a gun that locked up fires again, 0 if it can fire.</summary>
    public float SecondsUntilReady(EnergyWeaponComponent gun)
    {
        if (gun.Lock == EnergyLock.None)
            return 0f;

        var resume = gun.Lock == EnergyLock.Cooling ? GovernorResume : OverheatResume;
        var cooling = MathF.Log(MathF.Max(1f, gun.Heat / resume)) / EnergyWeaponMath.CoolRate;
        var seconds = cooling <= 0.6f ? cooling : 0.6f + (cooling - 0.6f) / EnergyWeaponMath.IdleCooling;
        return MathF.Max(0f, seconds - (float) (Timing.CurTime - gun.HeatTime).TotalSeconds);
    }

    private void OnResolveHitscan(Entity<EnergyWeaponComponent> ent, ref GunResolveHitscanEvent args)
    {
        // A beam that goes through windows has a lens of its own.
        if ((args.Hitscan.CollisionMask & (int) CollisionGroup.BulletImpassable) != 0 &&
            ent.Comp.Parts.TryGetValue(EnergyPartSlot.Lens, out var lens) &&
            Prototypes.TryIndex(Prototypes.Index(lens.Part).Beam, out var beam))
            args.Hitscan = beam;
    }

    private void OnResolveBolt(Entity<EnergyWeaponComponent> ent, ref GunResolveBoltEvent args)
    {
        if (!ent.Comp.Plasma)
            return;

        if (ent.Comp.Bolt is { } own)
            args.Bolt = own;

        if (!ent.Comp.Parts.TryGetValue(EnergyPartSlot.Nozzle, out var fitted))
            return;

        var nozzle = Prototypes.Index(fitted.Part);
        var triple = ent.Comp.Dual
            ? Prototypes.Index(args.Bolt).TryGetComponent<ProjectileSpreadComponent>(out _, EntityManager.ComponentFactory)
            : ent.Comp.Pellets > 1;
        if (Prototypes.TryIndex(triple ? nozzle.TripleInstantBolt : nozzle.InstantBolt, out var instant))
            args.Hitscan = instant;
        else if ((triple ? nozzle.TripleBolt : nozzle.Bolt) is { } bolt)
            args.Bolt = bolt;
    }

    private void OnRefreshModifiers(Entity<EnergyWeaponComponent> ent, ref GunRefreshModifiersEvent args)
    {
        if (!HasParts(ent.Comp))
            return;

        var spread = EnergyWeaponMath.Multiplier(ent.Comp, EnergyStat.Spread, Prototypes);
        args.FireRate *= EnergyWeaponMath.Multiplier(ent.Comp, EnergyStat.FireRate, Prototypes);
        args.MinAngle *= spread;
        args.MaxAngle *= spread;
        args.AngleIncrease *= spread;
        args.ProjectileSpeed *= EnergyWeaponMath.Multiplier(ent.Comp, EnergyStat.BoltSpeed, Prototypes);

        if (Effect(ent.Comp, EnergyPartSlot.Muzzle) != EnergyPartEffect.Quiet || args.SoundGunshot is not { } sound)
            return;

        var quiet = sound.Params.WithVolume(sound.Params.Volume - 14f).WithMaxDistance(5f);
        args.SoundGunshot = sound switch
        {
            SoundPathSpecifier path => new SoundPathSpecifier(path.Path, quiet),
            SoundCollectionSpecifier { Collection: { } collection } => new SoundCollectionSpecifier(collection.Id, quiet),
            _ => sound,
        };
    }

    private void OnMuzzleFlash(Entity<EnergyWeaponComponent> ent, ref GunMuzzleFlashAttemptEvent args)
    {
        if (Effect(ent.Comp, EnergyPartSlot.Muzzle) == EnergyPartEffect.Quiet)
            args.Cancelled = true;
    }

    private void OnAttemptShoot(Entity<EnergyWeaponComponent> ent, ref AttemptShootEvent args)
    {
        if (args.Cancelled || !HasParts(ent.Comp))
            return;

        if (!MayFire(ent, args.User))
        {
            args.Cancelled = true;
            args.Message = Loc.GetString("energy-weapon-biometric-denied");
            return;
        }

        if (ent.Comp.Lock == EnergyLock.None)
            return;

        if (Heat(ent.Comp) < (ent.Comp.Lock == EnergyLock.Cooling ? GovernorResume : OverheatResume))
        {
            ent.Comp.Lock = EnergyLock.None;
            Dirty(ent);
            return;
        }

        args.Cancelled = true;
        if (ent.Comp.Lock == EnergyLock.Overheated)
            args.Message = Loc.GetString("energy-weapon-overheated");
    }

    private bool MayFire(Entity<EnergyWeaponComponent> ent, EntityUid user) =>
        ent.Comp.Owners.Count == 0 || ent.Comp.Owners.Contains(user) || Effect(ent.Comp, EnergyPartSlot.Chip) != EnergyPartEffect.Biometric;

    private void OnShot(Entity<EnergyWeaponComponent> ent, ref GunShotEvent args)
    {
        if (!HasParts(ent.Comp) || !TryComp<GunComponent>(ent, out var gun))
            return;

        var perShot = EnergyWeaponMath.CoolRate * EnergyWeaponMath.BaseHeat / gun.FireRate *
                      EnergyWeaponMath.Multiplier(ent.Comp, EnergyStat.Heat, Prototypes);
        if (ent.Comp.Overcharged)
            perShot *= OverchargeCost(ent.Comp);
        if (TryComp<CyberLaserComponent>(ent, out var arm))
            perShot *= PowerHeat(arm.Power);

        var before = Heat(ent.Comp);
        var heat = before + perShot * args.Ammo.Count;
        if (before < HotWarningReset)
            ent.Comp.HeatWarned = false;
        var governed = Effect(ent.Comp, EnergyPartSlot.Chip) == EnergyPartEffect.Governor;
        if (governed && heat >= GovernorStop)
            ent.Comp.Lock = EnergyLock.Cooling;
        else if (heat >= 100f)
        {
            ent.Comp.Lock = EnergyLock.Overheated;
            Popup.PopupClient(Loc.GetString("energy-weapon-overheated"), ent, args.User);
            _audio.PlayPredicted(OverheatSound, ent, args.User);
        }
        else if (heat >= HotWarning && !ent.Comp.HeatWarned)
        {
            ent.Comp.HeatWarned = true;
            _audio.PlayLocal(HotSound, ent, args.User); // only the one holding it
        }

        ent.Comp.Heat = Math.Min(100f, heat);
        ent.Comp.HeatTime = Timing.CurTime;
        AfterShot(ent, args.User);
        Dirty(ent);
    }

    /// <summary>An overcharged shot uses this many times the power and heat.</summary>
    public float OverchargeCost(EnergyWeaponComponent gun) =>
        gun.Parts.TryGetValue(EnergyPartSlot.Chip, out var chip) && chip.Institute ? 2f : 3f;

    /// <summary>The arm laser's own power dial.</summary>
    private static float PowerHeat(CyberLaserPower power) => power switch
    {
        CyberLaserPower.Low => 0.7f,
        CyberLaserPower.High => 1.5f,
        CyberLaserPower.Overcharge => 2.5f,
        _ => 1f,
    };

    protected virtual void AfterShot(Entity<EnergyWeaponComponent> ent, EntityUid user)
    {
    }

    private void OnSpeed(Entity<EnergyWeaponComponent> ent, ref HeldRelayedEvent<RefreshMovementSpeedModifiersEvent> args)
    {
        if (!HasParts(ent.Comp))
            return;

        var speed = EnergyWeaponMath.Multiplier(ent.Comp, EnergyStat.Speed, Prototypes);
        args.Args.ModifySpeed(speed, speed);
    }

    private void OnExamined(Entity<EnergyWeaponComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !HasParts(ent.Comp) && ent.Comp.OtherParts.Count == 0)
            return;

        using (args.PushGroup(nameof(EnergyWeaponComponent)))
        {
            foreach (var plasma in ent.Comp.Dual ? new[] { false, true } : new[] { ent.Comp.Plasma })
            {
                var parts = PartsOf(ent.Comp, plasma);
                if (parts.Count == 0)
                    continue;

                args.PushMarkup(Loc.GetString(!ent.Comp.Dual ? "energy-weapon-examine-parts"
                    : plasma ? "energy-weapon-examine-parts-plasma" : "energy-weapon-examine-parts-laser"));
                foreach (var slot in Enum.GetValues<EnergyPartSlot>())
                {
                    if (!parts.TryGetValue(slot, out var fitted))
                        continue;

                    args.PushMarkup(Loc.GetString("energy-weapon-examine-part",
                        ("slot", Loc.GetString($"energy-part-slot-{slot.ToString().ToLowerInvariant()}")),
                        ("part", PartName(fitted.Part, fitted.Institute))));
                }
            }

            if (Heat(ent.Comp) is var heat && heat >= 20f)
                args.PushMarkup(Loc.GetString("energy-weapon-examine-heat", ("heat", (int) heat)));
        }
    }

    public string PartName(ProtoId<EnergyPartPrototype> part, bool institute)
    {
        var name = Loc.GetString(Prototypes.Index(part).Name);
        return institute ? Loc.GetString("energy-part-institute-name", ("part", name)) : name;
    }

    private void OnPartExamined(Entity<EnergyPartComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || InstituteTechSystem.HiddenFrom(ent, args.Examiner, EntityManager))
            return;

        var part = Prototypes.Index(ent.Comp.Part);
        var (good, bad) = EnergyWeaponMath.Describe(part, ent.Comp.Institute);
        using (args.PushGroup(nameof(EnergyPartComponent)))
        {
            foreach (var line in good)
                args.PushMarkup($"[color=#6fe08a]{line}[/color]");
            foreach (var line in bad)
                args.PushMarkup($"[color=#ff8a78]{line}[/color]");
        }
    }

    private void OnGetActions(Entity<EnergyWeaponComponent> ent, ref GetItemActionsEvent args)
    {
        if (!args.InHands)
            return;

        switch (Effect(ent.Comp, EnergyPartSlot.Chip))
        {
            case EnergyPartEffect.Overcharge:
                args.AddAction(ref ent.Comp.ChipAction, OverchargeAction);
                break;
            case EnergyPartEffect.Dial:
                args.AddAction(ref ent.Comp.ChipAction, DialAction);
                break;
        }
    }

    private void OnChipAction(Entity<EnergyWeaponComponent> ent, ref EnergyChipActionEvent args)
    {
        if (args.Handled)
            return;

        switch (Effect(ent.Comp, EnergyPartSlot.Chip))
        {
            case EnergyPartEffect.Overcharge:
                ent.Comp.Overcharged = !ent.Comp.Overcharged;
                Popup.PopupClient(Loc.GetString(ent.Comp.Overcharged ? "energy-weapon-overcharge-on" : "energy-weapon-overcharge-off"),
                    ent, args.Performer);
                break;
            case EnergyPartEffect.Dial:
                ent.Comp.Dial = (ent.Comp.Dial + 1) % 3;
                Popup.PopupClient(Loc.GetString($"energy-weapon-dial-{ent.Comp.Dial}"), ent, args.Performer);
                break;
            default:
                return;
        }

        args.Handled = true;
        RefreshCell(ent);
        Dirty(ent);
    }

    /// <summary>Makes the cell in the gun charge the right amount for each shot.</summary>
    protected virtual void RefreshCell(Entity<EnergyWeaponComponent> ent)
    {
    }

    #region Biometric lock

    private void OnVerbs(Entity<EnergyWeaponComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null ||
            Effect(ent.Comp, EnergyPartSlot.Chip) != EnergyPartEffect.Biometric)
            return;

        var user = args.User;
        if (ent.Comp.Owners.Count == 0)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("energy-weapon-biometric-claim"),
                Act = () =>
                {
                    if (ent.Comp.Owners.Count > 0)
                        return;
                    ent.Comp.Owners.Add(user);
                    Popup.PopupClient(Loc.GetString("energy-weapon-biometric-claimed"), ent, user);
                    Dirty(ent);
                },
            });
            return;
        }

        if (!ent.Comp.Owners.Contains(user))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("energy-weapon-biometric-add"),
            Act = () =>
            {
                ent.Comp.Learning = true;
                Popup.PopupClient(Loc.GetString("energy-weapon-biometric-learning"), ent, user);
                Dirty(ent);
            },
        });
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("energy-weapon-biometric-clear"),
            Act = () =>
            {
                ent.Comp.Owners.Clear();
                ent.Comp.Learning = false;
                Popup.PopupClient(Loc.GetString("energy-weapon-biometric-cleared"), ent, user);
                Dirty(ent);
            },
        });
    }

    private void OnUseInHand(Entity<EnergyWeaponComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !ent.Comp.Learning || Effect(ent.Comp, EnergyPartSlot.Chip) != EnergyPartEffect.Biometric ||
            ent.Comp.Owners.Contains(args.User))
            return;

        args.Handled = true;
        ent.Comp.Learning = false;
        ent.Comp.Owners.Add(args.User);
        Popup.PopupClient(Loc.GetString("energy-weapon-biometric-claimed"), ent, args.User);
        Dirty(ent);
    }

    #endregion

    public Dictionary<EnergyPartSlot, FittedEnergyPart> PartsOf(EnergyWeaponComponent gun, bool plasma) =>
        gun.Dual && plasma != gun.Plasma ? gun.OtherParts : gun.Parts;

    /// <summary>Puts a part in, or takes it out when <paramref name="part"/> is null. Returns what was there before.
    /// <paramref name="plasma"/> picks the side of an arm laser, or else it's the one in use.</summary>
    public FittedEnergyPart? SetPart(Entity<EnergyWeaponComponent> ent, EnergyPartSlot slot, FittedEnergyPart? part, bool? plasma = null)
    {
        if (ent.Comp.Dual && plasma is { } side && side != ent.Comp.Plasma)
        {
            ent.Comp.OtherParts.Remove(slot, out var before);
            if (part != null)
                ent.Comp.OtherParts[slot] = part;
            Dirty(ent);
            return before;
        }

        ent.Comp.Parts.Remove(slot, out var old);
        if (part != null)
            ent.Comp.Parts[slot] = part;

        if (slot == EnergyPartSlot.Chip)
        {
            ent.Comp.Overcharged = false;
            ent.Comp.Dial = 1;
            ent.Comp.Owners.Clear();
            ent.Comp.Learning = false;
            QueueDel(ent.Comp.ChipAction);
            ent.Comp.ChipAction = null;
            if (Effect(ent.Comp, slot) != EnergyPartEffect.Burst)
                _guns.SetBurstAvailable(ent, false);
        }

        ent.Comp.Heat = 0f;
        ent.Comp.Lock = EnergyLock.None;
        Dirty(ent);
        RefreshGun(ent);
        return old;
    }

    /// <summary>Switches an arm laser between its laser parts and its plasma parts.</summary>
    protected void SetSide(Entity<EnergyWeaponComponent> ent, bool plasma)
    {
        if (!ent.Comp.Dual || ent.Comp.Plasma == plasma)
            return;

        (ent.Comp.Parts, ent.Comp.OtherParts) = (ent.Comp.OtherParts, ent.Comp.Parts);
        ent.Comp.Plasma = plasma;
        if (Effect(ent.Comp, EnergyPartSlot.Chip) != EnergyPartEffect.Burst)
            _guns.SetBurstAvailable(ent, false);
        Dirty(ent);
        RefreshGun(ent);
    }

    public void RefreshGun(Entity<EnergyWeaponComponent> ent)
    {
        _guns.RefreshModifiers(ent.Owner);
        if (Effect(ent.Comp, EnergyPartSlot.Chip) == EnergyPartEffect.Burst)
            _guns.SetBurstAvailable(ent, true);
        RefreshCell(ent);

        var holder = Transform(ent).ParentUid;
        if (_hands.IsHolding(holder, ent))
            _speed.RefreshMovementSpeedModifiers(holder);
    }
}
