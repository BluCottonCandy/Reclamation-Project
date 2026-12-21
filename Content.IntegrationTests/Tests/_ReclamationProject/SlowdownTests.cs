using Content.Shared._Misfits.SpecialStats;
using Content.Shared.Movement.Systems;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class SlowdownTests
{
    [TestCase(0.95f, 1.20f, 1f)]
    [TestCase(0.50f, 1.20f, 0.60f)]
    [TestCase(1f, 1.20f, 1f)]
    [TestCase(0.95f, 0.8f, 0.76f)]
    public void CarryPullRelief(float speed, float strength, float expected)
    {
        var relief = new SpecialCarryPullSpeedModifierEvent(default, strength);
        var movement = new RefreshMovementSpeedModifiersEvent();
        movement.ModifySpeed(1.1f, 1.1f);
        movement.ModifySpeed(relief.ApplyTo(speed), relief.ApplyTo(speed));
        Assert.That(movement.WalkSpeedModifier, Is.EqualTo(1.1f * expected).Within(0.0001f));
        movement.IgnoreSlowdowns = true;
        Assert.That(movement.SprintSpeedModifier, Is.EqualTo(1.1f).Within(0.0001f));
    }

    [TestCase(0.2f)]
    [TestCase(0.4f)]
    [TestCase(0.5f)]
    [TestCase(0.6f)]
    public void WaterRelief(float speed)
    {
        Assert.That(SpeedModifierContactsSystem.ApplyContactResistance(speed, 0f, -0.5f), Is.EqualTo(1f));
        Assert.That(SpeedModifierContactsSystem.ApplyContactResistance(speed, 0f, 1f), Is.EqualTo(speed).Within(0.0001f));
    }
}
