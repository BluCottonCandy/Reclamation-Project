// #Reclamation Project - what energy weapon parts do to a gun.
using System.Linq;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.EnergyWeapons;

/// <summary>What a gun does with the parts that are in it.</summary>
[Serializable, NetSerializable]
public record struct EnergyWeaponStats(
    float Damage,
    float FireRate,
    int Shots,
    float Spread,
    float SteadyHeat,
    float Speed)
{
    /// <summary>Seconds of holding the trigger until it overheats, or null if it never does.</summary>
    public readonly float? OverheatTime => SteadyHeat <= 100f ? null : -MathF.Log(1f - 100f / SteadyHeat) / EnergyWeaponMath.CoolRate;
}

public static class EnergyWeaponMath
{
    /// <summary>Parts can't add more than this to the damage of a shot. Overcharging a shot goes on top.</summary>
    public const float DamageCap = 1.3f;

    /// <summary>Heat a gun without parts settles at when it never stops firing. At 100 it overheats.</summary>
    public const float BaseHeat = 70f;

    public const float CoolRate = 0.3f;

    /// <summary>It cools this much faster while it isn't firing.</summary>
    public const float IdleCooling = 1.8f;

    private static readonly float[] DialDamage = { 0.75f, 1f, 1.2f };
    private static readonly float[] DialPower = { 0.6f, 1f, 1.6f };
    private static readonly float[] DialHeat = { 0.6f, 1f, 1.5f };

    public static bool MoreIsWorse(EnergyStat stat) => stat is EnergyStat.Power or EnergyStat.Heat or EnergyStat.Spread;

    public static bool IsBad(EnergyStat stat, float value) => MoreIsWorse(stat) ? value > 1f : value < 1f;

    /// <summary>
    /// #Reclamation Project - what a part the Director built adds on top: ten more points of good side, and the bad side
    /// all but gone (user, 2026-12-28). Only the Director's own hands can make one.
    /// </summary>
    public const float DirectorBonus = 0.1f;
    public const float DirectorBadScale = 0.1f;

    /// <summary>One part's multiplier. The Institute version has half the bad side, and good soldering makes it smaller too.</summary>
    public static float Value(EnergyPartPrototype part, EnergyStat stat, bool institute, SolderGrade grade = SolderGrade.Good,
        bool director = false)
    {
        if (institute && part.InstituteStats.TryGetValue(stat, out var better))
            return director ? Polish(stat, better) : better;

        if (!part.Stats.TryGetValue(stat, out var value))
            return 1f;

        if (!IsBad(stat, value))
            return director ? Polish(stat, value) : value;

        var scale = grade switch
        {
            SolderGrade.Messy => 1.25f,
            SolderGrade.Clean => 0.75f,
            _ => 1f,
        };

        if (institute)
            scale *= 0.5f;

        // The Director's work: whatever was wrong with it is down to a tenth.
        if (director)
            scale *= DirectorBadScale;

        return Math.Max(0.2f, 1f + (value - 1f) * scale);
    }

    /// <summary>The Director's extra on a good number: 30% better becomes 40% (user, 2026-12-28).</summary>
    private static float Polish(EnergyStat stat, float value)
    {
        if (MathF.Abs(value - 1f) < 0.001f)
            return value;

        // For heat, power and spread a good number is a small one, so it goes the other way.
        var polished = MoreIsWorse(stat) ? value - DirectorBonus : value + DirectorBonus;
        return Math.Max(0.2f, polished);
    }

    public static float Multiplier(EnergyWeaponComponent gun, EnergyStat stat, IPrototypeManager prototypes)
    {
        var total = 1f;
        foreach (var fitted in gun.Parts.Values)
        {
            total *= Value(prototypes.Index(fitted.Part), stat, fitted.Institute, fitted.Grade, fitted.Director);
        }

        if (GetEffect(gun, EnergyPartSlot.Chip, prototypes) != EnergyPartEffect.Dial)
            return stat == EnergyStat.Damage ? Math.Min(DamageCap, total) : total;

        var dial = Math.Clamp(gun.Dial, 0, 2);
        return stat switch
        {
            EnergyStat.Damage => Math.Min(DamageCap, total * DialDamage[dial]),
            EnergyStat.Power => total * DialPower[dial],
            EnergyStat.Heat => total * DialHeat[dial],
            _ => total,
        };
    }

