using System;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.Helpers;

public enum CubeRange { Normalized, Raw, Clamp, Reinhard, Hide, Logarithmic, PerChannel }

public readonly record struct CubeBounds(Vector3 Min, Vector3 Max, int Outside)
{
    public int NearBoundary { get; init; }

    public static CubeBounds Measure(ColorLut3D lut)
    {
        var min = lut.Samples[0];
        var max = min;
        var outside = 0;
        var near = 0;
        foreach (var v in lut.Samples)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
            if (LutCubeRenderer.Outside(v)) outside++;
            else if (Vector3.Clamp(v, Vector3.Zero, Vector3.One) != v) near++;
        }
        return new(min, max, outside) { NearBoundary = near };
    }

    public float Low => Math.Min(0, Math.Min(Min.X, Math.Min(Min.Y, Min.Z)));
    public float High => Math.Max(1, Math.Max(Max.X, Math.Max(Max.Y, Max.Z)));
}

/// <summary>RGB scatter plot. Each dot represents an actual lattice entry.</summary>
public sealed class LutCubeRenderer
{
    public readonly record struct Node(Vector3 Input, Vector3 Output);
    private readonly Node[] _nodes;
    private readonly float[] _depth;
    private readonly int[] _hits;
    public int[] Pixels { get; }
    public int Side { get; }
    public int Plotted { get; private set; }
    public int Count => _nodes.Length;

    public const float Tolerance = 1e-5f;
    public const int MaxGrid = 64;
    private readonly Dictionary<Vector3, int> _counts = new();
    private readonly int[] _heat;
    private readonly int _digits;
    public int Unique => _counts.Count;
    public (int Red, int Green, int Blue) ChannelLevels { get; }

    public sealed record PaletteReport(KeyValuePair<Vector3, int>[] Colors, int Red, int Green, int Blue,
        int Edges, int Flat, int Jumps)
    {
        public bool Limited => Colors.Length <= 256;
        public bool Stepped => Edges > 0 && Flat >= Edges * .5 && Jumps > 0;
    }

    private readonly ColorLut3D _source;
    private readonly int _grid;

    // Grouping changes the palette, but never the raw edge diagnostics.
    public PaletteReport AnalyzePalette()
    {
        var colors = _counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.X)
            .ThenBy(pair => pair.Key.Y).ThenBy(pair => pair.Key.Z).ToArray();
        var full = _source.Size <= MaxGrid;
        var n = full ? _source.Size : _grid;
        Vector3 At(int i) => full ? _source.Samples[i] : _nodes[i].Output;
        var edges = 0;
        var flat = 0;
        var jumps = 0;

        static float Max(Vector3 v) => Math.Max(v.X, Math.Max(v.Y, v.Z));
        void Compare(Vector3 a, Vector3 b)
        {
            // Ignore plateaus pinned entirely to the black or white clipping boundary.
            if ((Max(Vector3.Max(a, b)) <= Tolerance) ||
                (-Max(-Vector3.Min(a, b)) >= 1 - Tolerance)) return;
            edges++;
            var delta = Max(Vector3.Abs(a - b));
            if (delta <= Tolerance) flat++;
            if (delta >= .05f) jumps++;
        }

        for (var i = 0; i < Analyzed; i++)
        {
            var v = At(i);
            if (i % n != 0) Compare(v, At(i - 1));
            if (i / n % n != 0) Compare(v, At(i - n));
            if (i >= n * n) Compare(v, At(i - n * n));
        }

