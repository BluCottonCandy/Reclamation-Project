using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Language;
using Content.Shared.Language.Systems;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._ReclamationProject.Institute.Tech;

/// <summary>
/// #Reclamation Project - what someone outside the Institute gets when they open an Institute tablet or computer:
/// pages of Technospeak (user, 2026-12-24). The words are made up here, the real files are never sent to them.
/// </summary>
[UsedImplicitly]
public sealed class InstituteUnreadableBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    protected override void Open()
    {
        base.Open();
        this.CreateWindow<InstituteUnreadableWindow>();
    }
}

public sealed class InstituteUnreadableWindow : FancyWindow
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private const int Pages = 4;
    private static readonly ProtoId<LanguagePrototype> Technospeak = "InstituteTechnospeak";

    private readonly Color _ink;
    private readonly Label _heading = new() { StyleClasses = { "LabelHeading" } };
    private readonly BoxContainer _lines = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 10, HorizontalExpand = true };
    private readonly Button[] _tabs = new Button[Pages];

    public InstituteUnreadableWindow()
    {
        IoCManager.InjectDependencies(this);
        _ink = _prototypes.Index(Technospeak).SpeechOverride.Color ?? Color.FromHex("#91D8EC");
        Title = Loc.GetString("institute-tech-name");
        SetSize = new Vector2(640, 500);
        MinSize = new Vector2(480, 320);

        var root = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 8, Margin = new Thickness(10) };
        ContentsContainer.AddChild(root);
        var tabs = new BoxContainer { SeparationOverride = 4 };
        for (var i = 0; i < Pages; i++)
        {
            var page = i;
            _tabs[i] = new Button { Text = Scramble($"institute-unreadable-tab-{i}"), ToggleMode = true, HorizontalExpand = true, ClipText = true };
            _tabs[i].OnPressed += _ => Show(page);
            tabs.AddChild(_tabs[i]);
        }

        root.AddChild(tabs);
        _heading.FontColorOverride = _ink;
        root.AddChild(new PanelContainer
        {
            VerticalExpand = true,
            PanelOverride = new StyleBoxFlat(Color.FromHex("#0d1a20")) { BorderColor = Color.FromHex("#e5e5e5"), BorderThickness = new Thickness(2) },
            Children =
            {
                new BoxContainer
                {
                    Orientation = LayoutOrientation.Vertical,
                    SeparationOverride = 10,
                    Margin = new Thickness(12),
                    Children = { _heading, new ScrollContainer { VerticalExpand = true, HScrollEnabled = false, Children = { _lines } } },
                },
            },
        });
        Show(0);
    }

    private void Show(int page)
    {
        for (var i = 0; i < Pages; i++)
            _tabs[i].Pressed = i == page;

        _heading.Text = Scramble($"institute-unreadable-tab-{page}");
        _lines.RemoveAllChildren();
        foreach (var line in Loc.GetString($"institute-unreadable-page-{page}").Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var label = new RichTextLabel { HorizontalExpand = true };
            label.SetMessage(ScrambleText(line.Trim()), defaultColor: _ink);
            _lines.AddChild(label);
        }
    }

    private string Scramble(string id) => ScrambleText(Loc.GetString(id));

    /// <summary>The same scrambling as overhearing Technospeak in chat: one scientific term for every word.</summary>
    private string ScrambleText(string text) =>
        _entities.System<SharedLanguageSystem>().ObfuscateSpeech(text, _prototypes.Index(Technospeak));
}
