using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using Matrix = System.Numerics.Matrix4x4;
using Q = System.Numerics.Quaternion;
using V = System.Numerics.Vector3;

namespace WolvenKit.App.Helpers;

public sealed record CapturedPose(string Name, Matrix[] Locals)
{
    // Two identical samples on the 30 fps grid, stored as constant channels.
    private const float Duration = 1f / 30;

    public static void Save(string path, byte[] bytes, bool replace)
    {
        // Finish writing on the same volume before replacing an existing set.
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: replace);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static byte[] Encode(CResourceReference<animRig> rig, IReadOnlyList<CapturedPose> poses)
    {
        if (poses.Count == 0)
            throw new InvalidDataException("Capture a pose first.");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var set = new animAnimSet { Rig = rig };
        foreach (var pose in poses)
        {
            if (!names.Add(pose.Name) || string.IsNullOrWhiteSpace(pose.Name) ||
                pose.Name.Equals("None", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use a unique name for each pose.");
            if (pose.Locals.Length != poses[0].Locals.Length || pose.Locals.Length is 0 or > 8192)
                throw new InvalidDataException("Invalid joint count.");

            var buffer = new animAnimationBufferCompressed
            {
                Duration = Duration, NumFrames = 2, NumJoints = (ushort)pose.Locals.Length,
                DataAddress = new() { UnkIndex = (uint)set.AnimationDataChunks.Count, FsetInBytes = 0 },
                ConstAnimKeys = new(), AnimKeys = new(), AnimKeysRaw = new(),
                TrackKeys = new(), ConstTrackKeys = new(), TempBuffer = new(),
                IsScaleConstant = true
            };
            for (ushort i = 0; i < pose.Locals.Length; i++)
            {
                if (!Matrix.Decompose(pose.Locals[i], out var s, out var r, out var p) ||
                    !float.IsFinite(s.LengthSquared() + r.LengthSquared() + p.LengthSquared()))
                    throw new InvalidDataException($"Invalid transform for joint {i}.");

                r = Q.Normalize(r);
                buffer.ConstAnimKeys.Add(new animKeyPosition { Idx = i, Position = new V(p.X, -p.Z, p.Y) });
                buffer.ConstAnimKeys.Add(new animKeyRotation { Idx = i, Rotation = new Q(r.X, -r.Z, r.Y, r.W) });
                if (V.DistanceSquared(s, V.One) > 1e-10f)
                {
                    buffer.IsScaleConstant = false;
                    buffer.ConstAnimKeys.Add(new animKeyScale { Idx = i, Scale = new V(s.X, s.Z, s.Y) });
                }
            }
            buffer.NumConstAnimKeys = (uint)buffer.ConstAnimKeys.Count;
            buffer.WriteBuffer();
            buffer.DataAddress.ZeInBytes = buffer.TempBuffer.Buffer.MemSize;
            set.AnimationDataChunks.Add(new animAnimDataChunk
            {
                Buffer = new SerializationDeferredDataBuffer(buffer.TempBuffer.Buffer.GetBytes())
            });
            var clip = new animAnimation
            {
                Name = pose.Name, AnimationType = Enums.animAnimationType.Normal,
                Duration = Duration, AnimBuffer = new(buffer)
            };
            set.Animations.Add(new animAnimSetEntry { Animation = new(clip) });
        }

        using var stream = new MemoryStream();
        using var writer = new CR2WWriter(stream, Encoding.UTF8, true);
        writer.WriteFile(new CR2WFile { RootChunk = set });
        return stream.ToArray();
    }
}
