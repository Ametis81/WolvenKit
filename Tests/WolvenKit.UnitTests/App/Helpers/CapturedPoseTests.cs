using System.IO;
using WolvenKit.App.Helpers;
using WolvenKit.App.Helpers.PosePacks;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using Xunit;
using M = System.Numerics.Matrix4x4;

namespace WolvenKit.UnitTests.App.Helpers;

public class CapturedPoseTests
{
    [Fact]
    public void SaveOnlyReplacesExistingSetWhenConfirmed()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "poses.anims");
            var first = CapturedPose.Encode(new("man_base.rig"), [new("A", [M.Identity]), new("B", [M.Identity])]);
            var second = CapturedPose.Encode(new("man_base.rig"), [new("B", [M.Identity])]);
            CapturedPose.Save(path, first, false);
            Assert.Throws<IOException>(() => CapturedPose.Save(path, second, false));
            Assert.Equal(first, File.ReadAllBytes(path));
            CapturedPose.Save(path, second, true);
            Assert.Equal(second, File.ReadAllBytes(path));
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void StaticSetRoundTripsThroughPoseGenerator()
    {
        var bytes = CapturedPose.Encode(new("base\\man_base.rig"),
            [new("First", [M.Identity]), new("Second", [M.CreateRotationY(1) * M.CreateTranslation(1, 2, 3)])]);
        using var reader = new CR2WReader(new MemoryStream(bytes));
        reader.ReadFile(out var file, false);
        var set = Assert.IsType<animAnimSet>(file!.RootChunk);
        var source = PoseSource.FromSet("poses.anims", set);
        Assert.Equal(2, source.Clips.Count);
        Assert.Equal("Second", source.Clips[1].Name);
        var clip = set.Animations[1].Chunk!.Animation.Chunk!;
        var buffer = Assert.IsType<animAnimationBufferCompressed>(clip.AnimBuffer.Chunk);
        Assert.Equal(1u, (uint)buffer.DataAddress.UnkIndex);
        buffer.TempBuffer = set.AnimationDataChunks[1].Buffer;
        buffer.ReadBuffer();
        var position = Assert.IsType<animKeyPosition>(buffer.ConstAnimKeys[0]).Position;
        Assert.Equal(-3f, (float)position.Y);
        Assert.Equal(2f, (float)position.Z);
        Assert.Equal(0.47943f, (float)Assert.IsType<animKeyRotation>(buffer.ConstAnimKeys[1]).Rotation.K, 4);
    }

    [Fact]
    public void DuplicateNamesAreRejected() =>
        Assert.Throws<InvalidDataException>(() => CapturedPose.Encode(new("man_base.rig"),
            [new("Pose", [M.Identity]), new("pose", [M.Identity])]));
}
