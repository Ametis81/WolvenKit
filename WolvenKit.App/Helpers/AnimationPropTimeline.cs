using System;
using System.Collections.Generic;

namespace WolvenKit.App.Helpers;

internal readonly record struct AnimationPropSample(int Slot, double Time);

internal static class AnimationPropTimeline
{
    // Half-open windows. In gaps the most recent release wins over the next pickup.
    internal static AnimationPropSample? At(IEnumerable<(double From, double To, int Slot)> windows,
        double time, double fps, bool beforePickup, bool afterRelease)
    {
        (double From, double To, int Slot)? first = null;
        (double From, double To, int Slot)? last = null;
        foreach (var window in windows)
        {
            if (window.To <= window.From) continue;
            if (time + 1e-6 < window.From)
            {
                if (first is null || window.From < first.Value.From) first = window;
            }
            else if (time + 1e-6 < window.To)
            {
                return new(window.Slot, time);
            }
            else if (last is null || window.To > last.Value.To)
            {
                last = window;
            }
        }

        if (last is { } release)
        {
            if (!afterRelease) return null;
            var frame = Math.Ceiling(release.To * fps - 1e-6) - 1;
            return new(release.Slot, Math.Max(release.From, frame / fps));
        }
        return beforePickup && first is { } pickup ? new(pickup.Slot, pickup.From) : null;
    }
}
