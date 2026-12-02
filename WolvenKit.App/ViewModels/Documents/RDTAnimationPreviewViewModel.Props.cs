using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.RED4.Types;
using NMatrix = System.Numerics.Matrix4x4;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// Props held or carried in the animation (a weapon, a cigarette, a cup, a phone...): meshes entered as
/// "path @ bone", each placed whole on that bone, its origin on the bone's (in the game an item sits on its slot the
/// same way). Without a bone, the right hand's weapon slot. They are kept for the other animations and bodies of the tab.
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    /// <summary>The bones a prop goes on without one entered, the first the rig has.</summary>
    private static readonly string[] s_propBones = ["WeaponRight", "RightHand", "r_hand", "Hand_R"];

    /// <summary>"path @ bone; path; ..."</summary>
    [ObservableProperty] private string _propMeshes = "";

    partial void OnPropMeshesChanged(string value) => _ = BuildBodyAsync();

    /// <summary>The entered props, found ones placed on their bones, and the entries that could not be used.</summary>
    private (List<(CMesh Mesh, bool IsFeet, (int Joint, NMatrix Local)[] Placements)> Props, List<string> Missing)
        PropMeshesFor(IReadOnlyDictionary<string, int> jointIndices)
    {
        var props = new List<(CMesh, bool, (int, NMatrix)[])>();
        var missing = new List<string>();
        var defaultBone = s_propBones.FirstOrDefault(jointIndices.ContainsKey);

        foreach (var entry in PropMeshes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = entry.LastIndexOf('@');
            var path = (at >= 0 ? entry[..at] : entry).Trim().Trim('"');
            var bone = at >= 0 ? entry[(at + 1)..].Trim() : defaultBone;
            if (path.Length == 0)
            {
                continue;
            }

            if (bone is null || !jointIndices.TryGetValue(bone, out var joint))
            {
                missing.Add($"{System.IO.Path.GetFileName(path)} (no bone {bone ?? "for it"})");
                continue;
            }

            if (FindMesh(path).Mesh is not { } mesh)
            {
                missing.Add(System.IO.Path.GetFileName(path));
                continue;
            }

            props.Add((mesh, false, [(joint, NMatrix.Identity)]));
        }

        return (props, missing);
    }
}
