using System.Linq;
using System.Numerics;
using WolvenKit.App.Helpers;
using Xunit;

namespace WolvenKit.UnitTests.App.Helpers;

public class AnimationPropTimelineTests
{
    [Fact]
    public void KerryPourUsesIndependentBoundaryFramesEvenWhenSeekingBackwards()
    {
        const string clip = "synced__kerry_pours_v_a_drink__01__male_average";
        var props = AnimationDrinkProp.Infer(clip, 18.67,
        [
            ("g_sc_npc_work_put_drink", 56d / 30),
            ("g_sc_npc_work_grab_drink", 131d / 30),
            ("g_sc_npc_work_put_drink", 240d / 30),
            ("g_sc_npc_work_grab_bottle", 273d / 30),
            ("g_sc_npc_work_put_glass_bottle_down", 406d / 30)
        ]).ToArray();
        var tracks = props.SelectMany(p => AnimationPropTrack.Create(p.Windows, p.SeparateGlasses(clip), 30)).ToArray();
        Assert.Equal(3, tracks.Length);
        double Frame(int prop, int frame) => AnimationPropTimeline.At(
            tracks[prop].Windows.Select(w => (w.From, w.To, 0)), frame / 30d, 30, true, true)!.Value.Time * 30;

        Assert.Equal(405, Frame(2, 458), 6);
        Assert.Equal(239, Frame(1, 458), 6);
        Assert.Equal(55, Frame(0, 458), 6);
        Assert.Equal(273, Frame(2, 0), 6);
        Assert.Equal(55, Frame(0, 56), 6);
        Assert.Equal(55, Frame(0, 131), 6);
        Assert.Equal(131, Frame(1, 131), 6);
        Assert.Equal(300, Frame(2, 300), 6);
        Assert.Equal(239, Frame(1, 300), 6);
        Assert.Equal(55, Frame(0, 300), 6);
        Assert.Equal(0, Frame(0, 0), 6);
        Assert.Equal(55d / 30, tracks[1].ReferenceTime);
        Assert.Null(tracks[2].ReferenceTime);

        var glass = props[0];
        Assert.Single(AnimationPropTrack.Create(glass.Windows, glass.SeparateGlasses("drink_twice"), 30));
    }

    [Fact]
    public void SecondGlassKeepsItsOwnPositionAndMatchesFirstGlassOrientation()
    {
        var first = Matrix4x4.CreateRotationY(0.3f) * Matrix4x4.CreateTranslation(1, 2, 3);
        var second = Matrix4x4.CreateRotationX(0.2f) * Matrix4x4.CreateTranslation(4, 2, 5);
        var placed = AnimationPropTrack.RestingTransform(second, first);
        Assert.Equal(second.Translation, placed.Translation);
        Assert.Equal(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, placed));
        Assert.NotEqual(first.Translation, placed.Translation);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void IndependentOptionsAndSlotChanges(bool before, bool after)
    {
        AnimationPropSample? At(double time) => AnimationPropTimeline.At(
            [(4, 5, 1), (1, 2, 0)], time, 30, before, after);
        Assert.Equal(before ? new AnimationPropSample(0, 1) : (AnimationPropSample?)null, At(0));
        Assert.Equal(new AnimationPropSample(0, 1.5), At(1.5));
        Assert.Equal(after ? new AnimationPropSample(0, 59d / 30) : (AnimationPropSample?)null, At(3));
        Assert.Equal(new AnimationPropSample(1, 4), At(4));
        Assert.Equal(after ? new AnimationPropSample(1, 149d / 30) : (AnimationPropSample?)null, At(5));
    }

    [Fact]
    public void ShortAndOverlappingWindowsUseTheLastActualContact()
    {
        Assert.Null(AnimationPropTimeline.At([], 3, 30, true, true));
        Assert.Equal(new AnimationPropSample(0, 1.001),
            AnimationPropTimeline.At([(1.001, 1.002, 0)], 3, 30, true, true));
        Assert.Equal(new AnimationPropSample(0, 3.5),
            AnimationPropTimeline.At([(1, 4, 0), (2, 3, 0)], 3.5, 30, true, true));
    }
}
