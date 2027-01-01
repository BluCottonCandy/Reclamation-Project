using System.Numerics;
using Content.Server.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Tests.Server.NPC;

[TestFixture]
public sealed class CompanionMovementTest
{
    private static MapCoordinates At(float x, int map = 1) => new(new Vector2(x, 0), new MapId(map));

    [Test]
    public void DetectOwnerTransfer()
    {
        var start = At(0);
        Assert.That(CompanionMovement.OwnerMoved(null, null, start, null), Is.False);
        Assert.That(CompanionMovement.OwnerMoved(start, null, At(8), null), Is.False);
        Assert.That(CompanionMovement.OwnerMoved(start, null, At(8.1f), null), Is.True);
        Assert.That(CompanionMovement.OwnerMoved(start, null, At(0, 2), null), Is.True);
        Assert.That(CompanionMovement.OwnerMoved(start, null, start, new EntityUid(5)), Is.True);
    }

    [Test]
    public void RecoverLostCompanion()
    {
        Assert.That(CompanionMovement.NeedsCatchUp(At(0), At(14), 2), Is.False);
        Assert.That(CompanionMovement.NeedsCatchUp(At(0), At(14.1f), 0), Is.True);
        Assert.That(CompanionMovement.NeedsCatchUp(At(0), At(0, 2), 0), Is.True);
        Assert.That(CompanionMovement.NeedsCatchUp(At(0), At(0), 3), Is.True);
    }

    [Test]
    public void ResumeOutsideWiderRadius()
    {
        Assert.That(CompanionMovement.Settled(At(0), At(1.5f), true), Is.True);
        Assert.That(CompanionMovement.Settled(At(0), At(1.6f), true), Is.False);
        Assert.That(CompanionMovement.Settled(At(0), At(2.25f), false), Is.True);
        Assert.That(CompanionMovement.Settled(At(0), At(2.3f), false), Is.False);
        Assert.That(CompanionMovement.Settled(At(0), At(0, 2), false), Is.False);
    }
}
