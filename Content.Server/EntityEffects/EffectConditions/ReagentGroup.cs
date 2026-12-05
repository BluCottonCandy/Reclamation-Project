using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Server.EntityEffects.EffectConditions;

public sealed partial class ReagentGroup : EntityEffectCondition
{
    [DataField(required: true)]
    public HashSet<string> Groups = [];

    public override bool Condition(EntityEffectBaseArgs args)
    {
        return args is EntityEffectReagentArgs { Reagent: {} reagent } && Groups.Contains(reagent.Group);
    }

    public override string GuidebookExplanation(IPrototypeManager prototype)
    {
        return Loc.GetString("reagent-effect-condition-reagent-group", ("groups", string.Join(", ", Groups)));
    }
}
