// #Reclamation Project - tiny software canvas for the self-treat minigames.
// Same trick as the approved mock-up: shapes are drawn at scene size (404 x 176), averaged down to
// one pixel per 3x3 block, colours flattened into bands, then shown scaled up with hard pixels.
using System.Numerics;
using Robust.Client.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

public sealed class PixelCanvas : IDisposable
{
    public const int F = 3;
    public readonly float SceneW, SceneH;
    public readonly int W, H;

    private readonly float[] _r, _g, _b, _a;
    private readonly Image<Rgba32> _image;
    private OwnedTexture? _texture;

    /// <summary>Extra see-through for everything drawn (like canvas globalAlpha).</summary>
    public float Alpha = 1f;
    /// <summary>Only draw where this is true (like canvas clip).</summary>
    public Func<float, float, bool>? Clip;

    public PixelCanvas(float sceneW, float sceneH)
    {
        SceneW = sceneW;
        SceneH = sceneH;
        W = (int) MathF.Ceiling(sceneW / F);
        H = (int) MathF.Ceiling(sceneH / F);
        _r = new float[W * H];
        _g = new float[W * H];
        _b = new float[W * H];
        _a = new float[W * H];
        _image = new Image<Rgba32>(W, H);
    }

    public void Clear()
    {
        Array.Clear(_r);
        Array.Clear(_g);
        Array.Clear(_b);
        Array.Clear(_a);
        Alpha = 1f;
        Clip = null;
    }

    #region Core fill

    /// <summary>Fill every scene point inside the shape. Each output pixel averages its 3x3 scene points.</summary>
    public void Fill(float x0, float y0, float x1, float y1, Func<float, float, bool> inside, Func<float, float, Color> color)
    {
        var px0 = Math.Max(0, (int) MathF.Floor(x0 / F));
        var py0 = Math.Max(0, (int) MathF.Floor(y0 / F));
        var px1 = Math.Min(W - 1, (int) MathF.Ceiling(x1 / F));
        var py1 = Math.Min(H - 1, (int) MathF.Ceiling(y1 / F));
        if (Alpha <= 0f)
            return;

        for (var py = py0; py <= py1; py++)
        for (var px = px0; px <= px1; px++)
        {
            float sr = 0, sg = 0, sb = 0, sa = 0;
            for (var sy = 0; sy < F; sy++)
            for (var sx = 0; sx < F; sx++)
            {
                var x = px * F + sx + 0.5f;
                var y = py * F + sy + 0.5f;
                if (!inside(x, y) || Clip != null && !Clip(x, y))
                    continue;
                var c = color(x, y);
                sr += c.R * c.A;
                sg += c.G * c.A;
                sb += c.B * c.A;
                sa += c.A;
            }

            if (sa <= 0f)
                continue;

            var cover = sa / (F * F) * Alpha;
            var i = py * W + px;
            // Source over.
            var r = sr / sa;
            var g = sg / sa;
            var b = sb / sa;
            var outA = cover + _a[i] * (1f - cover);
            if (outA <= 0f)
                continue;
            _r[i] = (r * cover + _r[i] * _a[i] * (1f - cover)) / outA;
            _g[i] = (g * cover + _g[i] * _a[i] * (1f - cover)) / outA;
            _b[i] = (b * cover + _b[i] * _a[i] * (1f - cover)) / outA;
            _a[i] = outA;
        }
    }

    public void Fill(float x0, float y0, float x1, float y1, Func<float, float, bool> inside, Color color) =>
        Fill(x0, y0, x1, y1, inside, (_, _) => color);

    /// <summary>Set one low-res pixel directly (used for the hand sprite).</summary>
    public void Pixel(int px, int py, Color c)
    {
        if (px < 0 || py < 0 || px >= W || py >= H)
            return;
        var i = py * W + px;
        var a = c.A * Alpha;
        var outA = a + _a[i] * (1f - a);
        if (outA <= 0f)
            return;
        _r[i] = (c.R * a + _r[i] * _a[i] * (1f - a)) / outA;
        _g[i] = (c.G * a + _g[i] * _a[i] * (1f - a)) / outA;
        _b[i] = (c.B * a + _b[i] * _a[i] * (1f - a)) / outA;
        _a[i] = outA;
    }

