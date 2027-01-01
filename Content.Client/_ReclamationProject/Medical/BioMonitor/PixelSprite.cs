// #Reclamation Project - real game sprites inside the self-treat minigames.
using System.IO;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._ReclamationProject.Medical.BioMonitor;

/// <summary>A small picture as plain colours, so <see cref="PixelCanvas"/> can draw it pixel by pixel.</summary>
public sealed class PixelSprite
{
    private const string Folder = "/Textures/_ReclamationProject/Interface/MedicalMinigames/";
    private static readonly Dictionary<string, PixelSprite> Cache = new();

    public readonly int W, H;
    private readonly Color[] _pixels;

    private PixelSprite(int w, int h, Color[] pixels)
    {
        W = w;
        H = h;
        _pixels = pixels;
    }

    public Color this[int x, int y] => _pixels[y * W + x];

    public static PixelSprite Get(string name)
    {
        if (Cache.TryGetValue(name, out var sprite))
            return sprite;

        var res = IoCManager.Resolve<IResourceManager>();
        using var stream = res.ContentFileRead(new ResPath($"{Folder}{name}.png"));
        using var image = Image.Load<Rgba32>(stream);
        return Cache[name] = new PixelSprite(image.Width, image.Height, ReadPixels(image));
    }

    /// <summary>
    /// Client code may save an image but not read its pixels directly, so save it as a TGA in memory (a tiny format:
    /// 18 bytes of header, then blue-green-red, packed as runs of equal pixels) and read that.
    /// It has no transparency, so see-through pixels in these PNGs must be stored as pure magenta (255, 0, 255).
    /// </summary>
    private static Color[] ReadPixels(Image<Rgba32> image)
    {
        using var memory = new MemoryStream();
        image.SaveAsTga(memory);
        var data = memory.ToArray();
        var packed = data[2] == 10;
        if (!packed && data[2] != 2 || data[16] != 24)
            throw new InvalidDataException("Unexpected TGA layout");

        var w = image.Width;
        var h = image.Height;
        var topDown = (data[17] & 0x20) != 0;
        var pixels = new Color[w * h];
        var at = 18 + data[0];
        var i = 0;
        while (i < pixels.Length)
        {
            var count = packed ? (data[at] & 0x7f) + 1 : pixels.Length;
            var run = packed && (data[at] & 0x80) != 0;
            if (packed)
                at++;
            for (var n = 0; n < count && i < pixels.Length; n++, i++)
            {
                var y = i / w;
                var (b, g, r) = (data[at], data[at + 1], data[at + 2]);
                if (r != 255 || g != 0 || b != 255)
                    pixels[(topDown ? y : h - 1 - y) * w + i % w] = new Color(r, g, b);
                if (!run)
                    at += 3;
            }

            if (run)
                at += 3;
        }

        return pixels;
    }
}
