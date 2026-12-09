using Content.Client.DamageState;
using Robust.Client.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests.NPC;

[TestFixture]
public sealed class ArmoredMutantVisualsTest
{
    [TestCase("N14MobSuperMutantArmored")]
    [TestCase("ReclamationExpeditionSuperMutantArmored")]
    public async Task LivingMutantHasArtInEveryDirection(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        NetEntity net = default;
        await pair.Server.WaitPost(() => net = server.GetNetEntity(server.SpawnAtPosition(prototype, map.GridCoords)));
        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var mutant = client.GetEntity(net);
            var sprite = client.GetComponent<SpriteComponent>(mutant);
            var sprites = client.System<SpriteSystem>();
            Assert.That(sprites.LayerMapTryGet((mutant, sprite), DamageStateVisualLayers.Base, out var layer, false), Is.True);
            var state = sprites.LayerGetRsiState((mutant, sprite), layer).Name;
            Assert.That(state, Is.EqualTo("armored"));
            var rsi = sprites.LayerGetEffectiveRsi((mutant, sprite), layer)!;
            using var stream = pair.Client.ResolveDependency<IResourceManager>().ContentFileRead(rsi.Path / (state + ".png"));
            using var sheet = Image.Load<Rgba32>(stream);
            Assert.That(sheet.Width, Is.EqualTo(4 * rsi.Size.X));
            Assert.That(sheet.Height, Is.EqualTo(rsi.Size.Y));
            for (var direction = 0; direction < 4; direction++)
            {
                var visible = false;
                for (var y = 0; y < sheet.Height && !visible; y++)
                for (var x = 0; x < rsi.Size.X && !visible; x++)
                    visible = sheet[direction * rsi.Size.X + x, y].A != 0;
                Assert.That(visible, Is.True, $"The {prototype} frame for direction {direction} is transparent.");
            }
        });
        await pair.CleanReturnAsync();
    }
}
