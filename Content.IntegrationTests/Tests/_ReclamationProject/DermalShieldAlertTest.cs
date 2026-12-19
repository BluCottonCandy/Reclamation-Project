using Content.Shared.Alert;
using Content.Shared.Implants;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the dermal shields show on the right of the screen like the relay teleport recharge:
/// an icon with the hits left on it (user, 2026-12-19).
/// </summary>
[TestFixture]
public sealed class DermalShieldAlertTest
{
    [Test]
    public async Task ShieldShowsHitsLeft()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid body = default;

        await pair.Server.WaitAssertion(() =>
        {
            body = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(body, "RPAugDermalShieldsAdv");
        });
        await pair.RunTicksSync(5);

        await pair.Server.WaitAssertion(() =>
        {
            var alerts = em.System<AlertsSystem>();
            Assert.That(alerts.IsShowingAlert(body, "RPDermalShield"), "no dermal shield icon after putting the augment in");
            var active = alerts.GetActiveAlerts(body)!;
            var state = active.First(a => a.Key.AlertType == "RPDermalShield").Value;
            Assert.That(state.Severity, Is.EqualTo((short) 6), "a fresh shield doesn't show 6 hits left");
        });

        await pair.CleanReturnAsync();
    }
}
