using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ReclamationProject.ScribeResearch;

/// <summary>Two nine-sliced rounded masks give each surface an inset face and a raised lower edge.</summary>
internal sealed class ScribeBubbleStyle : StyleBox
{
    private readonly StyleBoxTexture _edge;
    private readonly StyleBoxTexture _face;

    public ScribeBubbleStyle(Texture mask, string face, string edge, float radius, float padX, float padY)
    {
        _edge = Mask(mask, edge, radius);
        _face = Mask(mask, face, radius - 1);
        ContentMarginLeftOverride = ContentMarginRightOverride = padX;
        ContentMarginTopOverride = ContentMarginBottomOverride = padY;
    }

    private static StyleBoxTexture Mask(Texture texture, string color, float radius)
    {
        var box = new StyleBoxTexture { Texture = texture, Modulate = Color.FromHex(color), TextureScale = new Vector2(radius / 5f) };
        box.SetPatchMargin(Margin.All, 5);
        return box;
    }

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
    {
        _edge.Draw(handle, box, uiScale);
        if (box.Width > 2 * uiScale && box.Height > 3 * uiScale)
            _face.Draw(handle, box + (uiScale, uiScale, -uiScale, -2 * uiScale), uiScale);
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
