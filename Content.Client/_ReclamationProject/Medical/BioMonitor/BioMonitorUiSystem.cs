// #Reclamation Project - Pip-Boy bio-monitor client
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Medical.BioMonitor;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

/// <summary>
/// Opens the bio-monitor window when the server sends a state, and tells the server when it closes.
/// </summary>
public sealed class BioMonitorUiSystem : EntitySystem
{
    private BioMonitorWindow? _window;
    private NetEntity _target;
    private bool _closingFromServer;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<BioMonitorStateMessage>(OnState);
        SubscribeNetworkEvent<BioMonitorCloseMessage>(OnServerClose);
        SubscribeNetworkEvent<SelfTreatStartMessage>(OnTreatStart);
        SubscribeNetworkEvent<SelfTreatCancelMessage>(OnTreatCancel);
        SubscribeNetworkEvent<CyberAugmentScreenState>(OnAugmentScreen); // #Reclamation Project
        SubscribeNetworkEvent<CyberAugmentConsentAsk>(OnConsentAsk); // #Reclamation Project
    }

    // #Reclamation Project - self-treatment minigames
    private SelfTreatWindow? _game;

    private void OnTreatStart(SelfTreatStartMessage msg)
    {
        _game?.Close();
        var id = msg.Id;
        var game = new SelfTreatWindow(msg);
        game.OnMistake += () => RaiseNetworkEvent(new SelfTreatMistakeMessage { Id = id });
        game.OnDone += rough =>
        {
            RaiseNetworkEvent(new SelfTreatResultMessage { Id = id, Finished = true, Rough = rough });
            game.Close();
        };
        game.OnNormalWay += () =>
        {
            RaiseNetworkEvent(new SelfTreatNormalMessage { Id = id });
            game.Close();
        };
        game.OnClose += () =>
        {
            if (!game.Sent)
                RaiseNetworkEvent(new SelfTreatResultMessage { Id = id, Finished = false });
            if (_game == game)
                _game = null;
        };
        _game = game;
        game.OpenCentered();
    }

    private void OnTreatCancel(SelfTreatCancelMessage msg)
    {
        if (_game == null || _game.Id != msg.Id)
            return;
        _game.Sent = true;
        _game.Close();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _augments?.Close();
        _augments = null;
        _window?.Close();
        _window = null;
        _game?.Close();
        _game = null;
    }

    private void OnState(BioMonitorStateMessage msg)
    {
        // Switching between the Pip-Boy and Institute look needs a fresh window.
        if (_window != null && _window.Institute != msg.InstituteStyle)
            OnServerClose(new BioMonitorCloseMessage());

        if (_window == null)
        {
            _window = new BioMonitorWindow(msg.InstituteStyle);
            _window.OnClose += OnWindowClosed;
            _window.OnRemove += item => RaiseNetworkEvent(new BioMonitorRemoveRequest { Target = _target, Item = item });
            _window.OnTreat += (part, item) => RaiseNetworkEvent(new BioMonitorTreatRequest { Part = (ushort) part, Item = item });
            _window.OnTreatExact += (part, item) => RaiseNetworkEvent(new BioMonitorTreatRequest { Part = (ushort) part, Item = item, Exact = true });
            _window.OnOperate += (kind, part, organ) => RaiseNetworkEvent(new BioMonitorOperateRequest { Kind = kind, Part = part, Organ = organ });
            _window.OnStopBleed += () => RaiseNetworkEvent(new BioMonitorStopBleedRequest());
            _window.OnAugments += () => RaiseNetworkEvent(new CyberAugmentScreenRequest { Target = _target });
            _window.OpenCentered();
        }

        _target = msg.Target;
        _window.UpdateState(msg);
    }

    private void OnServerClose(BioMonitorCloseMessage msg)
    {
        _augments?.Close(); // #Reclamation Project - the augment screen goes with the bio-monitor
        if (_window == null)
            return;

        _closingFromServer = true;
        _window.Close();
        _closingFromServer = false;
    }

    private void OnWindowClosed()
    {
        _window = null;
        _augments?.Close();
        if (!_closingFromServer)
            RaiseNetworkEvent(new BioMonitorCloseMessage());
    }

    // #Reclamation Project - the augment screen (AUGMENTS button). Refreshes every 2 s while open.
    private AugmentScreenWindow? _augments;

    private void OnAugmentScreen(CyberAugmentScreenState msg)
    {
        var institute = _window?.Institute ?? BioMonitorColors.Institute;
        if (_augments != null && (_augments.Target != msg.Target && _augments.Target != NetEntity.Invalid))
        {
            _augments.Close();
            _augments = null;
        }

        if (_augments == null)
        {
            BioMonitorColors.SetTheme(institute);
            var win = new AugmentScreenWindow(institute);
            win.OnClose += () =>
            {
                if (_augments == win)
                    _augments = null;
            };
            win.OnRefresh += () =>
            {
                if (_window != null)
                    RaiseNetworkEvent(new CyberAugmentScreenRequest { Target = _target });
            };
            _augments = win;
            win.OpenCentered();
        }

        _augments.UpdateState(msg);
    }

    // #Reclamation Project - "X wants to scan your augments. Allow it?"
    private void OnConsentAsk(CyberAugmentConsentAsk msg)
    {
        var id = msg.Id;
        var answered = false;
        var win = new Robust.Client.UserInterface.CustomControls.DefaultWindow
        {
            Title = Loc.GetString("augment-consent-title"),
            MinSize = new System.Numerics.Vector2(340, 110),
        };
        var box = new Robust.Client.UserInterface.Controls.BoxContainer
        {
            Orientation = Robust.Client.UserInterface.Controls.BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
        };
        box.AddChild(new Robust.Client.UserInterface.Controls.Label
        {
            Text = Loc.GetString("augment-consent-question", ("asker", msg.Asker)),
        });
        var buttons = new Robust.Client.UserInterface.Controls.BoxContainer
        {
            Orientation = Robust.Client.UserInterface.Controls.BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            HorizontalAlignment = Robust.Client.UserInterface.Control.HAlignment.Center,
        };
        var yes = new Robust.Client.UserInterface.Controls.Button { Text = Loc.GetString("augment-consent-allow") };
        var no = new Robust.Client.UserInterface.Controls.Button { Text = Loc.GetString("augment-consent-deny") };
        void Answer(bool allow)
        {
            if (answered)
                return;
            answered = true;
            RaiseNetworkEvent(new CyberAugmentConsentReply { Id = id, Yes = allow });
            win.Close();
        }
        yes.OnPressed += _ => Answer(true);
        no.OnPressed += _ => Answer(false);
        win.OnClose += () => Answer(false); // closing the window = no
        buttons.AddChild(yes);
        buttons.AddChild(no);
        box.AddChild(buttons);
        win.Contents.AddChild(box);
        win.OpenCentered();
    }
}