    public static EnergyPartEffect GetEffect(EnergyWeaponComponent gun, EnergyPartSlot slot, IPrototypeManager prototypes) =>
        gun.Parts.TryGetValue(slot, out var fitted) ? prototypes.Index(fitted.Part).Effect : EnergyPartEffect.None;

    public static EnergyWeaponStats Stats(EnergyWeaponComponent gun, float baseFireRate, IPrototypeManager prototypes)
    {
        var rate = Multiplier(gun, EnergyStat.FireRate, prototypes);
        var cost = gun.ShotCost * CostMultiplier(gun, prototypes);
        return new EnergyWeaponStats(
            gun.Damage * Multiplier(gun, EnergyStat.Damage, prototypes),
            baseFireRate * rate,
            (int) (gun.CellCharge / cost + 0.0001f),
            Multiplier(gun, EnergyStat.Spread, prototypes),
            BaseHeat * Multiplier(gun, EnergyStat.Heat, prototypes) * rate,
            Multiplier(gun, EnergyStat.Speed, prototypes));
    }

    /// <summary>How much charge a shot uses. More room in the cell housing counts as each shot using less.</summary>
    public static float CostMultiplier(EnergyWeaponComponent gun, IPrototypeManager prototypes) =>
        Multiplier(gun, EnergyStat.Power, prototypes) / Multiplier(gun, EnergyStat.Capacity, prototypes);

    public static bool FitsGun(EnergyPartSlot slot, EnergyWeaponComponent gun) => FitsGun(slot, gun.Plasma, gun.Bolts);

    public static bool FitsGun(EnergyPartPrototype part, EnergyWeaponComponent gun) =>
        FitsGun(part.Slot, gun) && (!gun.Dual || FitsArm(part));

    /// <summary>The arm laser has a power dial of its own, and nobody else can fire your arm.</summary>
    public static bool FitsArm(EnergyPartPrototype part) =>
        part.Effect is not (EnergyPartEffect.Overcharge or EnergyPartEffect.Dial or EnergyPartEffect.Biometric);

    public static bool FitsGun(EnergyPartSlot slot, bool plasma, bool bolts = false) => slot switch
    {
        EnergyPartSlot.Lens => !plasma && !bolts,
        EnergyPartSlot.Emitter => !plasma,
        EnergyPartSlot.Nozzle or EnergyPartSlot.Chamber => plasma,
        _ => true,
    };

    public static IEnumerable<EnergyPartSlot> Slots(bool plasma) =>
        Enum.GetValues<EnergyPartSlot>().Where(slot => FitsGun(slot, plasma));

    /// <summary>The good and bad side in plain words, with the real numbers for this version and soldering.</summary>
    public static (List<string> Good, List<string> Bad) Describe(EnergyPartPrototype part, bool institute, SolderGrade grade = SolderGrade.Good,
        bool director = false)
    {
        var good = new List<string>();
        var bad = new List<string>();
        if (part.EffectText is { } effect)
            good.Add(Loc.GetString(effect));

        foreach (var stat in Enum.GetValues<EnergyStat>())
        {
            var value = Value(part, stat, institute, grade, director);
            if (MathF.Abs(value - 1f) < 0.001f)
                continue;

            var text = Loc.GetString($"energy-part-stat-{stat.ToString().ToLowerInvariant()}-{(value > 1f ? "more" : "less")}",
                ("percent", MathF.Round(MathF.Abs(value - 1f) * 100f, 1)));
            (IsBad(stat, value) ? bad : good).Add(text);
        }

        if (!director && (institute ? part.InstituteCatchText ?? part.CatchText : part.CatchText) is { } catchText)
            bad.Add(Loc.GetString(catchText));

        return (good, bad);
    }
}
