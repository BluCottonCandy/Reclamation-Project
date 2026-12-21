using System.Diagnostics.CodeAnalysis;
using Content.Client._Misfits.Guidebook.Controls;
using Content.Client.UserInterface.ControlExtensions;
using Content.Shared.Chemistry.Reagent;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client.Guidebook.Controls;

/// <summary>Keep a hand-written recipe and its reagent heading together during filtering.</summary>
[UsedImplicitly]
public sealed class GuideChem : GuideTagContainer, ISearchableControl
{
    public override bool TryParseTag(Dictionary<string, string> args, [NotNullWhen(true)] out Control? control)
    {
        control = null;
        if (!args.TryGetValue("Title", out var title))
            return false;

        var color = Color.FromHex(args.GetValueOrDefault("Tint", "#44677F"));
        if (args.TryGetValue("Reagent", out var id) &&
            IoCManager.Resolve<IPrototypeManager>().TryIndex<ReagentPrototype>(id, out var reagent))
            color = reagent.SubstanceColor;

        // Choose the higher-contrast foreground using relative sRGB luminance.
        static float Linear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        var luminance = 0.2126f * Linear(color.R) + 0.7152f * Linear(color.G) + 0.0722f * Linear(color.B);

        HorizontalExpand = true;
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 0;
        Margin = new Thickness(0, 4, 0, 6);
        AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = color.WithAlpha(1f) },
            Children =
            {
                new Label
                {
                    Text = title,
                    HorizontalAlignment = HAlignment.Center,
                    FontColorOverride = luminance > 0.179f ? Color.Black : Color.White,
                    Margin = new Thickness(6, 4)
                }
            }
        });
        var body = new BoxContainer
        {
            HorizontalExpand = true,
            Orientation = LayoutOrientation.Vertical,
            SeparationOverride = 4,
            Margin = new Thickness(12, 9)
        };
        AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#202934") },
            Children = { body }
        });
        ConfigureContentHost(body);
        control = this;
        return true;
    }

    public bool CheckMatchesSearch(string query) => this.ChildrenContainText(query);
    public void SetHiddenState(bool state, string query) => Visible = CheckMatchesSearch(query) == state;
}
