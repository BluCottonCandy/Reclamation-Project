using Content.Shared._ReclamationProject.Hunting;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Hunting;

public sealed class HuntDeskBoundUserInterface(EntityUid owner, Enum key) : BoundUserInterface(owner, key)
{
    protected override void Open()
    {
        base.Open();
        var window = this.CreateWindow<HuntDeskWindow>();
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        window.Contents.AddChild(box);
        void Line(string text) => box.AddChild(new Label { Text = text });
        void Option(string text, int choice)
        {
            var button = new Button { Text = text };
            button.OnPressed += _ => SendMessage(new HuntRequest(choice));
            box.AddChild(button);
        }

        switch ((HuntDeskKey) UiKey)
        {
            case HuntDeskKey.Board:
                window.Title = "Wasteland bounty board";
                Line("Take a paper contract. Anyone can collect the reward.");
                for (var i = 0; i < HuntOffers.List.Length; i++)
                {
                    var offer = HuntOffers.List[i];
                    Option($"{offer.Count} × {offer.Name}  —  {offer.Reward} caps", i);
                }
                Option("Redeem contract in active hand", -1);
                break;
            case HuntDeskKey.Buyer:
                window.Title = "Tribal hunter";
                Line("Hello Traveler, I am always in need of food for my tribe.");
                Line("Bring me meat, or leather and I will pay you a reliable ammount");
                Line("Meat 7 caps each   •   Leather 8 caps each");
                Option("Sell all meat and leather from inventory", 0);
                Option("Sell all meat and leather from pulled crate", 1);
                break;
            case HuntDeskKey.Snare:
                window.Title = "Rabbit snare";
                Line("Set the snare and return in three minutes.");
                Option("Set or check snare", 0);
                break;
        }
    }
}

public sealed class HuntDeskWindow : DefaultWindow { }
