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

    [Fact]
    public void NormalizationKeepsRawInspectorAndHideFiltersNodes()
    {
        var cube = Cube();
        var bounds = new CubeBounds(new Vector3(0, 0, -2), new Vector3(2, 2, 0), 7);
        cube.Draw(Matrix4x4.CreateScale(20), true, 1, CubeRange.Normalized, bounds);
        Assert.Equal(new Vector3(2, 2, 0), cube.Pick(20, 20)?.Output);
        cube.Draw(Matrix4x4.Identity, true, 1, CubeRange.Hide, bounds);
        Assert.Equal(1, cube.Plotted);
        Assert.Null(cube.Pick(20, 20));
    }

    [Fact]
    public void LottesMatchesMidGrayAndPeak()
    {
        var curve = LutCurve.Create(LutTone.Lottes, false);
        Assert.Equal(.5f, curve.Map(.5f), 5);
        Assert.Equal(1f, curve.Map(100), 5);
        Assert.Equal(0f, curve.Map(-1));
    }

    [Fact]
    public void ToneOrderChangesSamplingWithoutChangingBefore()
    {
        var data = new float[32];
        for (var i = 0; i < 8; i++) data[i * 4] = (i & 1) * 2;
        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
        var stats = CubeBounds.Measure(lut);
        Assert.Equal(4, stats.Outside);
        Assert.Equal(2f, stats.Max.X);
        var pre = LutPreviewRenderer.Render([0xff0000], lut, 0, 1, LutInput.Direct, LutOutput.Direct,
            default, LutCurve.Create(LutTone.Reinhard, true));
        var post = LutPreviewRenderer.Render([0xff0000], lut, 0, 1, LutInput.Direct, LutOutput.Direct,
            default, LutCurve.Create(LutTone.Reinhard, false));
        Assert.Equal(pre.Before[0], post.Before[0]);
        Assert.Equal(0xff0000, pre.After[0]);
        Assert.Equal(0xaa0000, post.After[0]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(85)]
    public void CameraProjectsAndPicksTheSameCorner(float fov)
    {
        var cube = Cube();
        var camera = LutCubeRenderer.Camera(Vector3.Zero, Vector3.One, 0, 0, fov, 1, Vector2.Zero, cube.Side);
        var far = LutCubeRenderer.Project(new Vector3(1, 1, 0), camera, out var backSize);
        var near = LutCubeRenderer.Project(Vector3.One, camera, out var frontSize);
        Assert.Equal(fov > 0, near.X > far.X);
        Assert.Equal(fov > 0, frontSize > backSize);
        cube.Draw(camera, false, 1);
        Assert.Equal(Vector3.One, cube.Pick((int)MathF.Round(near.X), (int)MathF.Round(near.Y))?.Input);
    }

    [Fact]
    public void WideAngleFitsRotatedHdrBoundsAndPreservesPan()
    {
        var high = new Vector3(3.63f, 3.29f, 3.18f);
        var camera = LutCubeRenderer.Camera(Vector3.Zero, high, -.55f, .35f, 85, 1, new Vector2(20, -10), 900);
        var center = LutCubeRenderer.Project(high / 2, camera, out _);
        Assert.Equal(470, center.X, 3);
        Assert.Equal(440, center.Y, 3);
        for (var i = 0; i < 8; i++)
        {
            var point = high * new Vector3(i & 1, (i >> 1) & 1, i >> 2);
            var p = LutCubeRenderer.Project(point, camera, out var size);
            Assert.True(size > 0);
            Assert.InRange(p.X, 0, 899);
            Assert.InRange(p.Y, 0, 899);
        }
    }

    [Fact]
    public void RangeWarningCountsEntriesOnceAndIgnoresAlpha()
    {
        var data = new float[32];
        data[0] = 1;
        data[3] = 2;
        CubeBounds Measure() => CubeBounds.Measure(ColorLut3D.FromPixels(2,
            ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan())));
        Assert.Equal(0, Measure().Outside);
        data[1] = -.001f;
        Assert.Equal(1, Measure().Outside);
        data[2] = 1.01f;
        Assert.Equal(1, Measure().Outside);
        data[4] = 1.001f;
        Assert.Equal(2, Measure().Outside);
    }

    [Fact]
    public void SignedLogAndIndependentChannelsPreserveRange()
    {
        var bounds = new CubeBounds(new Vector3(-1, 0, .5f), new Vector3(1, 11, .5f), 2);
        var mid = LutCubeRenderer.Map(new Vector3(0, 5.5f, .5f), CubeRange.PerChannel, bounds);
        Assert.Equal(new Vector3(.5f), mid);
        var log = LutCubeRenderer.Map(new Vector3(-1, 1, 11), CubeRange.Logarithmic, bounds);
        Assert.Equal(0f, log.X);
        Assert.Equal(1f, log.Z);
        Assert.InRange(log.Y, .4f, .5f);
    }

    [Fact]
    public void HistogramAndHighlightUseUnmodifiedSamples()
    {
        var pixels = new float[32];
        pixels[0] = 4;
        pixels[1] = -1;
        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(pixels.AsSpan()));
        var bounds = CubeBounds.Measure(lut);
        var bins = LutCubeRenderer.Histogram(lut, bounds, 5);
        Assert.Equal(1, bins[0, 4]);
        Assert.Equal(1, bins[1, 0]);
        Assert.Equal(8, bins[2, 1]);
        var cube = new LutCubeRenderer(lut, 2, 32);
        cube.Draw(Matrix4x4.CreateScale(20), true, 1, CubeRange.Normalized, bounds, true);
        Assert.Equal(unchecked((int)0xffffa52b), cube.Pixels[20]);
        Assert.Equal(new Vector3(4, -1, 0), cube.Pick(20, 0)?.Output);
    }

    [Fact]
    public void ChannelMaskIncludesNegativeAndHighValuesButAcceptsEndpoints()
    {
        Assert.Equal(0xff434952u, unchecked((uint)LutCubeRenderer.ChannelColor(new Vector3(0, 1, .5f))));
        Assert.Equal(0xffff3030u, unchecked((uint)LutCubeRenderer.ChannelColor(new Vector3(-1, 1, 0))));
        Assert.Equal(0xff30ffffu, unchecked((uint)LutCubeRenderer.ChannelColor(new Vector3(0, -1, 2))));
        Assert.Equal(-1, LutCubeRenderer.ChannelColor(new Vector3(2)));
    }

    [Fact]
    public void NeutralCurveInterpolatesWithoutClippingHdrOutput()
    {
        var data = new float[32];
        for (var i = 0; i < 8; i++)
        {
            data[4 * i] = (i & 1) * 2;
            data[4 * i + 1] = (i & 2) * 2;
            data[4 * i + 2] = (i & 4) * 2;
        }
        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
        Assert.Equal(new Vector3(1, 2, 4), LutCubeRenderer.SampleNeutral(lut, .5f));
    }

    [Fact]
    public void FullPaletteCountsAreIndependentOfPlotGrid()
    {
        var data = new float[64 * 64 * 64 * 4];
        for (var i = 0; i < data.Length / 4; i++) data[i * 4] = (i % 212) / 211f;
        var lut = ColorLut3D.FromPixels(64, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
        foreach (var n in new[] { 32, 64 })
        {
            var cube = new LutCubeRenderer(lut, n, 16);
            Assert.Equal(n * n * n, cube.Count);
            Assert.Equal(262144, cube.Analyzed);
            Assert.Equal(212, cube.Unique);
            Assert.Equal(1237, cube.Matches(Vector3.Zero));
            cube.Draw(Matrix4x4.Identity, true, 1, heat: true);
            Assert.Equal(0xffffdf00u, unchecked((uint)cube.Pixels[0]));
        }
    }

    [Fact]
    public void PrecisionGroupsOutputsWithoutChangingRawRangeChecks()
    {
        var data = new float[32];
        data[0] = -.000002351f;
        data[4] = 1.000003f;
        data[8] = 1.001f;
        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
        var bounds = CubeBounds.Measure(lut);
        Assert.Equal(2, bounds.NearBoundary);
        Assert.Equal(1, bounds.Outside);
        Assert.False(LutCubeRenderer.Outside(lut.Samples[0]));
        Assert.Equal(4, new LutCubeRenderer(lut, 2, 16).Unique);
        var grouped = new LutCubeRenderer(lut, 2, 16, 2);
        Assert.Equal(2, grouped.Unique);
        Assert.Equal(6, grouped.Matches(Vector3.Zero));
        Assert.Equal(data[0], lut.Samples[0].X);
    }

    [Fact]
    public void PaletteSeparatesStepsFromSmoothAndClippedVolumes()
    {
        LutCubeRenderer.PaletteReport Analyze(Func<int, float> level)
        {
            var data = new float[4 * 64];
            for (var i = 0; i < 64; i++)
            for (var channel = 0; channel < 3; channel++)
                data[4 * i + channel] = level((i >> (channel * 2)) & 3);
            var lut = ColorLut3D.FromPixels(4, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
            return new LutCubeRenderer(lut, 2, 16).AnalyzePalette();
        }

        var smooth = Analyze(i => i / 3f);
        Assert.Equal(144, smooth.Edges);
        Assert.False(smooth.Stepped);
        Assert.False(Analyze(_ => 1f).Stepped);
        var steps = Analyze(i => i == 3 ? .8f : .2f);
        Assert.True(steps.Stepped);
        Assert.True(steps.Limited);
        Assert.Equal(8, steps.Colors.Length);
        Assert.Equal(27, steps.Colors[0].Value);
        Assert.Equal((2, 2, 2), (steps.Red, steps.Green, steps.Blue));
        Assert.Equal(96, steps.Flat);
        Assert.Equal(48, steps.Jumps);
    }

    [Fact]
    public void GroupingUpdatesChannelLevelsBeforeOpeningPaletteEvenWhenColorCountIsStable()
    {
        var data = new float[32];
        data[4] = .00002f;
        data[5] = 1;
        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(data.AsSpan()));
        var exact = new LutCubeRenderer(lut, 2, 16);
        var rounded = new LutCubeRenderer(lut, 2, 16, 4);
        Assert.Equal(exact.Unique, rounded.Unique);
        Assert.Equal((2, 2, 1), exact.ChannelLevels);
        Assert.Equal((1, 2, 1), rounded.ChannelLevels);
    }
}
