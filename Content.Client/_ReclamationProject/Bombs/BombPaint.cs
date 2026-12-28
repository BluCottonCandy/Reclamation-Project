using System.Numerics;

namespace Content.Client._ReclamationProject.Bombs;

public enum BombFont : byte
{
    Small,
    Normal,
    Big,
}

/// <summary>
/// #Reclamation Project - pixel art for the bomb's insides (user, 2026-12-28: it has to look like the rest of the game).
/// Everything sits on one grid of 128 x 60 pixels, as big as a sprite's, so the game's own sprites fit right in.
/// Only text goes by the finer 640 x 300.
/// </summary>
public abstract class BombPaint
{
    public abstract void Px(int x, int y, int w, int h, Color color);
    public abstract void Sprite(string id, int x, int y, Color? modulate = null);
    /// <summary>Around x, or starting at it. Always around y.</summary>
    public abstract void Text(string text, float x, float y, Color color, BombFont font = BombFont.Normal, bool left = false);
    public abstract float Width(string text, BombFont font);

    /// <summary>A raised metal plate: dark rim, lit from the top left.</summary>
    public void Box(int x, int y, int w, int h, Color color, Color? light = null, Color? dark = null)
    {
        Px(x, y, w, h, BombColors.Rim);
        Px(x + 1, y + 1, w - 2, h - 2, color);
        Px(x + 1, y + 1, w - 2, 1, light ?? BombColors.Shade(color, 0.3f));
        Px(x + 1, y + 1, 1, h - 2, light ?? BombColors.Shade(color, 0.3f));
        Px(x + 1, y + h - 2, w - 2, 1, dark ?? BombColors.Shade(color, -0.4f));
        Px(x + w - 2, y + 1, 1, h - 2, dark ?? BombColors.Shade(color, -0.4f));
    }

    /// <summary>The other way round: a hole in the metal.</summary>
    public void Hole(int x, int y, int w, int h, Color color)
        => Box(x, y, w, h, color, BombColors.Shade(color, -0.5f), BombColors.Shade(color, 0.25f));

    public void Disc(int x, int y, int radius, Color color)
    {
        for (var row = -radius; row <= radius; row++)
        {
            var half = (int) MathF.Sqrt((radius + 0.4f) * (radius + 0.4f) - row * row);
            Px(x - half, y + row, half * 2 + 1, 1, color);
        }
    }

    public void Screw(int x, int y)
    {
        Px(x, y, 2, 2, BombColors.Shine);
        Px(x + 1, y + 1, 1, 1, BombColors.CaseDark);
    }

    /// <summary>A length of wire, from and to as parts of the whole.</summary>
    public void Wire(Vector2 a, Vector2 b, Color color, float from = 0f, float to = 1f)
    {
        var steps = Math.Max(1, (int) MathF.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))));
        var flat = Math.Abs(b.X - a.X) > Math.Abs(b.Y - a.Y);
        for (var layer = 0; layer < 2; layer++)
        {
            for (var i = (int) (steps * from); i <= (int) (steps * to); i++)
            {
                var at = Vector2.Lerp(a, b, i / (float) steps);
                var (x, y) = ((int) MathF.Round(at.X), (int) MathF.Round(at.Y));
                if (layer == 0)
                    Px(flat ? x : x - 1, flat ? y - 1 : y, flat ? 1 : 3, flat ? 3 : 1, BombColors.Shade(color, -0.6f));
                else
                    Px(x, y, 1, 1, color);
            }
        }
    }

    /// <summary>Yellow and black stripes.</summary>
    public void Hazard(int x, int y, int w, int h)
    {
        Px(x, y, w, h, BombColors.Amber);
        for (var row = 0; row < h; row++)
        {
            for (var start = -row - 6; start < w; start += 6)
            {
                var from = Math.Max(0, start);
                var to = Math.Min(w, start + 3);
                if (to > from)
                    Px(x + from, y + row, to - from, 1, BombColors.Rim);
            }
        }
    }

    /// <summary>The bomb's green screen in its bezel.</summary>
    public void Screen(int x, int y, int w, int h)
    {
        Box(x, y, w, h, BombColors.Case);
        Px(x + 2, y + 2, w - 4, h - 4, BombColors.Screen);
        for (var row = y + 3; row < y + h - 2; row += 2)
            Px(x + 2, row, w - 4, 1, BombColors.ScreenLine);
        Px(x + 2, y + 2, w - 4, 1, BombColors.Rim);
    }

    /// <summary>The bomb's outer case, open on a dark floor of riveted plates.</summary>
    public void Case(int x, int y, int w, int h, int top, int bottom)
    {
        Box(x, y, w, h, BombColors.Case, BombColors.CaseLight, BombColors.CaseDark);
        Px(x + 3, y + top, w - 6, h - top - bottom, BombColors.Floor);
        for (var row = y + top + 1; row < y + h - bottom; row += 6)
        {
            for (var column = x + 4; column < x + w - 3; column += 6)
            {
                Px(column, row, Math.Min(5, x + w - 3 - column), Math.Min(5, y + h - bottom - row), BombColors.FloorPlate);
                Px(column, row, 1, 1, BombColors.FloorRivet);
            }
        }

        Px(x + 3, y + top, w - 6, 1, BombColors.Rim);
        Px(x + 3, y + top, 1, h - top - bottom, BombColors.Rim);
        Screw(x + 1, y + 1);
        Screw(x + w - 3, y + 1);
        Screw(x + 1, y + h - 3);
        Screw(x + w - 3, y + h - 3);
    }
}

public static class BombColors
{
    public static readonly Color Rim = Color.FromHex("#101214");
    public static readonly Color Case = Color.FromHex("#565c60");
    public static readonly Color CaseLight = Color.FromHex("#868d92");
    public static readonly Color CaseDark = Color.FromHex("#33383b");
    public static readonly Color Floor = Color.FromHex("#22262a");
    public static readonly Color FloorPlate = Color.FromHex("#2a2f33");
    public static readonly Color FloorRivet = Color.FromHex("#3d444a");
    public static readonly Color Shine = Color.FromHex("#c3c8cb");
    public static readonly Color Steel = Color.FromHex("#9ba1a5");
    public static readonly Color Copper = Color.FromHex("#c9813f");
    public static readonly Color Green = Color.FromHex("#5be04a");
    public static readonly Color DarkGreen = Color.FromHex("#256b1e");
    public static readonly Color Amber = Color.FromHex("#efc027");
    public static readonly Color DarkAmber = Color.FromHex("#8a6c08");
    public static readonly Color Red = Color.FromHex("#e8453a");
    public static readonly Color DarkRed = Color.FromHex("#701a17");
    public static readonly Color Screen = Color.FromHex("#0c2411");
    public static readonly Color ScreenLine = Color.FromHex("#123319");
    public static readonly Color ScreenText = Color.FromHex("#6fe07a");
    public static readonly Color Paper = Color.FromHex("#e8dfc4");
    public static readonly Color PaperLight = Color.FromHex("#fffbe9");
    public static readonly Color PaperDark = Color.FromHex("#b3a780");
    public static readonly Color Ink = Color.FromHex("#2a2410");
    public static readonly Color InkRed = Color.FromHex("#7b1c16");
    public static readonly Color Shadow = Color.Black.WithAlpha(0.45f);

    /// <summary>Lighter above zero, darker below.</summary>
    public static Color Shade(Color color, float amount)
        => Color.InterpolateBetween(color, (amount > 0f ? Color.White : Color.Black).WithAlpha(color.A), Math.Abs(amount));
}
