// #Reclamation Project - the Director's poison resistance (user, 2026-12-22). Done here and not with a damage modifier set,
// because reagents ignore those.
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Damage;

namespace Content.Server._ReclamationProject.Institute.Director;

public sealed class DrugResistanceSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DrugResistanceComponent, BeforeDamageChangedEvent>(OnDamage);
    }

    private void OnDamage(Entity<DrugResistanceComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || !args.Damage.DamageDict.TryGetValue("Poison", out var poison) || poison <= 0)
            return;

        var damage = new DamageSpecifier(args.Damage);
        damage.DamageDict["Poison"] = poison * ent.Comp.PoisonMultiplier;
        args.Damage = damage;
    }

    /// <summary>How long a sting's effect lasts on this target, compared to anyone else.</summary>
    public float StingMultiplier(EntityUid target) =>
        TryComp<DrugResistanceComponent>(target, out var resist) ? resist.Multiplier : 1f;
}
