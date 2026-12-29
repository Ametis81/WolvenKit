using System;
using System.Numerics;
using System.Runtime.InteropServices;
using WolvenKit.App.Helpers;
using WolvenKit.RED4.CR2W;
using static WolvenKit.RED4.Types.Enums;
using Xunit;

namespace Wolvenkit.Test.App.Helpers;

public class LutCubeTests
{
    private static LutCubeRenderer Cube()
    {
        var data = new float[3 * 3 * 3 * 4];
        for (var i = 0; i < 27; i++)
        {
            data[i * 4] = 2 - i % 3;
            data[i * 4 + 1] = i / 3 % 3;
            data[i * 4 + 2] = -(i / 9);
        }
        var lut = ColorLut3D.FromPixels(3, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
        return new LutCubeRenderer(lut, 2, 32);
    }

    [Fact]
    public void SparseGridPreservesCornersAndNearestPoint()
    {
        var cube = Cube();
        Assert.Equal(8, cube.Count);
        cube.Draw(Matrix4x4.CreateScale(10), false, 1);
        var node = cube.Pick(0, 10);
        Assert.True(node.HasValue);
        Assert.Equal(new Vector3(0, 1, 1), node.Value.Input);
        Assert.Equal(new Vector3(2, 2, -2), node.Value.Output);
        Assert.Null(cube.Pick(-1, 0));
        Assert.Null(cube.Pick(5, 5));
    }

    [Fact]
    public void OutputMovesPointsAndClearsPreviousHits()
    {
        var cube = Cube();
        cube.Draw(Matrix4x4.CreateScale(10), false, 1);
        cube.Draw(Matrix4x4.CreateScale(10), true, 2);
        Assert.Null(cube.Pick(10, 10));
        Assert.Equal(Vector3.Zero, cube.Pick(22, 0)?.Input);
        Assert.Equal(unchecked((int)0xffff0000), cube.Pixels[22]);
    }
}
