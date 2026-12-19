using System.Linq;
using WolvenKit.App.Helpers;
using Xunit;

namespace WolvenKit.UnitTests.App.Helpers;

public class AnimationPropTimelineTests
{
    [Fact]
    public void KerryPourUsesIndependentBoundaryFramesEvenWhenSeekingBackwards()
    {
        var props = AnimationDrinkProp.Infer("synced__kerry_pours_v_a_drink__01__male_average", 18.67,
        [
            ("g_sc_npc_work_put_drink", 56d / 30),
            ("g_sc_npc_work_grab_drink", 131d / 30),
            ("g_sc_npc_work_put_drink", 240d / 30),
            ("g_sc_npc_work_grab_bottle", 273d / 30),
            ("g_sc_npc_work_put_glass_bottle_down", 406d / 30)
        ]).ToArray();
        double Frame(int prop, int frame) => AnimationPropTimeline.At(
            props[prop].Windows.Select(w => (w.From, w.To, 0)), frame / 30d, 30, true, true)!.Value.Time * 30;

        Assert.Equal(405, Frame(1, 458), 6);
        Assert.Equal(239, Frame(0, 458), 6);
        Assert.Equal(273, Frame(1, 0), 6);
        Assert.Equal(55, Frame(0, 56), 6);
        Assert.Equal(55, Frame(0, 130), 6);
        Assert.Equal(131, Frame(0, 131), 6);
        Assert.Equal(300, Frame(1, 300), 6);
        Assert.Equal(239, Frame(0, 300), 6);
        Assert.Equal(405, Frame(1, 406), 6);
        Assert.Equal(0, Frame(0, 0), 6);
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
