// #Reclamation Project - augments: the Arm Laser's power dial, fusion-core radiation and Overcharge burn.
using Content.Server.Popups;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.Projectiles;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberLaserSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly CyberFeaturesSystem _features = default!;

    public const string CellSlot = "gun_magazine";
    public const string FusionCoreId = "N14FusionCore";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberLaserComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<CyberLaserComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<CyberLaserComponent, EntInsertedIntoContainerMessage>(OnCellIn);
        SubscribeLocalEvent<CyberLaserComponent, EntRemovedFromContainerMessage>(OnCellOut);
        SubscribeLocalEvent<CyberLaserComponent, AmmoShotEvent>(OnAmmoShot);
        SubscribeLocalEvent<CyberLaserComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<CyberBodyComponent, SpecialModifyHitscanDamageEvent>(OnHitscanDamage);
    }

    public static float DamageFactor(CyberLaserPower power) => power switch
    {
        CyberLaserPower.Low => 0.6f,
        CyberLaserPower.High => 1.4f,
        CyberLaserPower.Overcharge => 2f,
        _ => 1f,
    };

    public static float CostFactor(CyberLaserPower power) => power switch
    {
        CyberLaserPower.Low => 0.5f,
        CyberLaserPower.High => 2f,
        CyberLaserPower.Overcharge => 4f,
        _ => 1f,
    };

    private void OnVerbs(Entity<CyberLaserComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        foreach (var power in Enum.GetValues<CyberLaserPower>())
        {
            var p = power;
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cyber-laser-power-" + p.ToString().ToLowerInvariant()),
                Category = VerbCategory.SelectType,
                Disabled = ent.Comp.Power == p,
                Act = () => SetPower(ent, p, user),
            });
        }
    }

    public void SetPower(Entity<CyberLaserComponent> ent, CyberLaserPower power, EntityUid? user = null)
    {
        ent.Comp.Power = power;
        ApplyCost(ent);
        Dirty(ent);
        if (user != null)
            _popup.PopupEntity(Loc.GetString("cyber-laser-power-set",
                ("power", Loc.GetString("cyber-laser-power-" + power.ToString().ToLowerInvariant()))), ent, user.Value);
    }

    /// <summary>A cell's shot data: laser cells and plasma cartridges use different components.</summary>
    public bool TryGetBattery(EntityUid cell, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out BatteryAmmoProviderComponent? battery)
    {
        if (TryComp<HitscanBatteryAmmoProviderComponent>(cell, out var hitscan))
        {
            battery = hitscan;
            return true;
        }

        if (TryComp<ProjectileBatteryAmmoProviderComponent>(cell, out var projectile))
        {
            battery = projectile;
            return true;
        }

        battery = null;
        return false;
    }

    private EntityUid? GetCell(EntityUid laser)
    {
        return _container.TryGetContainer(laser, CellSlot, out var slot) && slot.ContainedEntities.Count > 0
            ? slot.ContainedEntities[0]
            : null;
    }

    private void ApplyCost(Entity<CyberLaserComponent> ent)
    {
        if (GetCell(ent) is not { } cell || !TryGetBattery(cell, out var battery))
            return;

        ent.Comp.CellBaseCost ??= battery.FireCost;
        battery.FireCost = ent.Comp.CellBaseCost.Value * CostFactor(ent.Comp.Power);
    }

    private void OnCellIn(Entity<CyberLaserComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != CellSlot || !TryGetBattery(args.Entity, out var battery))
            return;

        ent.Comp.CellBaseCost = battery.FireCost;
        battery.FireCost = battery.FireCost * CostFactor(ent.Comp.Power);
    }

    private void OnCellOut(Entity<CyberLaserComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != CellSlot)
            return;

        if (ent.Comp.CellBaseCost is { } baseCost && TryGetBattery(args.Entity, out var battery))
            battery.FireCost = baseCost;

        ent.Comp.CellBaseCost = null;
    }

    private void OnAmmoShot(Entity<CyberLaserComponent> ent, ref AmmoShotEvent args)
    {
        var factor = DamageFactor(ent.Comp.Power);
        if (Math.Abs(factor - 1f) < 0.001f)
            return;

        foreach (var shot in args.FiredProjectiles)
        {
            if (TryComp<ProjectileComponent>(shot, out var projectile))
                projectile.Damage *= factor;
        }
    }

    private void OnHitscanDamage(Entity<CyberBodyComponent> ent, ref SpecialModifyHitscanDamageEvent args)
    {
        if (TryComp<CyberLaserComponent>(args.Weapon, out var laser))
            args.Damage *= DamageFactor(laser.Power);

        // Advanced Targeting HUD weak spots work for every beam you fire.
        var weak = _features.WeakSpotFactor(ent);
        if (weak != 1f)
            args.Damage *= weak;
    }

    private void OnGunShot(Entity<CyberLaserComponent> ent, ref GunShotEvent args)
    {
        if (ent.Comp.Power == CyberLaserPower.Overcharge && !ent.Comp.OverchargeBurn.Empty)
            _damage.TryChangeDamage(args.User, ent.Comp.OverchargeBurn, true, false);

        if (GetCell(ent) is { } cell
            && MetaData(cell).EntityPrototype?.ID == FusionCoreId
            && !ent.Comp.FusionCoreRads.Empty)
            _damage.TryChangeDamage(args.User, ent.Comp.FusionCoreRads, true, false);
    }

    private void OnExamined(Entity<CyberLaserComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("cyber-laser-examine",
            ("power", Loc.GetString("cyber-laser-power-" + ent.Comp.Power.ToString().ToLowerInvariant()))));
        if (GetCell(ent) is { } cell && MetaData(cell).EntityPrototype?.ID == FusionCoreId)
            args.PushMarkup(Loc.GetString("cyber-laser-fusion-warning"));
        if (GetCell(ent) == null)
            args.PushMarkup(Loc.GetString("cyber-laser-self-charge",
                ("shots", (int) MathF.Floor(ent.Comp.SelfCharge)), ("max", (int) ent.Comp.SelfChargeMax)));
    }
}
