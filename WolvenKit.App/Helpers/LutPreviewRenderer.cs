using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.Helpers;

// Numeric values are shared with the compute shader and the preview selectors.
public enum LutInput { SrgbToLinear, SrgbToLog, Direct, SrgbToLogC3, LinearToLogC3 }
public enum LutOutput { Srgb, Direct, Gamma22 }

public enum LutTone { None, Aces, Lottes, Reinhard }

// Per-channel SDR approximations. Lottes uses a unit shoulder and two anchor points.
public readonly record struct LutCurve(LutTone Tone, bool Before, float Contrast, float B, float C)
{
    public static LutCurve Create(LutTone tone, bool before, float contrast = 1.25f,
        float midIn = .5f, float midOut = .5f, float maximum = 100)
    {
        var mid = MathF.Pow(midIn, contrast);
        var peak = MathF.Pow(maximum, contrast);
        var b = (peak - mid / midOut) / (peak - mid);
        return new(tone, before, contrast, b, mid * (1 / midOut - b));
    }

    public float Map(float value)
    {
        var x = Math.Max(0, value);
        switch (Tone)
        {
            case LutTone.Aces:
                // Narkowicz ACES filmic fit
                return Math.Min(1, x * (2.51f * x + .03f) / (x * (2.43f * x + .59f) + .14f));
            case LutTone.Lottes:
                var y = MathF.Pow(x, Contrast);
                return y / Math.Max(1e-20f, B * y + C);
            case LutTone.Reinhard:
                return x / (1 + x);
            default:
                return value;
        }
    }
}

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

    private static float Srgb(float c) =>
        c <= .0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1f / 2.4f) - .055f;

    private static float Log(float x) => (MathF.Log10(Math.Clamp(x, .001f, 100f)) + 3) / 5;

    // ARRI LogC3, SUP 3.x, EI 800, linear scene exposure. No gamut conversion.
    private static float LogC3(float x) => x > .010591f
        ? .247190f * MathF.Log10(5.555556f * x + .052272f) + .385537f
        : 5.367655f * x + .092809f;

    private static int Byte(float x) => (int)MathF.Round(Math.Clamp(x, 0f, 1f) * 255);
    private static int Pack(Vector3 c) => (Byte(c.X) << 16) | (Byte(c.Y) << 8) | Byte(c.Z);

    private static float Blend(float original, float mapped, float strength, LutOutput output)
    {
        // Convert the reference to the selected LUT output domain before blending.
        if (strength == 0) return Srgb(original);
        if (output == LutOutput.Direct) return float.Lerp(Srgb(original), mapped, strength);
        if (output == LutOutput.Gamma22)
        {
            var mixed = float.Lerp(MathF.Pow(Srgb(original), 2.2f), mapped, strength);
            return MathF.Pow(Math.Max(0, mixed), 1f / 2.2f);
        }
        return Srgb(float.Lerp(original, mapped, strength));
    }

    public static (int[] Before, int[] After) Render(int[] pixels, ColorLut3D lut, float ev, float strength,
        bool log, CancellationToken token) => Render(pixels, lut, ev, strength,
            log ? LutInput.SrgbToLog : LutInput.SrgbToLinear, LutOutput.Srgb, token);

    public static (int[] Before, int[] After) Render(int[] pixels, ColorLut3D lut, float ev, float strength,
        LutInput mode, LutOutput output, CancellationToken token, LutCurve curve = default)
    {
        var before = new int[pixels.Length];
        var after = new int[pixels.Length];
        var gain = MathF.Pow(2, ev);
        var reference = new float[256];
        var coordinates = new float[256];
        for (var j = 0; j < 256; j++)
        {
            var raw = j / 255f;
            var c = (mode == LutInput.LinearToLogC3 ? raw : s_linear[j]) * gain;
            reference[j] = c;
            if (curve.Before) c = curve.Map(c);
            coordinates[j] = mode switch
            {
                LutInput.Direct => curve.Before ? curve.Map(raw * gain) : raw * gain,
                LutInput.SrgbToLog => Log(c),
                LutInput.SrgbToLogC3 or LutInput.LinearToLogC3 => LogC3(c),
                LutInput.SrgbToLinear => c,
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
        }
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
                var r = (p >> 16) & 255;
                var g = (p >> 8) & 255;
                var b = p & 255;
                var mapped = lut.Sample(new Vector3(coordinates[r], coordinates[g], coordinates[b]));
                if (!curve.Before && curve.Tone != LutTone.None)
                {
                    mapped = new Vector3(curve.Map(mapped.X), curve.Map(mapped.Y), curve.Map(mapped.Z));
                }
                before[i] = Pack(new Vector3(Srgb(reference[r]), Srgb(reference[g]), Srgb(reference[b])));
                after[i] = Pack(new Vector3(Blend(reference[r], mapped.X, strength, output),
                    Blend(reference[g], mapped.Y, strength, output), Blend(reference[b], mapped.Z, strength, output)));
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
