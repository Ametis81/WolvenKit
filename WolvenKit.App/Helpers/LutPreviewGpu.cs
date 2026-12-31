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
        cbuffer Settings : register(b0) { float gain; float strength; uint side; uint count; uint mode; uint encoding;
            uint tone; uint pre; float contrast; float coeffB; float coeffC; };
        float3 mapTone(float3 v) {
            float3 x = max(v, 0);
            if (tone == 1) return saturate(x*(2.51*x+.03)/(x*(2.43*x+.59)+.14));
            if (tone == 2) {
                float3 y = pow(x, contrast);
                return y / max(1e-20, coeffB*y + coeffC);
            }
            if (tone == 3) return x/(1+x);
            return v;
        }
        float decode(float v) { return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4); }
        float logC3(float x) {
            return x > 0.010591 ? 0.247190 * log10(5.555556*x + 0.052272) + 0.385537 : 5.367655*x + 0.092809;
        }
        float srgb(float v) { return v <= 0.0031308 ? 12.92*v : 1.055*pow(v,1.0/2.4)-0.055; }
        float blendChannel(float v, float m) {
            if (strength == 0) return srgb(v);
            if (encoding == 1) return lerp(srgb(v),m,strength);
            if (encoding == 2) return pow(max(0.0,lerp(pow(srgb(v),2.2),m,strength)),1.0/2.2);
            return srgb(lerp(v,m,strength));
        }
        uint encode(float v) {
            v = saturate(v);
            return (uint)round(255 * v);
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
            float3 c = gain * (mode == 4 ? s : float3(decode(s.x),decode(s.y),decode(s.z)));
            float3 original = c;
            if (pre) c = mapTone(c);
            float3 coords = c;
            if (mode == 1) coords = (log10(clamp(c,0.001,100.0))+3.0)/5.0;
            if (mode == 2) coords = s * gain;
            if (mode == 3 || mode == 4) coords = float3(logC3(c.x),logC3(c.y),logC3(c.z));
            if (pre && mode == 2) coords = mapTone(coords);
            float3 p = saturate(coords) * (side-1);
            uint3 q = min((uint3)p, side-2u);
            float3 t = p-q;
            uint i = q.x + side*(q.y + side*q.z);
            float3 mapped = lerp(plane(i,t.xy),plane(i+side*side,t.xy),t.z);
            if (!pre) mapped = mapTone(mapped);
            c = original;
            outputData[k] = packRGB(float3(srgb(c.x),srgb(c.y),srgb(c.z)));
            outputData[count+k] = packRGB(float3(blendChannel(c.x,mapped.x),
                blendChannel(c.y,mapped.y),blendChannel(c.z,mapped.z)));
        }
        """;

    [StructLayout(LayoutKind.Sequential, Size = 48)]
    private struct Settings
    {
        public float Gain, Strength;
        public int Side, Count;
        public LutInput Mode;
        public LutOutput Encoding;
        public LutTone Tone;
        public int Pre;
        public float Contrast, B, C;
    }

    private ShaderResourceView Upload<T>(T[] data, int stride) where T : struct
    {
        using var buffer = Buffer.Create(_device, BindFlags.ShaderResource, data,
            data.Length * stride, ResourceUsage.Immutable, CpuAccessFlags.None,
            ResourceOptionFlags.BufferStructured, stride);
        return new ShaderResourceView(_device, buffer);
    }

    public (int[] Before, int[] After) Render(int[] pixels, ColorLut3D lut, float ev, float strength, LutInput mode, LutOutput output, LutCurve curve = default)
    {
        if (_device == null)
        {
            _device = new Device(DriverType.Hardware, DeviceCreationFlags.None, FeatureLevel.Level_11_0);
            _context = _device.ImmediateContext;
            using var code = ShaderBytecode.Compile(Source, "main", "cs_5_0", ShaderFlags.OptimizationLevel3);
            _shader = new ComputeShader(_device, code);
            _parameters = new Buffer(_device, 48, ResourceUsage.Default, BindFlags.ConstantBuffer,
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

        var settings = new Settings { Gain = MathF.Pow(2, ev), Mode = mode, Encoding = output,
            Tone = curve.Tone, Pre = curve.Before ? 1 : 0, Contrast = curve.Contrast, B = curve.B, C = curve.C,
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
