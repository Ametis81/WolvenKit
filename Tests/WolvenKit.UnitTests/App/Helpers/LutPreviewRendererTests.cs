using System;
using System.Runtime.InteropServices;
using System.Threading;
using WolvenKit.App.Helpers;
using WolvenKit.RED4.CR2W;
using static WolvenKit.RED4.Types.Enums;
using Xunit;

namespace Wolvenkit.Test.App.Helpers;

public class LutPreviewRendererTests
{
    private static ColorLut3D Identity()
    {
        var pixels = new float[32];
        for (var i = 0; i < 8; i++)
        {
            pixels[i * 4] = i & 1;
            pixels[i * 4 + 1] = (i >> 1) & 1;
            pixels[i * 4 + 2] = i >> 2;
        }
        return ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(pixels.AsSpan()));
    }

    [Fact]
    public void IdentityPreservesChartAndGrayRamp()
    {
        foreach (var ramp in new[] { false, true })
        {
            var source = LutPreviewRenderer.Chart(256, 32, ramp);
            var result = LutPreviewRenderer.Render(source, Identity(), 0, 1, false, default);
            Assert.Equal(source, result.Before);
            Assert.Equal(source, result.After);
        }
    }

    [Fact]
    public void ZeroIntensityPreservesExposedInputEvenInLogMode()
    {
        var result = LutPreviewRenderer.Render([0x808080], Identity(), 1, 0, true, default);
        Assert.Equal(0xB0B0B0, result.Before[0]);
        Assert.Equal(result.Before, result.After);
    }

    [Fact]
    public void LogMapsWhiteToPointSixBeforeSrgbEncoding()
    {
        var result = LutPreviewRenderer.Render([0xFFFFFF], Identity(), 0, 1, true, default);
        Assert.Equal(0xCBCBCB, result.After[0]);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            LutPreviewRenderer.Render([0], Identity(), 0, 1, false, new CancellationToken(true)));
    }
}
