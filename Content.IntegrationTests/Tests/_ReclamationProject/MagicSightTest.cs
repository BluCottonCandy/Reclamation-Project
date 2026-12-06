using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - spells reach anyone (and any spot) the caster can see: a window in the way is fine, a wall is not.
/// </summary>
[TestFixture]
public sealed class MagicSightTest
{
    [Test]
    public async Task SpellsWorkThroughWindowsNotWalls()
    {
        await using var pair = await PoolManager.GetServerClient();
        var testMap = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = -1; x <= 8; x++)
            {
                for (var y = -2; y <= 2; y++)
                    maps.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), testMap.Tile.Tile);
            }
            EntityCoordinates At(int x, int y) => new(testMap.Grid.Owner, x + 0.5f, y + 0.5f);

            var actions = em.System<SharedActionsSystem>();
            var caster = em.SpawnEntity("MobHuman", At(0, 0));
            var victim = em.SpawnEntity("MobHuman", At(4, 0));
            var boil = em.SpawnEntity("ActionMagicBloodBoil", MapCoordinates.Nullspace);
            var boilAction = (boil, em.GetComponent<EntityTargetActionComponent>(boil));
            var step = em.SpawnEntity("ActionMagicBloodStep", MapCoordinates.Nullspace);
            var stepAction = (step, em.GetComponent<WorldTargetActionComponent>(step));

            Assert.That(actions.ValidateEntityTarget(caster, victim, boilAction), "nothing in the way");

            // A window between them: you can still see them, so Blood Boil and Blood Step work.
            var window = em.SpawnEntity("Window", At(2, 0));
            Assert.That(actions.ValidateEntityTarget(caster, victim, boilAction), "Blood Boil through a window");
            Assert.That(actions.ValidateWorldTarget(caster, At(4, 1), stepAction), "Blood Step to a spot seen through a window");

            // A wall instead: you can't see them, so both are refused.
            em.DeleteEntity(window);
            em.SpawnEntity("WallSolid", At(2, 0));
            em.SpawnEntity("WallSolid", At(2, 1));
            Assert.That(actions.ValidateEntityTarget(caster, victim, boilAction), Is.False, "no Blood Boil through a wall");
            Assert.That(actions.ValidateWorldTarget(caster, At(4, 1), stepAction), Is.False, "no Blood Step through a wall");
        });
        await pair.CleanReturnAsync();
    }
}
