using System.Numerics;
using Robust.Client.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>
/// #Reclamation Project - a small picture made of hard pixels, for the soldering screens. Everything snaps to the
/// pixel grid. Positions are in units, <see cref="Unit"/> pixels each.
/// </summary>
public sealed class HardCanvas : IDisposable
{
    public readonly int Width;
    public readonly int Height;
    public readonly float Unit;

    /// <summary>One pixel, in units.</summary>
    public float Px => 1f / Unit;

    private readonly Color[] _pixels;
    private readonly Image<Rgba32> _image;
    private OwnedTexture? _texture;

    private static readonly Dictionary<string, Color> Cache = new();

    private static readonly Dictionary<char, string> Font = new()
    {
        ['A'] = "25755", ['B'] = "65656", ['C'] = "34443", ['D'] = "65556", ['E'] = "74647", ['F'] = "74644",
        ['G'] = "34553", ['H'] = "55755", ['I'] = "72227", ['N'] = "65555", ['O'] = "25552", ['P'] = "65644", ['S'] = "34216",
    };

    public HardCanvas(int width, int height, float unit)
    {
        Width = width;
        Height = height;
        Unit = unit;
        _pixels = new Color[width * height];
        _image = new Image<Rgba32>(width, height);
    }

    public static Color Hex(string hex)
    {
        if (!Cache.TryGetValue(hex, out var color))
            Cache[hex] = color = Color.FromHex(hex);
        return color;
    }

    public static int Round(float value) => (int) MathF.Floor(value + 0.5f);

    public void CopyFrom(HardCanvas other) => other._pixels.CopyTo(_pixels, 0);

    /// <summary>A rectangle in whole pixels.</summary>
    public void Pixels(int x, int y, int w, int h, Color c)
    {
        var x1 = Math.Min(Width, x + w);
        var y1 = Math.Min(Height, y + h);
        for (var py = Math.Max(0, y); py < y1; py++)
        for (var px = Math.Max(0, x); px < x1; px++)
        {
            ref var p = ref _pixels[py * Width + px];
            p = c.A >= 1f ? c : new Color(p.R + (c.R - p.R) * c.A, p.G + (c.G - p.G) * c.A, p.B + (c.B - p.B) * c.A);
        }
    }

    public void Rect(float x, float y, float w, float h, Color c) =>
        Pixels(Round(x * Unit), Round(y * Unit), Math.Max(1, Round(w * Unit)), Math.Max(1, Round(h * Unit)), c);

    public void Rect(float x, float y, float w, float h, string c) => Rect(x, y, w, h, Hex(c));

    public void Dot(float x, float y, string c, int size = 1) => Dot(x, y, Hex(c), size);

    public void Dot(float x, float y, Color c, int size = 1) => Pixels(Round(x * Unit), Round(y * Unit), size, size, c);

    public void Disc(float x, float y, float r, string c) => Disc(x, y, r, Hex(c));

    public void Disc(float x, float y, float r, Color c)
    {
        var (radius, a, b) = (Math.Max(1, Round(r * Unit)), Round(x * Unit), Round(y * Unit));
        for (var dy = -radius; dy <= radius; dy++)
        {
            var dx = Half(radius + 0.42f, dy);
            Pixels(a - dx, b + dy, 2 * dx + 1, 1, c);
        }
    }

    public void Ring(float x, float y, float r, string c)
    {
        var color = Hex(c);
        var (radius, a, b) = (Math.Max(1, Round(r * Unit)), Round(x * Unit), Round(y * Unit));
        for (var dy = -radius; dy <= radius; dy++)
        {
            var dx = Half(radius + 0.42f, dy);
            var inner = Half(radius - 0.58f, dy);
            if (Math.Abs(dy) > radius - 1 || inner == 0)
            {
                Pixels(a - dx, b + dy, 2 * dx + 1, 1, color);
                continue;
            }

            Pixels(a - dx, b + dy, dx - inner + 1, 1, color);
            Pixels(a + inner, b + dy, dx - inner + 1, 1, color);
        }
    }

    private static int Half(float r, int dy) => (int) MathF.Sqrt(MathF.Max(0f, r * r - dy * dy));

    /// <summary>Part of a circle's outline, starting at the top.</summary>
    public void Arc(float x, float y, float r, float share, Color c)
    {
        var (radius, a, b) = (Math.Max(2, Round(r * Unit)), Round(x * Unit), Round(y * Unit));
        var steps = Math.Max(8, radius * 7);
        for (var i = 0; i <= steps * Math.Clamp(share, 0f, 1f); i++)
        {
            var (sin, cos) = MathF.SinCos(-MathF.PI / 2f + i / (float) steps * MathF.Tau);
            Pixels(a + Round(cos * radius), b + Round(sin * radius), 1, 1, c);
        }
    }

    public void Line(Vector2 from, Vector2 to, string c, int width = 1)
    {
        var color = Hex(c);
        var (a, b, x, y) = (Round(from.X * Unit), Round(from.Y * Unit), Round(to.X * Unit), Round(to.Y * Unit));
        var steps = Math.Max(1, Math.Max(Math.Abs(x - a), Math.Abs(y - b)));
        var half = (width - 1) >> 1;
        for (var i = 0; i <= steps; i++)
        {
            Pixels(Round(a + (x - a) * i / (float) steps) - half, Round(b + (y - b) * i / (float) steps) - half, width, width, color);
        }
    }

    /// <summary>A filled box with a light and a dark edge, and maybe an outline.</summary>
    public void Box(float x, float y, float w, float h, string fill, string? light, string? dark, string? outline)
    {
        if (outline != null)
            Rect(x - Px, y - Px, w + 2 * Px, h + 2 * Px, outline);
        Rect(x, y, w, h, fill);
        if (light != null)
        {
            Rect(x, y, w, Px, light);
            Rect(x, y, Px, h, light);
        }

        if (dark == null)
            return;
        Rect(x, y + h - Px, w, Px, dark);
        Rect(x + w - Px, y, Px, h, dark);
    }

    /// <summary>Tiny capital letters, centred, standing on y.</summary>
    public void Text(string text, float x, float y, string c, int size)
    {
        var color = Hex(c);
        var left = Round(x * Unit) - Round((text.Length * 4 - 1) * size / 2f);
        var top = Round(y * Unit) - 5 * size;
        for (var i = 0; i < text.Length; i++)
        {
            if (!Font.TryGetValue(text[i], out var rows))
                continue;
            for (var row = 0; row < 5; row++)
            for (var col = 0; col < 3; col++)
            {
                if (((rows[row] - '0') >> (2 - col) & 1) != 0)
                    Pixels(left + (i * 4 + col) * size, top + row * size, size, size, color);
            }
        }
    }

    /// <summary>Flattens the brightness into 13 steps and sends it to the screen.</summary>
    public Texture Upload(IClyde clyde)
    {
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var p = _pixels[y * Width + x];
            var light = Math.Max(p.R, Math.Max(p.G, p.B)) * 255f;
            var scale = light < 0.5f ? 1f : Math.Max(1f, Round(light / 20f)) * 20f / light;
            _image[x, y] = new Rgba32(Step(p.R), Step(p.G), Step(p.B), 255);

            byte Step(float v) => (byte) Math.Clamp(v * 255f * scale, 0f, 255f);
        }

        _texture ??= clyde.CreateBlankTexture<Rgba32>(new Vector2i(Width, Height), "energy-workbench");
        _texture.SetSubImage(Vector2i.Zero, _image);
        return _texture;
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _texture = null;
    }
}
