using System;
using System.Collections.Generic;
using System.Numerics;

namespace WolvenKit.App.Helpers;

internal readonly record struct AnimationPropSample(int Slot, double Time);

internal sealed record AnimationPropTrack(List<(double From, double To)> Windows, double? ReferenceTime = null)
{
    internal static AnimationPropTrack[] Create(List<(double From, double To)> windows, bool separateGlasses, double fps)
    {
        if (!separateGlasses || windows.Count != 2) return [new(windows)];
        return [new([windows[0]]), new([windows[1]], AnimationPropTimeline.LastHeld(windows[0], fps))];
    }

    // Keep the second glass at its own release point but match the first glass's resting orientation.
    internal static Matrix4x4 RestingTransform(Matrix4x4 placement, Matrix4x4 reference)
    {
        reference.Translation = placement.Translation;
        return reference;
    }
}

internal static class AnimationPropTimeline
{
    internal static double LastHeld((double From, double To) window, double fps) =>
        Math.Max(window.From, (Math.Ceiling(window.To * fps - 1e-6) - 1) / fps);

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
            return new(release.Slot, LastHeld((release.From, release.To), fps));
        }
        return beforePickup && first is { } pickup ? new(pickup.Slot, pickup.From) : null;
    }
}
