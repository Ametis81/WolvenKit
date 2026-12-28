using System;
using System.IO;
using Vector3 = System.Numerics.Vector3;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.RED4.CR2W;

/// <summary>Immutable, red-fastest LUT. The caller controls input encoding and output tone mapping.</summary>
public sealed class ColorLut3D
{
    private readonly Vector3[] _values;
    public int Size { get; }
    public ReadOnlySpan<Vector3> Samples => _values;

    private ColorLut3D(int size, Vector3[] values) => (Size, _values) = (size, values);

    public static ColorLut3D FromTexture(CBitmapTexture texture)
    {
        uint size = texture.Width;
        if (size != (uint)texture.Height || size != (uint)texture.Depth ||
            texture.Setup.Group != GpuWrapApieTextureGroup.TEXG_Generic_LUT ||
            texture.Setup.Compression != ETextureCompression.TCM_None ||
            texture.RenderTextureResource.RenderResourceBlobPC.Chunk is not rendRenderTextureBlobPC blob ||
            blob.Header.TextureInfo.Type != GpuWrapApieTextureType.TEXTYPE_3D)
        {
            throw new InvalidDataException("Expected an uncompressed cubic LUT texture.");
        }

        return FromPixels(checked((int)size), texture.Setup.RawFormat, blob.TextureData.Buffer.GetBytes());
    }

    public static ColorLut3D FromPixels(int size, ETextureRawFormat format, ReadOnlySpan<byte> pixels)
    {
        var stride = format switch
        {
            ETextureRawFormat.TRF_HDRFloat => 16,
            ETextureRawFormat.TRF_DeepColor => 8,
            _ => throw new InvalidDataException($"Unsupported LUT format {format}.")
        };
        if (size is < 2 or > 256 || pixels.Length != size * size * size * stride)
        {
            throw new InvalidDataException("Expected a tightly packed RGBA volume with one mip level.");
        }

        var values = new Vector3[pixels.Length / stride];
        for (var i = 0; i < values.Length; i++)
        {
            var p = pixels.Slice(i * stride, stride);
            var rgb = stride == 16
                ? new Vector3(BitConverter.ToSingle(p), BitConverter.ToSingle(p[4..]), BitConverter.ToSingle(p[8..]))
                : new Vector3(BitConverter.ToUInt16(p), BitConverter.ToUInt16(p[2..]), BitConverter.ToUInt16(p[4..])) / 65535f;
            if (!float.IsFinite(rgb.X) || !float.IsFinite(rgb.Y) || !float.IsFinite(rgb.Z))
            {
                throw new InvalidDataException("Non-finite LUT entry.");
            }
            values[i] = rgb;
        }
        return new ColorLut3D(size, values);
    }

    /// <summary>Trilinear interpolation on the unit cube. Preserve HDR and negative output values.</summary>
    public Vector3 Sample(Vector3 input)
    {
        if (!float.IsFinite(input.X) || !float.IsFinite(input.Y) || !float.IsFinite(input.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(input));
        }
        var p = Vector3.Clamp(input, Vector3.Zero, Vector3.One) * (Size - 1);
        var x = Math.Min((int)p.X, Size - 2);
        var y = Math.Min((int)p.Y, Size - 2);
        var z = Math.Min((int)p.Z, Size - 2);
        var start = x + Size * (y + Size * z);
        Vector3 Row(int i) => Vector3.Lerp(_values[i], _values[i + 1], p.X - x);
        Vector3 Plane(int i) => Vector3.Lerp(Row(i), Row(i + Size), p.Y - y);
        return Vector3.Lerp(Plane(start), Plane(start + Size * Size), p.Z - z);
    }
}