    /// <summary>
    /// Draw a picture with its top left corner at (x, y), one sprite pixel = scale scene units. Can use only part of
    /// the picture (sx, sy, sw, sh) and multiply its colours by a tint.
    /// </summary>
    public void Sprite(PixelSprite sprite, float x, float y, float scale, bool flipX = false, bool flipY = false,
        int sx = 0, int sy = 0, int sw = int.MaxValue, int sh = int.MaxValue, Color? tint = null)
    {
        var px0 = Math.Max(0, (int) MathF.Floor(x / F));
        var py0 = Math.Max(0, (int) MathF.Floor(y / F));
        var px1 = Math.Min(W - 1, (int) MathF.Ceiling((x + sprite.W * scale) / F));
        var py1 = Math.Min(H - 1, (int) MathF.Ceiling((y + sprite.H * scale) / F));
        for (var py = py0; py <= py1; py++)
        for (var px = px0; px <= px1; px++)
        {
            var cx = px * F + F / 2f;
            var cy = py * F + F / 2f;
            var u = (int) MathF.Floor((cx - x) / scale);
            var v = (int) MathF.Floor((cy - y) / scale);
            if (u < 0 || v < 0 || u >= sprite.W || v >= sprite.H)
                continue;
            if (flipX)
                u = sprite.W - 1 - u;
            if (flipY)
                v = sprite.H - 1 - v;
            if (u < sx || v < sy || u - sx >= sw || v - sy >= sh || Clip != null && !Clip(cx, cy))
                continue;
            var c = sprite[u, v];
            if (c.A <= 0f)
                continue;
            if (tint is { } t)
                c = new Color(c.R * t.R, c.G * t.G, c.B * t.B, c.A);
            Pixel(px, py, c);
        }
    }

    /// <summary>Draw another canvas on this one, moved by (offset) and turned around a point.</summary>
    public void Blit(PixelCanvas from, Vector2 offset, Vector2 pivot, float angle)
    {
        var (sin, cos) = MathF.SinCos(-angle);
        for (var py = 0; py < H; py++)
        for (var px = 0; px < W; px++)
        {
            var p = new Vector2(px * F + F / 2f, py * F + F / 2f) - offset - pivot;
            var u = (int) MathF.Floor((p.X * cos - p.Y * sin + pivot.X) / F);
            var v = (int) MathF.Floor((p.X * sin + p.Y * cos + pivot.Y) / F);
            if (u < 0 || v < 0 || u >= from.W || v >= from.H)
                continue;
            var i = v * from.W + u;
            if (from._a[i] > 0f)
                Pixel(px, py, new Color(from._r[i], from._g[i], from._b[i], from._a[i]));
        }
    }

    #endregion

    #region Shapes

    public void Rect(float x, float y, float w, float h, Color c) =>
        Fill(x, y, x + w, y + h, (px, py) => px >= x && px < x + w && py >= y && py < y + h, c);

    public static bool InRoundRect(float px, float py, float x, float y, float w, float h, float r)
    {
        if (px < x || px > x + w || py < y || py > y + h)
            return false;
        r = MathF.Min(r, MathF.Min(w, h) / 2f);
        // Clamp by hand: when the radius is half the height, rounding can make min a hair bigger than max.
        var cx = MathF.Min(MathF.Max(px, x + r), MathF.Max(x + r, x + w - r));
        var cy = MathF.Min(MathF.Max(py, y + r), MathF.Max(y + r, y + h - r));
        var dx = px - cx;
        var dy = py - cy;
        return dx * dx + dy * dy <= r * r;
    }

    public void RoundRect(float x, float y, float w, float h, float r, Func<float, float, Color> c) =>
        Fill(x, y, x + w, y + h, (px, py) => InRoundRect(px, py, x, y, w, h, r), c);

    public void RoundRect(float x, float y, float w, float h, float r, Color c) => RoundRect(x, y, w, h, r, (_, _) => c);

