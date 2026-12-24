// #Reclamation Project - the Institute's files (user, 2026-12-23): the same window in Institute blue, with only the files
// and, for the Director and Division Heads, the log of every change.
using System.Linq;
using Content.Shared._Misfits.Holotape;
using Content.Shared._ReclamationProject.Institute.Files;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._Misfits.Holotape;

public sealed partial class HolotapeWindow
{
    public event Action? OnRequestInstituteLog;
    public event Action<long>? OnRequestInstituteLogText;

    private const string InstituteBlue = "#8FE8FF";
    private const string InstituteDim = "#5B8FA3";

    private bool _institute;
    private List<InstituteFileLogEntry> _logEntries = new();
    private readonly Button _logTab = new() { Visible = false, MinWidth = 80 };
    private readonly BoxContainer _logPanel = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical, VerticalExpand = true, SeparationOverride = 4, Visible = false,
    };
    private readonly LineEdit _logSearch = new() { HorizontalExpand = true };
    private readonly BoxContainer _logList = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true, SeparationOverride = 2,
    };
    private readonly RichTextLabel _logText = new() { HorizontalExpand = true };

    public Button InstituteLogTab => _logTab;
    public string[] InstituteLogLines => _logList.Children.OfType<Button>().Select(b => b.Text ?? string.Empty).ToArray();

    private void InitializeInstitute()
    {
        _logTab.Text = Loc.GetString("institute-files-tab-log");
        _logSearch.PlaceHolder = Loc.GetString("institute-files-log-search");
        TabBar.AddChild(_logTab);

        var list = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false, SizeFlagsStretchRatio = 2 };
        list.AddChild(_logList);
        var text = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false };
        text.AddChild(_logText);
        _logPanel.AddChild(_logSearch);
        _logPanel.AddChild(list);
        _logPanel.AddChild(new PanelContainer { MinHeight = 1, PanelOverride = new StyleBoxFlat(Color.FromHex("#1C4A5A")) });
        _logPanel.AddChild(text);
        DatabasePanel.Parent!.AddChild(_logPanel);

        _logSearch.OnTextChanged += _ => RebuildLog();
        _logTab.OnPressed += _ => ShowInstituteLog(true);
        DatabaseTabButton.OnPressed += _ => ShowInstituteLog(false);
    }

    public void ShowInstituteLog(bool show)
    {
        _logPanel.Visible = show;
        if (!show)
            return;
        DatabasePanel.Visible = false;
        SetLogText(Loc.GetString("institute-files-log-pick"));
        OnRequestInstituteLog?.Invoke();
    }

    /// <summary>Turns the window into the Institute's file browser. Does nothing on any other terminal.</summary>
    public void UpdateInstitute(TerminalDatabaseState? state)
    {
        if (state is not { Institute: true })
            return;

        Title = Loc.GetString("institute-files-title");
        HeaderLabel.Text = Loc.GetString("institute-files-header");
        _logTab.Visible = state.CanAdmin;
        if (!state.CanAdmin && _logPanel.Visible)
        {
            ShowInstituteLog(false);
            DatabasePanel.Visible = true;
        }
        if (_institute)
            return;

        _institute = true;
        TermGreen = InstituteBlue;
        TermDimGreen = InstituteDim;
        BackgroundPanel.PanelOverride = new StyleBoxFlat(Color.FromHex("#0B141A"));
        foreach (var line in new[] { SepTop, SepDatabase, SepDatabaseStatus, SepDatabaseActions })
            line.PanelOverride = new StyleBoxFlat(Color.FromHex("#1C4A5A"));
        foreach (var label in new[] { HeaderLabel, DatabaseEditorPrompt })
            label.FontColorOverride = Color.FromHex(InstituteBlue);
        DatabaseStatusLabel.FontColorOverride = Color.FromHex(InstituteDim);
        DataTabButton.Visible = false;
        DatabaseTabButton.Text = Loc.GetString("institute-files-tab-files");
        SwitchToDatabaseTab();
    }

    public void SetInstituteLog(List<InstituteFileLogEntry> entries)
    {
        _logEntries = entries;
        RebuildLog();
    }

    private static string LogLine(InstituteFileLogEntry e) => Loc.GetString("institute-files-log-line",
        ("time", e.Time.ToString("yyyy-MM-dd HH:mm")), ("round", e.Round), ("who", e.Who),
        ("action", Loc.GetString($"institute-files-action-{e.Action.ToString().ToLowerInvariant()}")), ("path", e.Path));

    private void RebuildLog()
    {
        _logList.RemoveAllChildren();
        var words = _logSearch.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var entry in _logEntries)
        {
            var line = LogLine(entry);
            if (!words.All(w => line.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                continue;
            var button = new Button { Text = line, HorizontalExpand = true, ClipText = true, ToolTip = line };
            button.Label.HorizontalAlignment = HAlignment.Left;
            button.OnPressed += _ =>
            {
                SetLogText(line + (entry.HasText ? "" : "\n\n" + Loc.GetString("institute-files-log-no-text")));
                if (entry.HasText)
                    OnRequestInstituteLogText?.Invoke(entry.Id);
            };
            _logList.AddChild(button);
        }
        if (_logList.ChildCount == 0)
            _logList.AddChild(new Label { Text = Loc.GetString("institute-files-log-empty"), FontColorOverride = Color.FromHex(InstituteDim) });
    }

    public void SetInstituteLogText(long id, string text)
    {
        if (_logEntries.Find(e => e.Id == id) is { } entry)
            SetLogText(LogLine(entry), text);
    }

    private void SetLogText(string head, string? written = null)
    {
        var msg = new FormattedMessage();
        msg.PushColor(Color.FromHex(InstituteDim));
        msg.AddText(head);
        msg.Pop();
        if (written != null)
        {
            msg.PushColor(Color.FromHex(InstituteBlue));
            msg.AddText("\n\n");
            msg.AddMarkupPermissive(written);
            msg.Pop();
        }
        _logText.SetMessage(msg);
    }
}
