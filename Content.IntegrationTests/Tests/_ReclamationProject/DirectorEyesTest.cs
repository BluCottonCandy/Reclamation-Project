using System.Reflection;
using Content.Client.Overlays.Switchable;
using Content.Client.Stealth;
using Content.Shared.Examine;
using Content.Shared.Implants;
using Content.Shared.Overlays.Switchable;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - only the Director race sees invisible people. Advanced cyber eyes and thermal sight work
/// like they always did for everyone else (user, 2026-12-22).
/// </summary>
[TestFixture, NonParallelizable]
public sealed class DirectorEyesTest
{
    private const float Invisible = -1f;

    [TestCase("MobHuman", true, false)]
    [TestCase("MobAugmentedHuman", true, false)]
    [TestCase("MobGen3Synth", true, false)]
    [TestCase("MobInstituteDirector", false, true)]
    public async Task OnlyTheDirectorSeesInvisiblePeople(string race, bool augmentedEyes, bool director)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.ResolveDependency<IEntityManager>();
        var client = pair.Client.ResolveDependency<IEntityManager>();
        EntityUid viewer = default, hidden = default, plain = default;

        await pair.Server.WaitAssertion(() =>
        {
            viewer = server.SpawnEntity(race, map.GridCoords);
            hidden = server.SpawnEntity("MobHuman", map.GridCoords);
            plain = server.SpawnEntity("MobHuman", map.GridCoords);
            if (augmentedEyes)
                Assert.That(server.System<SharedSubdermalImplantSystem>().AddImplant(viewer, "RPAugCyberEyesAdv"), Is.Not.Null);
            server.EnsureComponent<StealthComponent>(hidden);
            server.System<SharedStealthSystem>().SetVisibility(hidden, Invisible);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, viewer);

            Assert.That(server.HasComponent<NightVisionComponent>(viewer), $"{race} has no night vision");
            var thermal = server.GetComponent<ThermalVisionComponent>(viewer);
            Assert.That(thermal.IsActive, Is.False, "thermal starts switched off");
            Assert.That(thermal.LightRadius, Is.EqualTo(15f));
            Assert.That(server.System<ExamineSystemShared>().CanExamine(viewer, hidden), Is.EqualTo(director),
                $"{race} examining an invisible person");
        });
        await pair.RunTicksSync(10);
        await Check(false);

        // The thermal button on the action bar.
        await pair.Server.WaitPost(() =>
            server.EventBus.RaiseLocalEvent(viewer, new ToggleThermalVisionEvent { Performer = viewer }));
        await pair.RunTicksSync(10);
        await Check(true);

        await pair.Server.WaitPost(() =>
            server.EventBus.RaiseLocalEvent(viewer, new ToggleThermalVisionEvent { Performer = viewer }));
        await pair.RunTicksSync(10);
        await Check(false);
        await pair.CleanReturnAsync();

        async Task Check(bool thermalOn)
        {
            await pair.Client.WaitAssertion(() =>
            {
                var eyes = client.GetEntity(server.GetNetEntity(viewer));
                Assert.That(pair.Client.PlayerMan.LocalEntity, Is.EqualTo(eyes));
                Assert.That(client.GetComponent<ThermalVisionComponent>(eyes).IsActive, Is.EqualTo(thermalOn));

                // The live thermal overlay this player looks through.
                var system = client.System<Content.Client.Overlays.Switchable.ThermalVisionSystem>();
                var overlay = (ThermalVisionOverlay) typeof(Content.Client.Overlays.Switchable.ThermalVisionSystem)
                    .GetField("_thermalOverlay", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(system)!;
                Assert.That(overlay.Comp != null, Is.EqualTo(thermalOn), $"{race}: thermal view on = {thermalOn}");
                if (thermalOn)
                    Assert.That(overlay.LightRadius, Is.EqualTo(15f), $"{race}: thermal light");
                Assert.That(SeenOnThermal(overlay, plain), $"{race}: normal people show on thermal");
                Assert.That(SeenOnThermal(overlay, hidden), Is.EqualTo(director), $"{race}: invisible person on thermal");

                var stealth = client.System<StealthSystem>();
                var target = client.GetEntity(server.GetNetEntity(hidden));
                var normal = stealth.GetVisibility(target);
                Assert.That(normal, Is.EqualTo(Invisible).Within(0.01f));
                var expected = !director ? Invisible : thermalOn ? 1f : 0.85f;
                Assert.That(stealth.VisibilityToPlayer(normal), Is.EqualTo(expected).Within(0.01f),
                    $"{race}: how visible an invisible person is, thermal on = {thermalOn}");
            });
        }

        bool SeenOnThermal(ThermalVisionOverlay overlay, EntityUid serverUid)
        {
            var uid = client.GetEntity(server.GetNetEntity(serverUid));
            return (bool) typeof(ThermalVisionOverlay).GetMethod("CanSee", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(overlay, new object[] { uid, client.GetComponent<SpriteComponent>(uid) })!;
        }
    }
}