    /// <summary>Outline of a rounded rectangle, width lw.</summary>
    public void RoundRectStroke(float x, float y, float w, float h, float r, float lw, Color c)
    {
        var o = lw / 2f;
        Fill(x - o, y - o, x + w + o, y + h + o,
            (px, py) => InRoundRect(px, py, x - o, y - o, w + lw, h + lw, r + o) && !InRoundRect(px, py, x + o, y + o, w - lw, h - lw, MathF.Max(0f, r - o)), c);
    }

    public static bool InEllipse(float px, float py, float cx, float cy, float rx, float ry, float rot)
    {
        var dx = px - cx;
        var dy = py - cy;
        if (rot != 0f)
        {
            var cs = MathF.Cos(-rot);
            var sn = MathF.Sin(-rot);
            (dx, dy) = (dx * cs - dy * sn, dx * sn + dy * cs);
        }

        if (rx <= 0f || ry <= 0f)
            return false;
        return dx * dx / (rx * rx) + dy * dy / (ry * ry) <= 1f;
    }

    public void Ellipse(float cx, float cy, float rx, float ry, float rot, Func<float, float, Color> c)
    {
        var m = MathF.Max(rx, ry);
        Fill(cx - m, cy - m, cx + m, cy + m, (px, py) => InEllipse(px, py, cx, cy, rx, ry, rot), c);
    }

    public void Ellipse(float cx, float cy, float rx, float ry, float rot, Color c) => Ellipse(cx, cy, rx, ry, rot, (_, _) => c);

    /// <summary>Ring of an ellipse (outline), width lw, optionally only between two angles (radians, 0 = right, clockwise like canvas).</summary>
    public void EllipseArc(float cx, float cy, float rx, float ry, float lw, Color c, float from = 0f, float to = MathF.Tau)
    {
        var m = MathF.Max(rx, ry) + lw;
        var o = lw / 2f;
        Fill(cx - m, cy - m, cx + m, cy + m, (px, py) =>
        {
            if (!InEllipse(px, py, cx, cy, rx + o, ry + o, 0f) || InEllipse(px, py, cx, cy, MathF.Max(0f, rx - o), MathF.Max(0f, ry - o), 0f))
                return false;
            if (to - from >= MathF.Tau)
                return true;
            var a = MathF.Atan2((py - cy) / ry, (px - cx) / rx);
            var rel = ((a - from) % MathF.Tau + MathF.Tau) % MathF.Tau;
            return rel <= to - from;
        }, c);
    }

    public static bool InPoly(float px, float py, IReadOnlyList<Vector2> pts)
    {
        var inside = false;
        for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
        {
            var a = pts[i];
            var b = pts[j];
            if (a.Y > py != b.Y > py && px < (b.X - a.X) * (py - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }

    private static (float, float, float, float) Bounds(IReadOnlyList<Vector2> pts, float pad = 0f)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var p in pts)
        {
            x0 = MathF.Min(x0, p.X);
            y0 = MathF.Min(y0, p.Y);
            x1 = MathF.Max(x1, p.X);
            y1 = MathF.Max(y1, p.Y);
        }

        return (x0 - pad, y0 - pad, x1 + pad, y1 + pad);
    }

    public void Poly(IReadOnlyList<Vector2> pts, Func<float, float, Color> c)
    {
        var (x0, y0, x1, y1) = Bounds(pts);
        Fill(x0, y0, x1, y1, (px, py) => InPoly(px, py, pts), c);
    }

    public void Poly(IReadOnlyList<Vector2> pts, Color c) => Poly(pts, (_, _) => c);

    public static float SegDist(float px, float py, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var len = ab.LengthSquared();
        var t = len <= 0f ? 0f : Math.Clamp(Vector2.Dot(new Vector2(px, py) - a, ab) / len, 0f, 1f);
        return Vector2.Distance(new Vector2(px, py), a + ab * t);
    }

    /// <summary>Outline of a closed polygon. dash = optional pattern test on the point.</summary>
    public void PolyStroke(IReadOnlyList<Vector2> pts, float lw, Color c, Func<float, float, bool>? dash = null)
    {
        var (x0, y0, x1, y1) = Bounds(pts, lw);
        Fill(x0, y0, x1, y1, (px, py) =>
        {
            if (dash != null && !dash(px, py))
                return false;
            for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
            {
                if (SegDist(px, py, pts[j], pts[i]) <= lw / 2f)
                    return true;
            }

            return false;
        }, c);
    }

    public void Line(float ax, float ay, float bx, float by, float lw, Color c, Func<float, float, bool>? dash = null)
    {
        var a = new Vector2(ax, ay);
        var b = new Vector2(bx, by);
        Fill(MathF.Min(ax, bx) - lw, MathF.Min(ay, by) - lw, MathF.Max(ax, bx) + lw, MathF.Max(ay, by) + lw,
            (px, py) => (dash == null || dash(px, py)) && SegDist(px, py, a, b) <= lw / 2f, c);
    }

    /// <summary>Points along a cubic bezier, for curved edges.</summary>
    public static IEnumerable<Vector2> Bezier(Vector2 p0, Vector2 c1, Vector2 c2, Vector2 p1, int steps = 10)
    {
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (float) steps;
            var u = 1f - t;
            yield return u * u * u * p0 + 3f * u * u * t * c1 + 3f * u * t * t * c2 + t * t * t * p1;
        }
    }

