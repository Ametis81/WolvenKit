using System;
using System.Numerics;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.Helpers;

public enum CubeRange { Normalized, Raw, Clamp, Reinhard, Hide }

public readonly record struct CubeBounds(Vector3 Min, Vector3 Max, int Outside)
{
    public static CubeBounds Measure(ColorLut3D lut)
    {
        var min = lut.Samples[0];
        var max = min;
        var outside = 0;
        foreach (var v in lut.Samples)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
            if (Vector3.Clamp(v, Vector3.Zero, Vector3.One) != v) outside++;
        }
        return new(min, max, outside);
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

    public LutCubeRenderer(ColorLut3D lut, int density, int side)
    {
        Side = Math.Clamp(side, 1, 1200);
        Pixels = new int[Side * Side];
        _hits = new int[Pixels.Length];
        _depth = new float[Pixels.Length];
        var n = Math.Clamp(density, 2, Math.Min(48, lut.Size));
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

    public void Draw(Matrix4x4 projection, bool output, int radius, CubeRange range = CubeRange.Raw, CubeBounds bounds = default)
    {
        Plotted = 0;
        Array.Clear(Pixels);
        Array.Clear(_hits);
        Array.Fill(_depth, float.NegativeInfinity);
        var baseRadius = Math.Clamp(radius, 1, 10);
        for (var i = 0; i < Count; i++)
        {
            var rgb = output ? _nodes[i].Output : _nodes[i].Input;
            if (output)
            {
                switch (range)
                {
                    case CubeRange.Normalized:
                        rgb = (rgb - new Vector3(bounds.Low)) / (bounds.High - bounds.Low);
                        break;
                    case CubeRange.Clamp:
                        rgb = Vector3.Clamp(rgb, Vector3.Zero, Vector3.One);
                        break;
                    case CubeRange.Reinhard:
                        rgb = Vector3.Max(rgb, Vector3.Zero);
                        rgb /= Vector3.One + rgb;
                        break;
                    case CubeRange.Hide:
                        if (Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) != rgb) continue;
                        break;
                }
            }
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
