// #Reclamation Project - an action icon bigger than its button covers the whole action menu (user, 2026-12-26).
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Shared.Actions;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class ActionIconSizeTest
{
    [Test]
    public async Task IconsFitTheirButton()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true }); // the sprite system needs a connected client
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var em = client.ResolveDependency<IEntityManager>();
            var sprites = em.System<SpriteSystem>();
            var tooBig = new List<string>();
            var seen = 0;
            foreach (var proto in client.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<EntityPrototype>())
            {
                foreach (var action in proto.Components.Values.Select(c => c.Component).OfType<BaseActionComponent>())
                {
                    foreach (var icon in new[] { action.Icon, action.IconOn, action.IconDisabled, action.IconCooldown })
                    {
                        if (icon == null)
                            continue;
                        seen++;
                        if (sprites.Frame0(icon).Size is var size && (size.X > 64 || size.Y > 64))
                            tooBig.Add($"{proto.ID}: {size}");
                    }
                }
            }
            Assert.That(seen, Is.GreaterThan(100));
            Assert.That(tooBig, Is.Empty);

            // Even a huge picture stays inside the button.
            var button = new ActionButton(em, sprites);
            var picture = sprites.Frame0(new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/paint-roller-solid.svg.192dpi.png")));
            Assert.That(picture.Size.X, Is.EqualTo(512));
            // Every picture spot, also the ones inside boxes: the small corner one was missed the first time.
            var spots = Inside(button).OfType<Robust.Client.UserInterface.Controls.TextureRect>().Where(c => c != button.Button).ToList();
            Assert.That(spots, Has.Count.EqualTo(2), "the big picture and the small corner one");
            foreach (var spot in spots)
            {
                spot.Texture = picture;
                spot.Visible = true;
            }
            var item = em.SpawnEntity("N14WeaponShotgunSawedOff", MapCoordinates.Nullspace);
            em.GetComponent<SpriteComponent>(item).Scale = new Vector2(4, 4);
            var views = Inside(button).OfType<Robust.Client.UserInterface.Controls.SpriteView>().ToList();
            Assert.That(views, Has.Count.EqualTo(2));
            foreach (var view in views)
            {
                view.SetEntity(item);
                view.Visible = true;
            }
            button.Measure(new Vector2(float.PositiveInfinity));
            Assert.That(button.DesiredSize, Is.EqualTo(new Vector2(64, 64)));
            em.DeleteEntity(item);
        });
        await pair.CleanReturnAsync();
    }

    private static IEnumerable<Robust.Client.UserInterface.Control> Inside(Robust.Client.UserInterface.Control control)
        => control.Children.SelectMany(c => Inside(c).Prepend(c));
}
