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
    public void KnownGuitarRecordDoesNotNeedAReverseFactoryMatch()
    {
        const string id = "Items.sq017_electric_guitar_kerry";
        var expected = new CaptureItem(id, "Right");
        Assert.Equal(expected, CaptureItem.FromRecord(id, "WeaponRight", null));
        Assert.Equal(expected, CaptureItem.FromRecord(id, "WeaponRight", []));
        Assert.Equal(expected, CaptureItem.FromRecord(id, "WeaponRight",
            ["AttachmentSlots.WeaponLeft", "AttachmentSlots.WeaponRight"]));
        Assert.Null(CaptureItem.FromRecord(id, "WeaponRight", ["AttachmentSlots.WeaponLeft"]));
        Assert.Null(CaptureItem.FromRecord("Props.guitar", "WeaponRight", null));
        Assert.Null(CaptureItem.FromRecord(id, "Head", null));
    }

    [Fact]
    public void OnlyCompatibleWeaponSlotsMatch()
    {
        TweakDBID[] slots = ["AttachmentSlots.WeaponLeft"];
        Assert.Null(CaptureItem.Match("Items.test", "WeaponRight", slots));
        Assert.Null(CaptureItem.Match("Props.test", "WeaponLeft", slots));
        Assert.Null(CaptureItem.Match("Items.test", "WeaponLeft", []));
        Assert.Equal("Left", CaptureItem.Match("Items.test", "WeaponLeft", slots)!.Hand);
    }

    [Fact]
    public void SavedBindingReachesPhotoModeAndStaleBindingsAreIgnored()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(directory.FullName, "poses.anims");
            var path = CaptureItems.MetadataPath(directory.FullName, "poses.anims");
            var bytes = CapturedPose.Encode(new("base\\man_base.rig"), [new("Smoke", [M.Identity])]);
            CaptureItems.Save(file, bytes, false, path, new() { ["Smoke"] = new("Items.cigarette_i_stick", "Left") });
            using var reader = new CR2WReader(new MemoryStream(bytes));
            reader.ReadFile(out var red, false);
            var set = Assert.IsType<animAnimSet>(red!.RootChunk);
            var source = PoseSource.FromSet(file, set);
            CaptureItems.Apply(path, file, source);
            var yaml = new PosePack("author", "test", "Smoking", [source]).PhotoMode();
            Assert.Contains("AddItemId=Items.cigarette_i_stick,AttachmentSlots.WeaponLeft", yaml);
            Assert.Throws<IOException>(() => CaptureItems.Save(file, bytes, false, path, new()));
            Assert.Equal("Left", CaptureItems.Read(path, bytes)["Smoke"].Hand);
            Assert.Empty(CaptureItems.Read(path, [1, 2]));
            CaptureItems.Save(file, bytes, true, path, new());
            Assert.Empty(CaptureItems.Read(path, bytes));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void FactoryIndexResolvesSameEntityAcrossRecordsAndFiltersUnsupportedSlots()
    {
        const string entity = @"base\items\interactive\recreation\int_recreation_001__cigarette_i_stick.ent";
        var factories = new System.Collections.Generic.Dictionary<string, string> { ["cigarette_i_stick"] = entity };
        var index = CaptureItem.Index(["Items.cigarette_i_stick", "Items.misc"], factories, key => key switch
        {
            "Items.cigarette_i_stick.placementSlots" => new CArray<TweakDBID> { "AttachmentSlots.WeaponRight" },
            "Items.misc.placementSlots" => new CArray<TweakDBID> { "AttachmentSlots.Head" },
            _ => (CName)"cigarette_i_stick"
        });
        Assert.Equal("Items.cigarette_i_stick", Assert.Single(index[entity]));
    }

    [Fact]
    public void MergeMovesRenamedBindingAndClearsReplacedBinding()
    {
        var original = CapturedPose.Encode(new("man_base.rig"), [new("A", [M.Identity]), new("B", [M.Identity])]);
        var left = new CaptureItem("Items.one", "Left");
        var right = new CaptureItem("Items.two", "Right");
        CapturedPose[] poses = [new("A", [M.Identity], right), new("B", [M.Identity])];
        var incoming = CapturedPose.Encode(new("man_base.rig"), poses);
        var bindings = new System.Collections.Generic.Dictionary<string, CaptureItem> { ["A"] = left, ["B"] = left };
        CaptureItems.Merge(original, incoming, poses, bindings, (name, _) =>
            name == "A" ? CapturedPose.Conflict.Rename : CapturedPose.Conflict.Replace);
        Assert.Equal(left, bindings["A"]);
        Assert.Equal(right, bindings["A_2"]);
        Assert.False(bindings.ContainsKey("B"));
    }

    [Theory]
    [InlineData(CapturedPose.Conflict.Skip, 3, 0)]
    [InlineData(CapturedPose.Conflict.Replace, 3, 2)]
    [InlineData(CapturedPose.Conflict.Rename, 4, 0)]
    public void MergePreservesExistingClipsAndResolvesDuplicates(CapturedPose.Conflict action, int count, int index)
    {
        var original = CapturedPose.Encode(new("man_base.rig"), [new("A", [M.Identity]), new("B", [M.Identity])]);
        var incoming = CapturedPose.Encode(new("man_base.rig"),
            [new("A", [M.CreateTranslation(1, 2, 3)]), new("C", [M.Identity])]);
        var merged = CapturedPose.Merge(original, incoming, (_, _) => action);
        using var reader = new CR2WReader(new MemoryStream(merged!));
        reader.ReadFile(out var file, false);
        var set = Assert.IsType<animAnimSet>(file!.RootChunk);
        var clips = PoseSource.FromSet("poses.anims", set).Clips;
        Assert.Equal(count, clips.Count);
        Assert.Equal("B", clips[1].Name);
        Assert.Equal("C", clips[^1].Name);
        if (count == 4) Assert.Equal("A_2", clips[2].Name);
        var first = Assert.IsType<animAnimationBufferCompressed>(set.Animations[0].Chunk!.Animation.Chunk!.AnimBuffer.Chunk);
        Assert.Equal((uint)index, (uint)first.DataAddress.UnkIndex);
    }

    [Fact]
    public void MergeRejectsWrongRigAndAllowsCancellation()
    {
        var original = CapturedPose.Encode(new("man_base.rig"), [new("A", [M.Identity])]);
        var other = CapturedPose.Encode(new("woman_base.rig"), [new("B", [M.Identity])]);
        Assert.Throws<InvalidDataException>(() => CapturedPose.Merge(original, other, (_, _) => CapturedPose.Conflict.Skip));
        Assert.Throws<System.OperationCanceledException>(() =>
            CapturedPose.Merge(original, original, (_, _) => CapturedPose.Conflict.Cancel));
        Assert.Null(CapturedPose.Merge(original, original, (_, _) => CapturedPose.Conflict.Skip));
    }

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
