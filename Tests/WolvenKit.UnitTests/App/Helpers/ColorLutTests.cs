using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using WolvenKit.RED4.CR2W;
using static WolvenKit.RED4.Types.Enums;
using Xunit;

namespace Wolvenkit.Test.App.Helpers;

public class ColorLutTests
{
    [Fact]
    public void TrilinearSamplingPreservesChannelOrderAndHdr()
    {
        var pixels = new float[32];
        for (var i = 0; i < 8; i++)
        {
            pixels[i * 4] = (i & 1) * 4;
            pixels[i * 4 + 1] = (i >> 1) & 1;
            pixels[i * 4 + 2] = (i >> 2) - 1;
        }

        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_HDRFloat, MemoryMarshal.AsBytes(pixels.AsSpan()));
        Assert.Equal(new Vector3(2, .25f, -.25f), lut.Sample(new Vector3(.5f, .25f, .75f)));
        Assert.Equal(new Vector3(4, 0, 0), lut.Sample(new Vector3(2, -1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => lut.Sample(new Vector3(float.NaN)));
    }

    [Fact]
    public void DeepColorUsesUnsignedNormalizedChannels()
    {
        var pixels = new byte[64];
        pixels[56] = pixels[57] = 255;
        var lut = ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_DeepColor, pixels);
        Assert.Equal(new Vector3(.125f, 0, 0), lut.Sample(new Vector3(.5f)));
        Assert.Throws<InvalidDataException>(() => ColorLut3D.FromPixels(2, ETextureRawFormat.TRF_DeepColor, new byte[63]));
    }
}
