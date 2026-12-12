using System.Linq;
using System.Numerics;
using Content.Server.Lathe;
using Content.Server.Lathe.Components;
using Content.Shared.Lathe;
using Content.Shared.Research.Prototypes;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class FactionFabricatorOutputTest
{
    [TestCase("MilitiaPress", "MilitiaPrintWellKit", 0.25f)]
    [TestCase("MilitiaPress", "MilitiaPrintReclamationMinutemenGeneralPowerArmorHelmet", 0.25f)]
    [TestCase("BoSScribeProtolathe", "BoSDesignMisfitsBoSSquireArmor", 0.25f)]
    [TestCase("Autolathe", "Screwdriver", 0f)]
    public async Task FinishedItemIsVisibleOnTheOutputTile(string machineId, string recipeId, float offsetY)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        EntityUid machine = default;
        EntityUid product = default;

        await pair.Server.WaitAssertion(() =>
        {
            machine = server.SpawnEntity(machineId, map.GridCoords);
            var recipe = pair.Server.ProtoMan.Index<LatheRecipePrototype>(recipeId);
            server.GetComponent<LatheComponent>(machine).CurrentRecipe = recipe;
            server.EnsureComponent<LatheProducingComponent>(machine);
            server.System<LatheSystem>().FinishProducing(machine);

            var item = server.EntityQuery<MetaDataComponent, TransformComponent>()
                .Single(x => x.Item1.EntityPrototype?.ID == recipe.Result!.Value.Id &&
                             x.Item2.ParentUid == map.GridCoords.EntityId);
            product = item.Item1.Owner;
            var center = server.GetComponent<TransformComponent>(machine).Coordinates;
            Assert.That(item.Item2.Coordinates, Is.EqualTo(center.Offset(new Vector2(0, offsetY))));
        });

        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var itemSprite = client.GetComponent<SpriteComponent>(pair.ToClientUid(product));
            var machineSprite = client.GetComponent<SpriteComponent>(pair.ToClientUid(machine));
            Assert.That(itemSprite.DrawDepth, Is.GreaterThan(machineSprite.DrawDepth));
        });
        await pair.CleanReturnAsync();
    }
}
