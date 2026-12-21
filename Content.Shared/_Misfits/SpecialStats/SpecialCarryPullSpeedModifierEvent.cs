namespace Content.Shared._Misfits.SpecialStats;

[ByRefEvent]
public record struct SpecialCarryPullSpeedModifierEvent(EntityUid User, float Multiplier = 1f)
{
    // Resolve relief together with the penalty so immunity cannot discard only the penalty.
    public readonly float ApplyTo(float speed) =>
        speed >= 1f ? speed : MathF.Min(1f, speed * Multiplier);

    public void ModifySpeed(float multiplier)
    {
        Multiplier *= multiplier;
    }
}
