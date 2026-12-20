using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Helpers;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Documents;

public partial class RDTAnimationPreviewViewModel
{
    public ObservableCollection<CapturedPose> CapturedPoses { get; } = [];
    [ObservableProperty] private string _captureName = "";
    [ObservableProperty] private string _captureStatus = "Save before closing this tab.";

    [RelayCommand]
    private void CapturePose()
    {
        IsPlaying = false;
        if (IsBusy || SelectedClip is not { } clip || _isFacial ||
            (_baseClip is null && clip.Kind != nameof(Enums.animAnimationType.Normal)) ||
            Parent.GetFileFromDepotPathOrCache(_animSet.Rig.DepotPath)?.RootChunk is not animRig rig)
        {
            CaptureStatus = "Select a loaded body animation. Additive clips require a base pose.";
            return;
        }

        var name = CaptureName.Trim();
        if (name.Length == 0)
            name = $"{clip.Name}_f{Math.Round(Time * FramesPerSecond)}";
        if (name.Equals("None", StringComparison.OrdinalIgnoreCase) ||
            CapturedPoses.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            CaptureStatus = "Choose a different pose name.";
            return;
        }

        // Skin order can differ from RED rig order. Exclude preview-only locomotion.
        var locals = new System.Numerics.Matrix4x4[rig.BoneNames.Count];
        for (var i = 0; i < locals.Length; i++)
        {
            var bone = rig.BoneNames[i].GetResolvedText();
            var j = Array.FindIndex(_joints, node => node.Name == bone);
            if (j < 0 || string.IsNullOrEmpty(bone))
            {
                CaptureStatus = $"Missing preview joint {i} ({bone}).";
                return;
            }
            locals[i] = _roots[j] || IsTrajectory(bone) ? _joints[j].LocalMatrix : SampleLocal(j, (float)Time);
        }

        CapturedPoses.Add(new(name, locals));
        CaptureName = "";
        CaptureStatus = $"Captured {name}. Save before closing this tab.";
    }

    [RelayCommand]
    private void RemoveCapture(CapturedPose? pose)
    {
        if (pose != null && CapturedPoses.Remove(pose))
            CaptureStatus = $"Removed {pose.Name} from the list.";
    }

    public byte[] EncodeCaptures() => CapturedPose.Encode(_animSet.Rig, CapturedPoses);
}