    #endregion

    #region Colour helpers

    public static Color Hex(string hex, float alpha = 1f) => Color.FromHex(hex).WithAlpha(alpha);

    public static Color Lerp(Color a, Color b, float t) => new(
        a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    /// <summary>Colour from gradient stops at position t (0..1).</summary>
    public static Color Stops(float t, params (float At, Color Color)[] stops)
    {
        if (t <= stops[0].At)
            return stops[0].Color;
        for (var i = 1; i < stops.Length; i++)
        {
            if (t <= stops[i].At)
            {
                var (a0, c0) = stops[i - 1];
                var (a1, c1) = stops[i];
                return Lerp(c0, c1, (t - a0) / MathF.Max(0.0001f, a1 - a0));
            }
        }

        return stops[^1].Color;
    }

    /// <summary>Vertical gradient between y0 and y1.</summary>
    public static Func<float, float, Color> VGrad(float y0, float y1, params (float, Color)[] stops) =>
        (_, y) => Stops((y - y0) / MathF.Max(0.0001f, y1 - y0), stops);

    /// <summary>Horizontal gradient between x0 and x1.</summary>
    public static Func<float, float, Color> HGrad(float x0, float x1, params (float, Color)[] stops) =>
        (x, _) => Stops((x - x0) / MathF.Max(0.0001f, x1 - x0), stops);

    /// <summary>Radial gradient from r0 to r1 around (cx, cy).</summary>
    public static Func<float, float, Color> RGrad(float cx, float cy, float r0, float r1, params (float, Color)[] stops) =>
        (x, y) => Stops((MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r0) / MathF.Max(0.0001f, r1 - r0), stops);

    #endregion

    /// <summary>Flatten the colours (like the mock-up) and upload to the GPU.</summary>
    public Texture Upload(IClyde clyde)
    {
        Flatten();
        _texture ??= clyde.CreateBlankTexture<Rgba32>(new Vector2i(W, H), "self-treat-scene");
        _texture.SetSubImage(Vector2i.Zero, _image);
        return _texture;
    }

    /// <summary>The finished low-res picture: see-through below 90/255, colours in bands of 14.</summary>
    public Image<Rgba32> Flatten()
    {
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var i = y * W + x;
            if (_a[i] < 90f / 255f)
            {
                _image[x, y] = new Rgba32(0, 0, 0, 0);
                continue;
            }

            static byte Band(float v) => (byte) Math.Min(255, (int) MathF.Round(v * 255f / 14f) * 14);
            _image[x, y] = new Rgba32(Band(_r[i]), Band(_g[i]), Band(_b[i]), 255);
        }

        return _image;
    }

    /// <summary>Frees the GPU texture. Safe to keep using afterwards: it is made again on the next upload.</summary>
    public void Dispose()
    {
        _texture?.Dispose();
        _texture = null;
    }
}
