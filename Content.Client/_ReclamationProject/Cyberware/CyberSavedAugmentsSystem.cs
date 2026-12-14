// #Reclamation Project - character editor: "Saved augments" window. Lists the augments saved on the character
// and lets the player remove any of them before the next round.
using Content.Shared._ReclamationProject.Cyberware;
using Robust.Client.Player;
using Robust.Shared.Network;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Cyberware;

public sealed class CyberSavedAugmentsSystem : SharedAugmentWhitelistSystem
{
    [Dependency] private readonly IPlayerManager _players = default!;
    public event Action? PricingChanged;
    public bool? LocalWhitelist { get; private set; }

    public override bool IsWhitelisted(NetUserId user) =>
        _players.LocalSession?.UserId == user && LocalWhitelist == true;

    private SavedAugmentsWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<CyberSavedAugmentsEvent>(OnSaved);
        SubscribeNetworkEvent<AugmentWhitelistStatusEvent>(OnWhitelistStatus);
    }

    private void OnWhitelistStatus(AugmentWhitelistStatusEvent ev)
    {
        if (LocalWhitelist == ev.Whitelisted)
            return;

        LocalWhitelist = ev.Whitelisted;
        PricingChanged?.Invoke();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _window?.Close();
    }

    public void Open(string character)
    {
        _window?.Close();
        _window = new SavedAugmentsWindow(character, index => RaiseNetworkEvent(new CyberSavedAugmentsRemoveEvent(character, index)));
        _window.OnClose += () => _window = null;
        _window.OpenCentered();
        RaiseNetworkEvent(new CyberSavedAugmentsRequestEvent(character));
    }

    private void OnSaved(CyberSavedAugmentsEvent ev)
    {
        if (_window != null && _window.Character == ev.Character)
            _window.Show(ev);
    }
}

public sealed class SavedAugmentsWindow : DefaultWindow
{
    public readonly string Character;
    private readonly Action<int> _remove;
    private readonly BoxContainer _list;

    public SavedAugmentsWindow(string character, Action<int> remove)
    {
        Character = character;
        _remove = remove;
        Title = Loc.GetString("cyber-saved-title", ("name", character));
        MinSize = new System.Numerics.Vector2(380, 300);
        _list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(6) };
        _list.AddChild(new Label { Text = Loc.GetString("cyber-saved-loading") });
        Contents.AddChild(new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, Children = { _list } });
    }

    public void Show(CyberSavedAugmentsEvent ev)
    {
        _list.RemoveAllChildren();
        if (!ev.Whitelisted)
            _list.AddChild(new Label { Text = Loc.GetString("cyber-saved-not-whitelisted"), FontColorOverride = Color.Orange });

        _list.AddChild(new Label { Text = Loc.GetString("cyber-saved-expander", ("doses", ev.ExpanderDoses)) });

        if (ev.Augments.Count == 0)
        {
            _list.AddChild(new Label { Text = Loc.GetString("cyber-saved-none") });
            return;
        }

        for (var i = 0; i < ev.Augments.Count; i++)
        {
            var entry = ev.Augments[i];
            var index = i;
            var text = entry.Name;
            if (entry.Broken)
                text += " " + Loc.GetString("cyber-saved-broken");
            else if (entry.ShutDown)
                text += " " + Loc.GetString("cyber-saved-off");

            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, Margin = new Thickness(0, 2) };
            row.AddChild(new Label { Text = text, HorizontalExpand = true });
            var button = new Button { Text = Loc.GetString("cyber-saved-remove"), StyleClasses = { "Caution" } };
            button.OnPressed += _ => _remove(index);
            row.AddChild(button);
            _list.AddChild(row);
        }
    }
}
