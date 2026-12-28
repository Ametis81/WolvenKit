using System;
using System.Runtime.InteropServices;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using WolvenKit.RED4.CR2W;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace WolvenKit.App.Helpers;

/// <summary>Owned by one preview. Access only from its serial render loop.</summary>
public sealed class LutPreviewGpu : IDisposable
{
    private Device? _device;
    private DeviceContext? _context;
    private ComputeShader? _shader;
    private Buffer? _parameters;
    private ShaderResourceView? _table;
    private ShaderResourceView? _input;
    private Buffer? _output;
    private UnorderedAccessView? _target;
    private Buffer? _readback;
    private int[]? _pixels;
    private ColorLut3D? _lut;

    private const string Source = """
        StructuredBuffer<uint> imageData : register(t0);
        StructuredBuffer<float3> colors : register(t1);
        RWStructuredBuffer<uint> outputData : register(u0);
        cbuffer Settings : register(b0) { float gain; float strength; uint side; uint count; };
        float decode(float v) { return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4); }
        uint encode(float v) {
            v = saturate(v);
            return (uint)round(255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * pow(v, 1.0/2.4) - 0.055));
        }
        uint packRGB(float3 c) { return (encode(c.x)<<16) | (encode(c.y)<<8) | encode(c.z); }
        float3 plane(uint i, float2 t) {
            return lerp(lerp(colors[i], colors[i+1], t.x),
                        lerp(colors[i+side], colors[i+side+1], t.x), t.y);
        }
        [numthreads(256,1,1)]
        void main(uint3 id : SV_DispatchThreadID) {
            uint k = id.x;
            if (k >= count) return;
            uint rgb = imageData[k];
            float3 s = float3((rgb>>16)&255, (rgb>>8)&255, rgb&255) / 255.0;
            float3 c = abs(gain) * float3(decode(s.x),decode(s.y),decode(s.z));
            float3 p = saturate(gain < 0 ? (log10(clamp(c,0.001,100.0))+3.0)/5.0 : c) * (side-1);
            uint3 q = min((uint3)p, side-2u);
            float3 t = p-q;
            uint i = q.x + side*(q.y + side*q.z);
            float3 mapped = lerp(plane(i,t.xy),plane(i+side*side,t.xy),t.z);
            outputData[k] = packRGB(c);
            outputData[count+k] = packRGB(lerp(c,mapped,strength));
        }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct Settings
    {
        public float Gain, Strength;
        public int Side, Count;
    }

    private ShaderResourceView Upload<T>(T[] data, int stride) where T : struct
    {
        using var buffer = Buffer.Create(_device, BindFlags.ShaderResource, data,
            data.Length * stride, ResourceUsage.Immutable, CpuAccessFlags.None,
            ResourceOptionFlags.BufferStructured, stride);
        return new ShaderResourceView(_device, buffer);
    }

    public (int[] Before, int[] After) Render(int[] pixels, ColorLut3D lut, float ev, float strength, bool log)
    {
        if (_device == null)
        {
            _device = new Device(DriverType.Hardware, DeviceCreationFlags.None, FeatureLevel.Level_11_0);
            _context = _device.ImmediateContext;
            using var code = ShaderBytecode.Compile(Source, "main", "cs_5_0", ShaderFlags.OptimizationLevel3);
            _shader = new ComputeShader(_device, code);
            _parameters = new Buffer(_device, 16, ResourceUsage.Default, BindFlags.ConstantBuffer,
                CpuAccessFlags.None, ResourceOptionFlags.None, 0);
            _context.ComputeShader.Set(_shader);
            _context.ComputeShader.SetConstantBuffer(0, _parameters);
        }

        var context = _context!;
        if (_lut != lut)
        {
            _table?.Dispose();
            _table = Upload(lut.Samples.ToArray(), 12);
            context.ComputeShader.SetShaderResource(1, _table);
            _lut = lut;
        }

        if (_pixels != pixels)
        {
            _input?.Dispose();
            _input = Upload(pixels, 4);
            context.ComputeShader.SetShaderResource(0, _input);
            _target?.Dispose();
            _output?.Dispose();
            _readback?.Dispose();
            var bytes = pixels.Length * 8;
            _output = new Buffer(_device, bytes, ResourceUsage.Default, BindFlags.UnorderedAccess,
                CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4);
            _target = new UnorderedAccessView(_device, _output);
            context.ComputeShader.SetUnorderedAccessView(0, _target);
            _readback = new Buffer(_device, bytes, ResourceUsage.Staging, BindFlags.None,
                CpuAccessFlags.Read, ResourceOptionFlags.None, 0);
            _pixels = pixels;
        }

        // Exposure gain is always positive, so the sign can select the log shaper.
        var settings = new Settings { Gain = MathF.Pow(2, ev) * (log ? -1 : 1),
            Strength = strength, Side = lut.Size, Count = pixels.Length };
        context.UpdateSubresource(ref settings, _parameters);
        context.Dispatch((pixels.Length + 255) / 256, 1, 1);
        context.CopyResource(_output, _readback);
        var before = new int[pixels.Length];
        var after = new int[pixels.Length];
        var data = context.MapSubresource(_readback, 0, MapMode.Read, MapFlags.None);
        try
        {
            Marshal.Copy(data.DataPointer, before, 0, pixels.Length);
            Marshal.Copy(data.DataPointer + pixels.Length * 4, after, 0, pixels.Length);
        }
        finally
        {
            context.UnmapSubresource(_readback, 0);
        }
        return (before, after);
    }

    public void Dispose()
    {
        _readback?.Dispose();
        _target?.Dispose();
        _output?.Dispose();
        _input?.Dispose();
        _table?.Dispose();
        _parameters?.Dispose();
        _shader?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
    }
}