        return new(colors, ChannelLevels.Red, ChannelLevels.Green, ChannelLevels.Blue, edges, flat, jumps);
    }

    public int Analyzed { get; }
    public int Peak { get; }
    public int Matches(Vector3 output) => _counts.GetValueOrDefault(Key(output));

    private Vector3 Key(Vector3 v) => _digits < 0 ? v :
        new(MathF.Round(v.X, _digits), MathF.Round(v.Y, _digits), MathF.Round(v.Z, _digits));

    public LutCubeRenderer(ColorLut3D lut, int density, int side, int digits = -1)
    {
        Side = Math.Clamp(side, 1, 1200);
        Pixels = new int[Side * Side];
        _hits = new int[Pixels.Length];
        _depth = new float[Pixels.Length];
        var n = Math.Clamp(density, 2, Math.Min(MaxGrid, lut.Size));
        _source = lut;
        _grid = n;
        _nodes = new Node[n * n * n];
        var last = lut.Size - 1;
        int Index(int i) => (int)Math.Round(i * (double)last / (n - 1));
        var k = 0;
        for (var b = 0; b < n; b++)
        for (var g = 0; g < n; g++)
        for (var r = 0; r < n; r++)
        {
            var x = Index(r);
            var y = Index(g);
            var z = Index(b);
            _nodes[k++] = new Node(new Vector3(x, y, z) / last,
                lut.Samples[x + lut.Size * (y + lut.Size * z)]);
        }

        // Bound memory for exceptionally large volumes. The UI labels sampled statistics.
        _digits = Math.Clamp(digits, -1, 6);
        Analyzed = lut.Size <= MaxGrid ? lut.Samples.Length : Count;
        for (var i = 0; i < Analyzed; i++)
        {
            var key = Key(lut.Size <= MaxGrid ? lut.Samples[i] : _nodes[i].Output);
            var count = _counts.GetValueOrDefault(key) + 1;
            _counts[key] = count;
            Peak = Math.Max(Peak, count);
        }
        var levels = new HashSet<float>();
        int CountLevels(int channel)
        {
            levels.Clear();
            foreach (var rgb in _counts.Keys) levels.Add(rgb[channel]);
            return levels.Count;
        }
        ChannelLevels = (CountLevels(0), CountLevels(1), CountLevels(2));
        _heat = new int[Count];
        var scale = Math.Log(Math.Max(2, Peak));
        for (var i = 0; i < Count; i++)
        {
            var t = (int)(255 * Math.Log(Matches(_nodes[i].Output)) / scale);
            _heat[i] = unchecked((int)0xff000000) | (t << 16) | ((96 + t / 2) << 8) | (255 - t);
        }
    }

    public Node? Pick(int x, int y) =>
        (uint)x < Side && (uint)y < Side && _hits[y * Side + x] > 0
            ? _nodes[_hits[y * Side + x] - 1] : null;

    // Fit a sphere around the bounds, including the unit frame. Zero FOV selects orthographic.
    public static Matrix4x4 Camera(Vector3 low, Vector3 high, float yaw, float pitch,
        float fov, float zoom, Vector2 pan, int side)
    {
        var radius = (high - low).Length() * .5f;
        var halfAngle = Math.Clamp(fov, 0, 90) * MathF.PI / 360;
        var scale = side * .45f * zoom * MathF.Cos(halfAngle) / radius;
        var lens = Matrix4x4.CreateScale(scale, -scale, 1);
        // W = 1 - z / distance. The camera stays outside the sphere at every zoom.
        lens.M34 = -MathF.Sin(halfAngle) / radius;
        return Matrix4x4.CreateTranslation(-(high + low) / 2)
            * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateRotationX(pitch)
            * lens * Matrix4x4.CreateTranslation(side * .5f + pan.X, side * .5f + pan.Y, 0);
    }

    public static Vector3 Project(Vector3 position, Matrix4x4 projection, out float sizeFactor)
    {
        var p = Vector4.Transform(new Vector4(position, 1), projection);
        sizeFactor = 1 / p.W;
        // Keep camera-space Z for the depth test.
        return new Vector3(p.X * sizeFactor, p.Y * sizeFactor, p.Z);
    }

    public static int[,] Histogram(ColorLut3D lut, CubeBounds bounds, int bins)
    {
        var counts = new int[3, bins];
        var scale = bins / ((double)bounds.High - bounds.Low);
        foreach (var rgb in lut.Samples)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var bin = (int)(((double)rgb[channel] - bounds.Low) * scale);
                counts[channel, Math.Clamp(bin, 0, bins - 1)]++;
            }
        }
        return counts;
    }

    public static bool Outside(Vector3 rgb) => OutsideUnit(rgb.X) || OutsideUnit(rgb.Y) || OutsideUnit(rgb.Z);
    private static bool OutsideUnit(float x) => x < -Tolerance || x > 1 + Tolerance;

    public static Vector3 Map(Vector3 rgb, CubeRange range, CubeBounds bounds)
    {
        static float Log(float x) => MathF.CopySign(MathF.Log(1 + MathF.Abs(x)), x);
        static float Normalize(float x, float low, float high) =>
            high > low ? (x - low) / (high - low) : Math.Clamp(x, 0, 1);

        switch (range)
        {
            case CubeRange.Normalized:
                return (rgb - new Vector3(bounds.Low)) / (bounds.High - bounds.Low);
            case CubeRange.Logarithmic:
                var low = Log(bounds.Low);
                return (new Vector3(Log(rgb.X), Log(rgb.Y), Log(rgb.Z)) - new Vector3(low)) / (Log(bounds.High) - low);
            case CubeRange.PerChannel:
                return new Vector3(Normalize(rgb.X, bounds.Min.X, bounds.Max.X),
                    Normalize(rgb.Y, bounds.Min.Y, bounds.Max.Y), Normalize(rgb.Z, bounds.Min.Z, bounds.Max.Z));
            case CubeRange.Clamp:
                return Vector3.Clamp(rgb, Vector3.Zero, Vector3.One);
            case CubeRange.Reinhard:
                rgb = Vector3.Max(rgb, Vector3.Zero);
                return rgb / (Vector3.One + rgb);
            default:
                return rgb;
        }
    }

    public static int ChannelColor(Vector3 raw)
    {
        var mask = (OutsideUnit(raw.X) ? 0xff0000 : 0) |
                   (OutsideUnit(raw.Y) ? 0x00ff00 : 0) |
                   (OutsideUnit(raw.Z) ? 0x0000ff : 0);
        return unchecked((int)0xff000000) | (mask == 0 ? 0x434952 : mask | 0x303030);
    }

    public static Vector3 SampleNeutral(ColorLut3D lut, float input) =>
        lut.Sample(new Vector3(Math.Clamp(input, 0, 1)));

    public void Draw(Matrix4x4 projection, bool output, int radius, CubeRange range = CubeRange.Raw, CubeBounds bounds = default, bool highlight = false, bool byChannel = false, bool heat = false)
    {
        Plotted = 0;
        Array.Clear(Pixels);
        Array.Clear(_hits);
        Array.Fill(_depth, float.NegativeInfinity);
        var baseRadius = Math.Clamp(radius, 1, 10);
        for (var i = 0; i < Count; i++)
        {
            var outside = Outside(_nodes[i].Output);
            if (output && range == CubeRange.Hide && outside) continue;
            var rgb = output ? Map(_nodes[i].Output, range, bounds) : _nodes[i].Input;
            Plotted++;
            var p = Project(rgb, projection, out var sizeFactor);
            radius = Math.Clamp((int)MathF.Round(baseRadius * sizeFactor), 1, 20);
            if (!(p.X >= -radius && p.X < Side + radius && p.Y >= -radius && p.Y < Side + radius))
            {
                continue;
            }

            var cx = (int)MathF.Round(p.X);
            var cy = (int)MathF.Round(p.Y);
            // The inspector always reads the unmodified node.
            var c = Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) * 255 + new Vector3(.5f);
            var color = unchecked((int)0xff000000) | ((int)c.X << 16) | ((int)c.Y << 8) | (int)c.Z;
            if (heat) color = _heat[i];
            else if (highlight)
            {
                color = byChannel ? ChannelColor(_nodes[i].Output) : unchecked((int)(outside ? 0xffffa52b : 0xff59616e));
            }
            for (var y = Math.Max(0, cy - radius); y <= Math.Min(Side - 1, cy + radius); y++)
            for (var x = Math.Max(0, cx - radius); x <= Math.Min(Side - 1, cx + radius); x++)
            {
                var index = y * Side + x;
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > radius * radius || p.Z <= _depth[index])
                {
                    continue;
                }
                _depth[index] = p.Z;
                _hits[index] = i + 1;
                Pixels[index] = color;
            }
        }
    }
}
