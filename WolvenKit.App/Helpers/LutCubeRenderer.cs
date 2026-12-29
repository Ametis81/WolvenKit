using System;
using System.Numerics;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.Helpers;

/// <summary>Orthographic RGB scatter plot. Each dot represents an actual lattice entry.</summary>
public sealed class LutCubeRenderer
{
    public readonly record struct Node(Vector3 Input, Vector3 Output);
    private readonly Node[] _nodes;
    private readonly float[] _depth;
    private readonly int[] _hits;
    public int[] Pixels { get; }
    public int Side { get; }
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

    public void Draw(Matrix4x4 projection, bool output, int radius)
    {
        Array.Clear(Pixels);
        Array.Clear(_hits);
        Array.Fill(_depth, float.NegativeInfinity);
        radius = Math.Clamp(radius, 1, 10);
        for (var i = 0; i < Count; i++)
        {
            var rgb = output ? _nodes[i].Output : _nodes[i].Input;
            var p = Vector3.Transform(rgb, projection);
            if (!(p.X >= -radius && p.X < Side + radius && p.Y >= -radius && p.Y < Side + radius))
            {
                continue;
            }

            var cx = (int)MathF.Round(p.X);
            var cy = (int)MathF.Round(p.Y);
            // Only the display swatch is clipped. Positions and inspector retain out-of-range values.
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
