using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.Helpers;

public static class LutPreviewRenderer
{
    private static readonly float[] s_linear = CreateLinearTable();

    private static float[] CreateLinearTable()
    {
        var result = new float[256];
        for (var i = 0; i < result.Length; i++)
        {
            var c = i / 255f;
            result[i] = c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
        }
        return result;
    }

    private static int Encode(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return (int)MathF.Round(255 * (c <= .0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - .055f));
    }

    private static float Log(float x) => (MathF.Log10(Math.Clamp(x, .001f, 100f)) + 3) / 5;
    private static int Pack(Vector3 c) => (Encode(c.X) << 16) | (Encode(c.Y) << 8) | Encode(c.Z);

    // Bgr32 pixels. Exposure is common to both sides. Blend in linear RGB before clipping to SDR.
    public static (int[] Before, int[] After) Render(int[] pixels, ColorLut3D lut, float ev, float strength,
        bool log, CancellationToken token)
    {
        var before = new int[pixels.Length];
        var after = new int[pixels.Length];
        var gain = MathF.Pow(2, ev);
        Parallel.For(0, (pixels.Length + 4095) / 4096, new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Math.Min(8, Math.Max(1, Environment.ProcessorCount - 1))
        }, block =>
        {
            var end = Math.Min(pixels.Length, (block + 1) * 4096);
            for (var i = block * 4096; i < end; i++)
            {
                var p = pixels[i];
                var c = new Vector3(s_linear[(p >> 16) & 255], s_linear[(p >> 8) & 255], s_linear[p & 255]) * gain;
                before[i] = Pack(c);
                var input = log ? new Vector3(Log(c.X), Log(c.Y), Log(c.Z)) : c;
                after[i] = Pack(Vector3.Lerp(c, lut.Sample(input), strength));
            }
        });
        return (before, after);
    }

    public static int[] Chart(int width, int height, bool ramp)
    {
        int[] hues = [0xff3030, 0xff9426, 0xffe534, 0x91ed34, 0x1ee67c, 0x22e1e6,
            0x219aff, 0x4840ff, 0xb347ff, 0xff43ab, 0xf6b997, 0x96664c];
        var pixels = new int[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var gray = x * 255 / (width - 1);
                var row = y * 8 / height;
                var hue = hues[x * hues.Length / width];
                int Shade(int channel) => (channel & 255) * (7 - row) / 7;
                pixels[y * width + x] = ramp || row == 7 ? gray * 0x010101 :
                    (Shade(hue >> 16) << 16) | (Shade(hue >> 8) << 8) | Shade(hue);
            }
        }
        return pixels;
    }
}
