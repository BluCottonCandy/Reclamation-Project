using System.Linq;
using Content.Shared.Light.Components;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.GunPlatforms;

/// <summary>
/// #Reclamation Project - what a gun part does, in plain words: the good lines and the bad ones. Every number is read off
/// the part itself, so the words are never out of step with what it really does.
/// </summary>
public static class GunPartText
{
    public static (List<string> Good, List<string> Bad) Describe(EntityPrototype item, IComponentFactory factory, IPrototypeManager prototypes, bool match, FitGrade grade)
    {
        var (good, bad) = (new List<string>(), new List<string>());

        if (item.TryGetComponent<BallisticPartComponent>(out var loose, factory) && prototypes.TryIndex(loose.Part, out var part))
        {
            // Reload is only a note on the part: nothing in the game reads it, so it is not promised here.
            foreach (var stat in part.Stats.Keys.Where(s => s != BallisticStat.Reload))
                Change(stat.ToString().ToLowerInvariant(), GunPlatformMath.Value(part, stat, match, grade), !GunPlatformMath.HigherIsBetter(stat));
            // What it takes and what it needs is more than a number.
            if (part.Cartridge != null || part.MagazineTag != null)
            {
                if (part.EffectText is { } effect)
                    good.Insert(0, Loc.GetString(effect).TrimEnd('.'));
                if (part.CatchText is { } but)
                    bad.Add(Loc.GetString(but).TrimEnd('.'));
            }
        }

        if (item.TryGetComponent<GunLightBoltComponent>(out var light, factory))
        {
            Change("firerate", 1f / light.FireRateMultiplier, false);
            Bad("light-bolt");
        }

        if (item.TryGetComponent<GunMatchBoltComponent>(out var matched, factory))
        {
            Change("spread", matched.AccuracyMultiplier, true);
            Change("firerate", 1f / matched.FireRateMultiplier, false);
        }

        if (item.TryGetComponent<GunSquadBoltComponent>(out var squad, factory))
        {
            Good("squad-bolt", ("min", squad.MinRate), ("max", squad.MaxRate));
            Bad("squad-bolt-needs");
            Change("climb", squad.ClimbMultiplier, true);
        }

        if (item.TryGetComponent<GunMuzzleBrakeComponent>(out var brake, factory))
        {
            Change("recoil", brake.RecoilMultiplier, true);
            Change("spread", brake.RecoilMultiplier, true);
            Bad("brake-loud");
        }

        if (item.TryGetComponent<GunFoulingSuppressorComponent>(out var can, factory))
        {
            Good("quiet");
            Bad("clogs", ("rounds", can.RoundsBeforeFouling));
        }

        if (item.TryGetComponent<GunSuppressorComponent>(out var suppressor, factory))
        {
            Good("quiet");
            Change("range", suppressor.VelocityMultiplier, false);
        }

        if (item.TryGetComponent<GunScopeComponent>(out var scope, factory))
        {
            Good("scope", ("percent", Percent(scope.WieldedAccuracyMultiplier)));
            Bad("scope-hip", ("times", scope.HipAccuracyMultiplier.ToString("0.#")));
        }

        if (item.TryGetComponent<GunRedDotComponent>(out var dot, factory))
        {
            Change("spread", dot.AccuracyMultiplier, true);
            Change("settle", dot.DecayMultiplier, false);
        }

        if (item.TryGetComponent<GunHoloSightComponent>(out var holo, factory))
            Change("spread", holo.AccuracyMultiplier, true);
        if (item.TryGetComponent<GunLaserSightComponent>(out var laser, factory))
            Change("spread", laser.AccuracyMultiplier, true);

        if (item.TryGetComponent<GunGripComponent>(out var grip, factory))
        {
            Change("recoil", grip.RecoilMultiplier, true);
            Change("spread", grip.RecoilMultiplier, true);
        }

        if (item.HasComp<GunBipodComponent>(factory))
        {
            Good("bipod");
            Bad("bipod-slow");
        }

        if (item.TryGetComponent<GunUnderbarrelComponent>(out var under, factory))
        {
            Good("under", ("rounds", under.Capacity));
            Bad("under-rail");
        }

        if (item.HasComp<UnpoweredFlashlightComponent>(factory))
            Good("light");
        if (item.HasComp<Content.Shared.Weapons.Melee.MeleeWeaponComponent>(factory) && item.HasComp<GunAttachmentVisualComponent>(factory))
            Good("bayonet");

        if (item.TryGetComponent<GunFoldingStockComponent>(out var folding, factory))
        {
            Good("folding", ("percent", Percent(folding.UnfoldedControlMultiplier)));
            Bad("folding-in", ("percent", Percent(folding.FoldedControlMultiplier)));
        }

        if (item.TryGetComponent<GunFixedStockComponent>(out var stock, factory))
        {
            Change("spread", stock.Spread, true);
            Change("recoil", stock.Recoil, true);
            Change("climb", stock.Climb, true);
            Change("settle", stock.Settle, false);
            Change("firerate", stock.FireRate, false);
        }

        if (item.TryGetComponent<BallisticAmmoProviderComponent>(out var magazine, factory) && !item.HasComp<GunUnderbarrelComponent>(factory))
        {
            Good("rounds", ("rounds", magazine.Capacity));
            if (item.HasComp<TapedMagazineComponent>(factory))
                Good("taped", ("rounds", magazine.Capacity));
            if (item.TryGetComponent<PlatformMagazineComponent>(out var handling, factory))
                Change("spread", handling.Spread, true);
        }

        return (good, bad);

        void Good(string id, params (string, object)[] args) => good.Add(Loc.GetString($"gun-part-{id}", args));
        void Bad(string id, params (string, object)[] args) => bad.Add(Loc.GetString($"gun-part-{id}", args));

        // "20% more damage", on whichever side it belongs.
        void Change(string stat, float value, bool lessIsBetter)
        {
            var percent = Percent(value);
            if (percent == 0)
                return;
            (value > 1f != lessIsBetter ? good : bad).Add(Loc.GetString($"gun-part-stat-{stat}-{(value > 1f ? "up" : "down")}", ("percent", percent)));
        }
    }

    private static int Percent(float value) => (int) MathF.Round(MathF.Abs(value - 1f) * 100f);
}
