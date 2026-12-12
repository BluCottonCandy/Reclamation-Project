using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ReclamationProject.ScribeResearch;

/// <summary>Two nine-sliced rounded masks give each surface an inset face and a raised lower edge.</summary>
internal sealed class ScribeBubbleStyle : StyleBox
{
    private readonly float _radius;
    private readonly StyleBoxTexture _edge;
    private readonly StyleBoxTexture _face;

    public ScribeBubbleStyle(Texture mask, string face, string edge, float radius, float padX, float padY)
    {
        _radius = radius;
        _edge = Mask(mask, edge);
        _face = Mask(mask, face);
        ContentMarginLeftOverride = ContentMarginRightOverride = padX;
        ContentMarginTopOverride = ContentMarginBottomOverride = padY;
    }

    private static StyleBoxTexture Mask(Texture texture, string color)
    {
        var box = new StyleBoxTexture { Texture = texture, Modulate = Color.FromHex(color) };
        box.SetPatchMargin(Margin.All, 5);
        return box;
    }

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
    {
        if (box.Width <= 0 || box.Height <= 0 || uiScale <= 0)
            return;

        DrawMask(_edge, box, _radius);
        if (box.Width > 2 * uiScale && box.Height > 3 * uiScale)
            DrawMask(_face, box + (uiScale, uiScale, -uiScale, -2 * uiScale), _radius - 1);

        void DrawMask(StyleBoxTexture mask, UIBox2 bounds, float radius)
        {
            // Leave a pixel between opposing corners even on narrow panels and fractional UI scales.
            var available = MathF.Min(bounds.Width, bounds.Height) - 1;
            if (available <= 0)
            {
                handle.DrawRect(bounds, mask.Modulate);
                return;
            }
            mask.TextureScale = new Vector2(MathF.Min(radius, available / (2 * uiScale)) / 5f);
            mask.Draw(handle, bounds, uiScale);
        }
    }
}

internal sealed class ScribeBubbleButton : Button
{
    private static readonly Color Rest = Color.FromHex("#EBEEEE");
    private static readonly Color Down = Color.FromHex("#BCC9CB");
    private static readonly Color Inactive = Color.FromHex("#8C979C");

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();
        ModulateSelfOverride = DrawMode switch
        {
            DrawModeEnum.Hover => Color.White,
            DrawModeEnum.Pressed => Down,
            DrawModeEnum.Disabled => Inactive,
            _ => Rest,
        };
    }
}
