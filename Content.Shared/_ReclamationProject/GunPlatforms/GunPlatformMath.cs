// #Reclamation Project - works out what a receiver's fitted parts add up to.
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.GunPlatforms;

public static class GunPlatformMath
{
    /// <summary>The spread of a gun held in both hands. The bonus is negative: it is what the second hand takes off.</summary>
    public static Angle Held(Angle stock, Angle bonus, float spread) => new(Math.Max(0, stock.Theta + bonus.Theta) * spread);

    /// <summary>Stats where a number above 1 is the good direction.</summary>
    public static bool HigherIsBetter(BallisticStat stat) => stat switch
    {
        BallisticStat.Damage => true,
        BallisticStat.FireRate => true,
        BallisticStat.Capacity => true,
        BallisticStat.Range => true,
        _ => false,
    };

    /// <summary>
    /// The multiplier one part puts on one stat. A rough fit makes the part's bad side worse,
    /// a tuned fit softens it, and the good side never changes.
    /// </summary>
    public static float Value(BallisticPartPrototype part, BallisticStat stat, bool match, FitGrade grade)
    {
        if (!part.Stats.TryGetValue(stat, out var raw))
            return 1f;

        var good = HigherIsBetter(stat) ? raw > 1f : raw < 1f;
        if (good)
            return raw;

        // How far the part drags this stat the wrong way.
        var slack = grade switch
        {
            FitGrade.Rough => 1.25f,
            FitGrade.Tuned => 0.75f,
            _ => 1f,
        };
        if (match)
            slack *= 0.1f;

        return 1f + (raw - 1f) * slack;
    }

    /// <summary>Every fitted part's multipliers on one stat, multiplied together.</summary>
    public static float Total(GunPlatformComponent platform, IPrototypeManager protos, BallisticStat stat)
    {
        var total = 1f;
        foreach (var fitted in platform.Fitted.Values)
        {
            if (protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var part))
                total *= Value(part, stat, fitted.Match, fitted.Grade);
        }
        return total;
    }

    /// <summary>All the parts that make a gun shoot faster add this much together at most (user, 2026-12-30).</summary>
    public const float MostFaster = 1.4f;

    /// <summary>
    /// The most shots a second the gun can reach with everything on it. It counts from the gun's own rate for the round it
    /// is chambered for, so a well fitted chamber is one of the parts that count.
    /// </summary>
    public static float FastestRate(GunPlatformComponent platform, IPrototypeManager protos)
    {
        var round = platform.Fitted.TryGetValue(BallisticPartSlot.Chamber, out var fitted) && protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var chamber)
            ? chamber.Stats.GetValueOrDefault(BallisticStat.FireRate, 1f)
            : 1f;
        return platform.StockFireRate * round * MostFaster;
    }

    /// <summary>What the gun as it is built does to a round's damage: the round it is chambered for, then every part.</summary>
    public static float Damage(GunPlatformComponent platform, IPrototypeManager protos)
    {
        var round = platform.Fitted.TryGetValue(BallisticPartSlot.Chamber, out var fitted) && protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var chamber)
            ? chamber.RoundDamage
            : platform.RoundDamage;
        return round * Total(platform, protos, BallisticStat.Damage);
    }

    /// <summary>The look the fitted parts call for.</summary>
    public static GunPlatformLook Resolve(GunPlatformComponent platform)
    {
        foreach (var look in platform.Looks)
        {
            if (look.Needs.Count == 0)
                continue;

            var all = true;
            foreach (var need in look.Needs)
            {
                var got = false;
                foreach (var fitted in platform.Fitted.Values)
                {
                    if (fitted.Part == need)
                    {
                        got = true;
                        break;
                    }
                }
                if (!got)
                {
                    all = false;
                    break;
                }
            }
            if (all)
                return look;
        }
        return platform.Bare;
    }

    /// <summary>What a part does, split into what it gives and what it costs.</summary>
    public static (List<string> Good, List<string> Bad) Describe(BallisticPartPrototype part, bool match, FitGrade grade)
    {
        var good = new List<string>();
        var bad = new List<string>();
        foreach (var (stat, _) in part.Stats)
        {
            var v = Value(part, stat, match, grade);
            if (MathF.Abs(v - 1f) < 0.005f)
                continue;

            var helps = HigherIsBetter(stat) ? v > 1f : v < 1f;
            var pct = MathF.Round(MathF.Abs(v - 1f) * 100f);
            var line = $"{stat}:{(v > 1f ? "+" : "-")}{pct}";
            (helps ? good : bad).Add(line);
        }
        return (good, bad);
    }
}
