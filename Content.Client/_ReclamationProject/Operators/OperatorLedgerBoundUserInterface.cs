using System.Numerics;
using Content.Shared._ReclamationProject.Operators;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Operators;

[UsedImplicitly]
public sealed class OperatorLedgerBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private OperatorLedgerWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<OperatorLedgerWindow>();
        _window.Request += request => SendMessage(request);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is OperatorLedgerState ledger)
            _window?.Display(ledger);
    }
}

public sealed class OperatorLedgerWindow : DefaultWindow
{
    public event Action<OperatorLedgerRequest>? Request;
    private readonly BoxContainer _tabs = new();
    private readonly BoxContainer _rows = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private readonly BoxContainer _pages = new();

    public OperatorLedgerWindow()
    {
        Title = Loc.GetString("operators-ledger-title");
        MinSize = new Vector2(470, 340);
        SetSize = new Vector2(610, 530);
        var body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        scroll.AddChild(_rows);
        body.AddChild(_tabs);
        body.AddChild(scroll);
        body.AddChild(_pages);
        Contents.AddChild(body);
    }

    private void AddButton(BoxContainer parent, string text, OperatorLedgerRequest request, bool disabled = false)
    {
        var button = new Button { Text = text, Disabled = disabled, HorizontalExpand = true };
        button.OnPressed += _ => Request?.Invoke(request);
        parent.AddChild(button);
    }

    public void Display(OperatorLedgerState state)
    {
        _tabs.RemoveAllChildren();
        _rows.RemoveAllChildren();
        _pages.RemoveAllChildren();
        AddButton(_tabs, Loc.GetString("operators-ledger-current", ("count", state.Current)), new(false, 0), !state.Archive);
        AddButton(_tabs, Loc.GetString("operators-ledger-finished", ("count", state.Finished)), new(true, 0), state.Archive);
        if (state.Rows.Length == 0)
            _rows.AddChild(new Label { Text = Loc.GetString("operators-ledger-empty") });

        foreach (var row in state.Rows)
        {
            var heading = new BoxContainer();
            heading.AddChild(new Label { Text = row.Status, Modulate = Color.FromHex("#E6C68C") });
            if (!state.Archive)
                AddButton(heading, Loc.GetString(row.Funded ? "operators-ledger-refund" : "operators-ledger-void"),
                    new(false, state.Page, row.Number));
            _rows.AddChild(heading);
            var details = new RichTextLabel { HorizontalExpand = true, Margin = new Thickness(0, 2, 0, 14) };
            details.SetMessage(row.Parties + "\n" + row.Terms);
            _rows.AddChild(details);
        }

        AddButton(_pages, Loc.GetString("operators-ledger-prev"), new(state.Archive, state.Page - 1), state.Page == 0);
        _pages.AddChild(new Label { Text = $"  {state.Page + 1} / {state.Pages}  " });
        AddButton(_pages, Loc.GetString("operators-ledger-next"), new(state.Archive, state.Page + 1), state.Page + 1 >= state.Pages);
    }
}
