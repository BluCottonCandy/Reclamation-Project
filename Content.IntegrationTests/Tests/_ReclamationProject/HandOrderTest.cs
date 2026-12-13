using System.Linq;
using Content.Client.UserInterface.Systems.Hands.Controls;
using Content.Shared.Hands.Components;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the hand bar keeps the hands in body order (right, middle, left) whatever order they're
/// added in. A hand that came back after its arm healed used to go to the end, swapping the hands so each item
/// status panel showed the other hand's item.
/// </summary>
[TestFixture]
public sealed class HandOrderTest
{
    [Test]
    public async Task HandComingBackKeepsItsPlace()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;

        await client.WaitAssertion(() =>
        {
            var container = new HandsContainer();
            string[] Order() => container.GetButtons().OrderBy(b => b.GetPositionInParent())
                .Select(b => b.HandLocation.ToString()).ToArray();

            // Added left first: still shown right, left.
            container.AddButton(new HandButton("left hand", HandLocation.Left));
            container.AddButton(new HandButton("right hand", HandLocation.Right));
            Assert.That(Order(), Is.EqualTo(new[] { "Right", "Left" }), "hands added out of order");

            // The right arm fails and heals: its hand is removed and added again.
            container.RemoveButton(container.GetButton("right hand")!); // the same call the hand UI makes
            container.AddButton(new HandButton("right hand", HandLocation.Right));
            Assert.That(Order(), Is.EqualTo(new[] { "Right", "Left" }), "the right hand moved after coming back");

            // Same for the left arm, with an extra middle hand around.
            container.AddButton(new HandButton("middle hand", HandLocation.Middle));
            container.RemoveButton(container.GetButton("left hand")!);
            container.AddButton(new HandButton("left hand", HandLocation.Left));
            Assert.That(Order(), Is.EqualTo(new[] { "Right", "Middle", "Left" }), "hands out of order with a middle hand");

            container.Clear();
        });

        await pair.CleanReturnAsync();
    }
}
