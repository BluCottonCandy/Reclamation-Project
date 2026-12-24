using Content.Client.Holiday;
using Content.Shared.Trigger;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - C4 looks like C4 all year, and disarming a charge doesn't break its picture (user, 2026-12-24).</summary>
[TestFixture]
public sealed class PlasticExplosivePictureTest
{
    [Test]
    public async Task ChargesKeepTheirPicture()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var client = pair.Client;

        foreach (var id in new[] { "C4", "SeismicCharge", "BreachingCharge", "SpiderCharge" })
        {
            EntityUid charge = default;
            await pair.Server.WaitPost(() => charge = pair.Server.EntMan.SpawnEntity(id, map.GridCoords));
            foreach (var state in new[] { TriggerVisualState.Primed, TriggerVisualState.Unprimed })
            {
                await pair.Server.WaitPost(() =>
                    pair.Server.EntMan.System<SharedAppearanceSystem>().SetData(charge, TriggerVisuals.VisualState, state));
                await pair.RunTicksSync(10);
                await client.WaitAssertion(() =>
                {
                    var uid = pair.ToClientUid(charge);
                    Assert.That(client.EntMan.HasComponent<HolidayRsiSwapComponent>(uid), Is.False, $"{id} has a holiday version");
                    var sprite = client.EntMan.GetComponent<SpriteComponent>(uid);
                    var shown = sprite.LayerGetState(sprite.LayerMapGet("base")).Name;
                    Assert.That(shown, Is.EqualTo(state == TriggerVisualState.Primed ? "primed" : "icon"), id);
                    Assert.That(sprite.BaseRSI!.TryGetState(shown, out _), $"{id} has no picture for {state}");
                });
            }

            await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(charge));
        }

        await pair.CleanReturnAsync();
    }
}
