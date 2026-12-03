using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;
using WolvenKit.Common.Model.Database;
using WolvenKit.Common.Services;
using WolvenKit.RED4.Types;
using ArchiveManagerScope = WolvenKit.Common.ArchiveManagerScope;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// The props this file's animations equip, entered in the Props box when it is empty:
/// <list type="bullet">
/// <item>by id (workEquipPropToSlotAction.itemId): the global props of the workspots that play this file (found in the
/// Wolvenkit Resources database; workWorkspotGlobalProp: an id, a bone of the workspot's rig, the prop's .ent), "drink" ->
/// a champagne glass;</item>
/// <item>by item record (workEquipItemToSlotAction.item, an inventory weapon's fallback item): the record's
/// entityTemplatePath in the TweakDB, else its entityName in the entity factories (base\gameplay\factories).</item>
/// </list>
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    /// <summary>Workspots read at most.</summary>
    private const int MaxWorkspots = 20;

    /// <summary>Where the props entered by themselves came from ("" without).</summary>
    [ObservableProperty] private string _propsSource = "";

    private const string FactoriesList = @"base\gameplay\factories\factories.csv";

    /// <summary>The factories' entity names and .ent files, read once.</summary>
    private static Dictionary<string, string>? s_factoryEntities;

    /// <summary>The workspots' props for the items this file's animations equip, entered in the empty Props box.</summary>
    private async Task FindWorkspotPropsAsync()
    {
        var items = Clips.SelectMany(c => c.PropChanges)
            .Select(c => c.ItemId)
            .Where(i => !string.IsNullOrEmpty(i) && i != "None")
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var records = Clips.SelectMany(c => c.PropChanges)
            .Select(c => c.ItemRecord)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if ((items.Count == 0 && records.Count == 0) || PropMeshes.Trim().Length > 0)
        {
            return;
        }

        var sources = new List<string>();
        var props = new List<string>();
        foreach (var record in records)
        {
            if (ItemEntity(record) is { } entity)
            {
                sources.Add($"{record}: {Path.GetFileName(entity)}");
                props.Add(entity);
            }
            else
            {
                sources.Add($"{record}: no .ent found (TweakDB loaded?)");
            }
        }

        if (items.Count == 0)
        {
            Apply();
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

        if (_disposed || PropMeshes.Trim().Length > 0)
        {
            return;
        }

        workspots ??= [];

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

        sources.AddRange(found.Select(f => $"{f.Key}: {Path.GetFileName(f.Value.Prop)} (from {Path.GetFileName(f.Value.Workspot)})"));
        props.AddRange(found.Values.Select(f => f.Prop));
        var missing = items.Where(i => !found.ContainsKey(i)).ToList();
        if (missing.Count > 0)
        {
            sources.Add($"{string.Join(", ", missing)}: no workspot playing this file has it as a prop");
        }

        Apply();

        void Apply()
        {
            PropsSource = string.Join("; ", sources);
            if (props.Count > 0 && PropMeshes.Trim().Length == 0)
            {
                PropMeshes = string.Join("; ", props.Distinct(StringComparer.OrdinalIgnoreCase));
            }
        }
    }

    /// <summary>An item record's .ent: its entityTemplatePath, else its entityName in the factories.</summary>
    private string? ItemEntity(string record)
    {
        try
        {
            if (TweakDBService.GetFlat($"{record}.entityTemplatePath") is IRedRef { DepotPath: var template } &&
                template.GetResolvedText() is { Length: > 0 } path)
            {
                return path;
            }

            if (TweakDBService.GetFlat($"{record}.entityName") is CName name &&
                name.GetResolvedText() is { Length: > 0 } entityName && entityName != "None")
            {
                return FactoryEntities().GetValueOrDefault(entityName);
            }
        }
        catch (Exception ex)
        {
            // the TweakDB not loaded (yet)
            _loggerService.Warning($"Animation preview: {record} could not be looked up ({ex.Message})");
        }

        return null;
    }

    /// <summary>
    /// The entity factories' names and .ent files: the .csv files listed in factories.csv, each a table whose rows
    /// have a name and an .ent path.
    /// </summary>
    private Dictionary<string, string> FactoryEntities()
    {
        if (s_factoryEntities is { } known)
        {
            return known;
        }

        var entities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Parent.GetFileFromDepotPathOrCache(FactoriesList)?.RootChunk is C2dArray list)
        {
            var factories = list.Data
                .SelectMany(row => row.Select(cell => cell.ToString() ?? ""))
                .Where(cell => cell.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var factory in factories)
            {
                if (Parent.GetFileFromDepotPathOrCache(factory)?.RootChunk is not C2dArray table)
                {
                    continue;
                }

                foreach (var row in table.Data)
                {
                    var cells = row.Select(cell => cell.ToString() ?? "").ToList();
                    var ent = cells.FirstOrDefault(c => c.EndsWith(".ent", StringComparison.OrdinalIgnoreCase));
                    if (ent is not null && cells.Count > 0 && cells[0].Length > 0)
                    {
                        entities.TryAdd(cells[0], ent);
                    }
                }
            }
        }

        // an empty one when nothing was read (no game files yet): read again next time
        if (entities.Count > 0)
        {
            s_factoryEntities = entities;
        }

        return entities;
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
