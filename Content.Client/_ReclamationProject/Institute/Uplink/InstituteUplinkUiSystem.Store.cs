using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ReclamationProject.Institute.Uplink;

// #Reclamation Project - network window: caps trade, purchase requests, store locks and the buy log (user, 2026-12-22).
public sealed partial class InstituteUplinkUiSystem
{
    private string _capsAmount = string.Empty;
    private string _lockSearch = string.Empty;
    private string _logSearch = string.Empty;

    private static BoxContainer Line(string text, params Button[] buttons)
    {
        var line = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        line.AddChild(new Label { Text = text, HorizontalExpand = true, ClipText = true, ToolTip = text });
        foreach (var button in buttons)
            line.AddChild(button);
        return line;
    }

    private void BuildCapsTrade(BoxContainer root, InstituteNetworkStateEvent state)
    {
        if (!state.CanTradeCaps)
            return;

        root.AddChild(Heading(Loc.GetString("institute-trade-caps-heading", ("rate", state.CapsPerPoint))));
        root.AddChild(new Label { Text = Loc.GetString("institute-trade-caps-have", ("carried", state.CapsCarried), ("saved", state.CapsSaved)) });

        var amount = new LineEdit { Text = _capsAmount, PlaceHolder = Loc.GetString("institute-trade-caps-amount"), HorizontalExpand = true };
        var trade = new Button();
        void Update()
        {
            var points = int.TryParse(_capsAmount, out var caps) && caps > 0 ? caps / state.CapsPerPoint : 0;
            trade.Text = Loc.GetString("institute-trade-caps-button", ("points", points));
            trade.Disabled = points < 1 || caps > (long) state.CapsCarried + state.CapsSaved;
        }
        amount.OnTextChanged += a =>
        {
            _capsAmount = a.Text;
            Update();
        };
        trade.OnPressed += _ =>
        {
            if (!int.TryParse(_capsAmount, out var caps))
                return;
            _capsAmount = string.Empty;
            RaiseNetworkEvent(new InstituteTradeCapsEvent { Caps = caps });
        };
        Update();

        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        row.AddChild(amount);
        row.AddChild(trade);
        root.AddChild(row);
    }

    /// <summary>Healing nanites of everyone below the viewer: off and on (user, 2026-12-23).</summary>
    private void BuildNanites(BoxContainer root, InstituteNetworkStateEvent state)
    {
        if (!state.CanControlNanites)
            return;

        root.AddChild(Heading(Loc.GetString("institute-nanites-heading")));
        if (state.Nanites.Count == 0)
        {
            root.AddChild(new Label { Text = Loc.GetString("institute-nanites-empty"), FontColorOverride = Color.Gray });
            return;
        }

        var allOff = new Button { Text = Loc.GetString("institute-nanites-all-off"), Disabled = state.Nanites.All(n => !n.On) };
        allOff.OnPressed += _ => RaiseNetworkEvent(new InstituteSetNanitesEvent());
        var allOn = new Button { Text = Loc.GetString("institute-nanites-all-on"), Disabled = state.Nanites.All(n => n.On || n.Locked) };
        allOn.OnPressed += _ => RaiseNetworkEvent(new InstituteSetNanitesEvent { On = true });
        root.AddChild(new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4, Children = { allOff, allOn } });

        foreach (var entry in state.Nanites)
        {
            var toggle = new Button { Text = Loc.GetString(entry.On ? "institute-nanites-off" : "institute-nanites-on"), Disabled = entry.Locked };
            toggle.OnPressed += _ => RaiseNetworkEvent(new InstituteSetNanitesEvent { Target = entry.Body, On = !entry.On });
            root.AddChild(Line(Loc.GetString("institute-nanites-line", ("name", entry.Name), ("job", entry.Job),
                ("state", Loc.GetString(entry.Emp ? "institute-nanites-state-emp" : entry.On ? "institute-nanites-state-on" : entry.Locked ? "institute-nanites-state-locked" : "institute-nanites-state-off"))), toggle));
        }
    }

    private void BuildPurchaseRequests(BoxContainer root, InstituteNetworkStateEvent state)
    {
        if (!state.IsDirector || state.PurchaseRequests.Count == 0)
            return;

        root.AddChild(Heading(Loc.GetString("institute-store-requests-heading")));
        foreach (var request in state.PurchaseRequests)
        {
            var id = request.Id;
            var approve = new Button { Text = Loc.GetString("institute-overwatch-approve") };
            approve.OnPressed += _ => RaiseNetworkEvent(new InstituteAnswerPurchaseEvent { Id = id, Approve = true });
            var deny = new Button { Text = Loc.GetString("institute-overwatch-deny") };
            deny.OnPressed += _ => RaiseNetworkEvent(new InstituteAnswerPurchaseEvent { Id = id });
            root.AddChild(Line(Loc.GetString("institute-store-request", ("name", request.Buyer), ("item", request.Item), ("price", request.Price)), approve, deny));
        }
    }

    private void BuildLocks(BoxContainer root, InstituteNetworkStateEvent state)
    {
        root.AddChild(Heading(Loc.GetString("institute-store-locks-heading")));
        var search = new LineEdit { Text = _lockSearch, PlaceHolder = Loc.GetString("institute-store-locks-search"), HorizontalExpand = true };
        root.AddChild(search);
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
        root.AddChild(list);

        void Fill()
        {
            list.RemoveAllChildren();
            var text = _lockSearch.Trim();
            // Locked items always show; search to find one to lock.
            foreach (var entry in state.Locks.Where(e => text.Length == 0 ? e.Locked : e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(40))
            {
                var toggle = new Button { Text = Loc.GetString(entry.Locked ? "institute-store-unlock" : "institute-store-lock") };
                toggle.OnPressed += _ => RaiseNetworkEvent(new InstituteLockItemEvent { Listing = entry.Listing, Locked = !entry.Locked });
                list.AddChild(Line(Loc.GetString("institute-network-stock-line", ("item", entry.Name), ("price", entry.Price)), toggle));
            }
        }
        search.OnTextChanged += a =>
        {
            _lockSearch = a.Text;
            Fill();
        };
        Fill();
    }

    private void BuildBuyLog(BoxContainer root, InstituteNetworkStateEvent state)
    {
        if (!state.CanReadBuyLog)
            return;

        root.AddChild(Heading(Loc.GetString("institute-store-log-heading")));
        if (state.BuyLog.Count == 0)
        {
            root.AddChild(new Label { Text = Loc.GetString("institute-store-log-empty"), FontColorOverride = Color.Gray });
            return;
        }

        var search = new LineEdit { Text = _logSearch, PlaceHolder = Loc.GetString("institute-store-log-search"), HorizontalExpand = true };
        root.AddChild(search);
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
        root.AddChild(list);
        void Fill()
        {
            list.RemoveAllChildren();
            var text = _logSearch.Trim();
            foreach (var entry in state.BuyLog.Where(e => text.Length == 0 ||
                         e.Buyer.Contains(text, StringComparison.OrdinalIgnoreCase) || e.Item.Contains(text, StringComparison.OrdinalIgnoreCase)))
            {
                list.AddChild(Line(Loc.GetString("institute-store-log-line", ("time", entry.Time.ToString(@"hh\:mm\:ss")),
                    ("name", entry.Buyer), ("item", entry.Item), ("price", entry.Price))));
            }
        }
        search.OnTextChanged += a =>
        {
            _logSearch = a.Text;
            Fill();
        };
        Fill();
    }
}
