using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;
using WolvenKit.Common.Model.Database;
using WolvenKit.RED4.Types;
using ArchiveManagerScope = WolvenKit.Common.ArchiveManagerScope;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// The props of the workspots that play this file (found in the Wolvenkit Resources database): a workspot's global props
/// (workWorkspotGlobalProp: an id, a bone of the workspot's rig, the prop's .ent) are what its animations' equip actions
/// put in the hand by that id (workEquipPropToSlotAction.itemId: "drink" -> a champagne glass). When the Props box is
/// empty, the ones this file's animations equip are entered in it.
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    /// <summary>Workspots read at most.</summary>
    private const int MaxWorkspots = 20;

    /// <summary>Where the props entered by themselves came from ("" without).</summary>
    [ObservableProperty] private string _propsSource = "";

    /// <summary>The workspots' props for the items this file's animations equip, entered in the empty Props box.</summary>
    private async Task FindWorkspotPropsAsync()
    {
        var items = Clips.SelectMany(c => c.PropChanges)
            .Select(c => c.ItemId)
            .Where(i => !string.IsNullOrEmpty(i) && i != "None")
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (items.Count == 0 || PropMeshes.Trim().Length > 0)
        {
            return;
        }

        List<string>? workspots;
        try
        {
            var animsPath = Parent.RelativePath;
            workspots = await Task.Run(() => WorkspotPaths(animsPath));
        }
        catch (Exception ex)
        {
            _loggerService.Warning($"Animation preview: the resources database could not be searched ({ex.Message})");
            return;
        }

        if (_disposed || workspots is not { Count: > 0 } || PropMeshes.Trim().Length > 0)
        {
            return;
        }

        var found = new Dictionary<string, (string Prop, string Workspot)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in workspots)
        {
            if (Parent.GetFileFromDepotPathOrCache(path)?.RootChunk is not workWorkspotResource { WorkspotTree.Chunk: { } tree })
            {
                continue;
            }

            foreach (var prop in tree.GlobalProps)
            {
                if (prop.Id.GetResolvedText() is { } id && items.Contains(id) &&
                    prop.Prop.DepotPath.GetResolvedText() is { Length: > 0 } entity)
                {
                    found.TryAdd(id, (entity, path));
                }
            }

            if (found.Count == items.Count)
            {
                break;
            }
        }

        if (found.Count == 0)
        {
            PropsSource = $"Equipped here: {string.Join(", ", items)}; no workspot playing this file has it as a prop";
            return;
        }

        PropsSource = string.Join("; ", found.Select(f => $"{f.Key}: {Path.GetFileName(f.Value.Prop)} (from {Path.GetFileName(f.Value.Workspot)})"));
        PropMeshes = string.Join("; ", found.Values.Select(f => f.Prop).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The .workspot files that use the .anims file; null without the database.</summary>
    private List<string>? WorkspotPaths(string animsPath)
    {
        using var db = new RedDBContext();
        if (!File.Exists(db.DbPath) || db.Files is null)
        {
            return null;
        }

        ulong animsHash = (ResourcePath)animsPath;
        return db.Files.Include("Uses")
            .Where(f => f.Uses != null && f.Uses.Any(u => u.Hash == animsHash))
            .Select(f => f.Hash)
            .ToList()
            .Select(hash => _archiveManager.Lookup(hash, ArchiveManagerScope.Everywhere))
            .Where(f => f.HasValue && f.Value.FileName.EndsWith(".workspot", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Value.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxWorkspots)
            .ToList();
    }
}
