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

    /// <summary>The TweakDB's record names, read once.</summary>
    private static List<string>? s_records;

    /// <summary>Animset tags that do not name an item.</summary>
    private static readonly HashSet<string> s_genericTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "locomotion", "combat", "crowd", "gameplay", "cinematic", "scene", "facial", "additive", "None",
    };

    /// <summary>The TweakDB's record names with a prefix.</summary>
    private static IEnumerable<string> Records(string prefix)
    {
        var records = s_records;
        if (records is null)
        {
            try
            {
                records = TweakDBService.GetRecords()
                    .Select(r => r.GetResolvedText())
                    .OfType<string>()
                    .ToList();
            }
            catch (Exception)
            {
                // the TweakDB not loaded (yet)
                return [];
            }

            // kept once there are some (an empty list: the TweakDB not loaded yet)
            if (records.Count > 0)
            {
                s_records = records;
            }
        }

        return records.Where(n => n.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>The item record named after a word: Items.{word}..., the shortest name first (Items.cigarette_i_stick).</summary>
    private static string? ItemRecordNamed(string word)
    {
        return Records("Items.")
            .Where(n => n.StartsWith($"Items.{word}", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Length)
            .ThenBy(n => n, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>The props this file's animations hold, from their own equip actions, the workspots and the scenes that
    /// play them, entered in the empty Props box.</summary>
    private async Task FindWorkspotPropsAsync()
    {
        if (PropMeshes.Trim().Length > 0 || Clips.Count == 0)
        {
            return;
        }

        var items = Clips.SelectMany(c => c.PropChanges)
            .Select(c => c.ItemId)
            .Where(i => !string.IsNullOrEmpty(i) && i != "None")
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var records = Clips.SelectMany(c => c.PropChanges)
            .Select(c => c.ItemRecord)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // prop entries ("path" or "path @ bone") and where each came from
        var props = new List<string>();
        var sources = new List<string>();
        void Add(string entity, string? bone, string source)
        {
            var entry = bone is null ? entity : $"{entity} @ {bone}";
            if (!props.Contains(entry, StringComparer.OrdinalIgnoreCase))
            {
                props.Add(entry);
                sources.Add(source);
            }
        }

        // 1. the clips' own equip actions of inventory items (their slot comes from the clip)
        foreach (var record in records)
        {
            if (ItemEntity(record) is { } entity)
            {
                Add(entity, null, $"{record}: {Path.GetFileName(entity)}");
            }
            else
            {
                sources.Add($"{record}: {WhyNoEntity(record)}");
            }
        }

        (List<string> Workspots, List<string> Scenes)? users;
        try
        {
            var animsPath = Parent.RelativePath;
            users = await Task.Run(() => UserPaths(animsPath));
        }
        catch (Exception ex)
        {
            _loggerService.Warning($"Animation preview: the resources database could not be searched ({ex.Message})");
            users = null;
        }

        if (_disposed || PropMeshes.Trim().Length > 0)
        {
            return;
        }

        var foundIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in users?.Workspots ?? [])
        {
            if (TryRead(path) is not workWorkspotResource { WorkspotTree.Chunk: { } tree })
            {
                continue;
            }

            var name = Path.GetFileName(path);
            var globals = tree.GlobalProps
                .Where(g => g.Id.GetResolvedText() is { Length: > 0 } && g.Prop.DepotPath.GetResolvedText() is { Length: > 0 })
                .GroupBy(g => g.Id.GetResolvedText()!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Prop.DepotPath.GetResolvedText()!, StringComparer.OrdinalIgnoreCase);

            // 2. the global props the clips' equip actions name (their slot comes from the clip)
            foreach (var id in items)
            {
                if (globals.TryGetValue(id, out var entity) && foundIds.Add(id))
                {
                    Add(entity, null, $"{id}: {Path.GetFileName(entity)} (from {name})");
                }
            }

            // 3. what the workspot puts in the hand when it starts (its initial actions): held all along
            foreach (var action in tree.InitialActions.Select(h => h.Chunk))
            {
                switch (action)
                {
                    case workEquipItemToSlotAction a when Record(a.Item) is { } record:
                        if (ItemEntity(record) is { } item)
                        {
                            Add(item, SlotBone(a.ItemSlot), $"{record}: {Path.GetFileName(item)} (initial action of {name})");
                        }
                        else
                        {
                            sources.Add($"{record} (initial action of {name}): {WhyNoEntity(record)}");
                        }

                        break;
                    case workEquipPropToSlotAction a when a.ItemId.GetResolvedText() is { } id && globals.TryGetValue(id, out var prop):
                        Add(prop, SlotBone(a.ItemSlot), $"{id}: {Path.GetFileName(prop)} (initial action of {name})");
                        break;
                }
            }
        }

        // 4. the props a scene attaches to the performers that play these clips
        var clipNames = Clips.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in users?.Scenes ?? [])
        {
            if (TryRead(path) is scnSceneResource scene)
            {
                List<(string Record, string? Bone)> attached;
                try
                {
                    attached = ScenePropsOf(scene, clipNames);
                }
                catch (Exception ex)
                {
                    _loggerService.Warning($"Animation preview: the props of {path} could not be read ({ex.Message})");
                    continue;
                }

                foreach (var (record, bone) in attached)
                {
                    if (ItemEntity(record) is { } entity)
                    {
                        Add(entity, bone, $"{record}: {Path.GetFileName(entity)} (attached in {Path.GetFileName(path)})");
                    }
                }
            }
        }

        var missing = items.Where(i => !foundIds.Contains(i)).ToList();
        if (missing.Count > 0 && props.Count == 0)
        {
            sources.Add($"{string.Join(", ", missing)}: no workspot playing this file has it as a prop");
        }

        // 5. nothing found (crowd locomotion: the crowd system hands out the item): a guess from the animset's tags,
        // "cigarette" -> the item record named after it
        if (props.Count == 0)
        {
            foreach (var tag in _animSet.Tags.Tags.Select(t => t.GetResolvedText()).OfType<string>())
            {
                if (s_genericTags.Contains(tag) || ItemRecordNamed(tag) is not { } record || ItemEntity(record) is not { } entity)
                {
                    continue;
                }

                Add(entity, null, $"{record}: {Path.GetFileName(entity)} (a guess from the animset's tag \"{tag}\")");
                break;
            }
        }

        // 6. still nothing, and the animations hold a weapon (2h_rifle, pistol...): the character's own weapon, as a
        // quest's "primary weapon" node equips it: Character.<name>.primaryEquipment -> its items
        if (props.Count == 0 && HoldsWeapon() && CharacterName() is { } character)
        {
            foreach (var (record, weapon) in CharacterWeapons(character))
            {
                if (ItemEntity(weapon) is { } entity)
                {
                    Add(entity, null, $"{weapon}: {Path.GetFileName(entity)} (a guess: {record}'s weapon)");
                    break;
                }
            }
        }

        PropsSource = string.Join("; ", sources);
        if (props.Count > 0 && PropMeshes.Trim().Length == 0)
        {
            PropMeshes = string.Join("; ", props);
        }
    }

    /// <summary>
    /// A scene's props attached (AttachPropToPerformer) to a performer that plays one of the clips: their prop record
    /// (specPropRecordId) and the slot's bone, the one used most for each record.
    /// </summary>
    private static List<(string Record, string? Bone)> ScenePropsOf(scnSceneResource scene, HashSet<string> clipNames)
    {
        var events = (scene.SceneGraph.Chunk?.Graph.Select(h => h.Chunk) ?? [])
            .OfType<scnSectionNode>()
            .SelectMany(n => n.Events.Select(e => e.Chunk))
            .ToList();

        var performers = events.OfType<scnPlaySkAnimEvent>()
            .Where(e => e.AnimName.Chunk?.Unk1.Any(n => n.GetResolvedText() is { } name && clipNames.Contains(name)) == true)
            .Select(e => (uint)e.Performer.Id)
            .ToHashSet();
        if (performers.Count == 0)
        {
            return [];
        }

        var records = scene.Props
            .Where(p => Record(p.SpecPropRecordId) is not null)
            .ToDictionary(p => (uint)p.PropId.Id, p => Record(p.SpecPropRecordId)!);

        return events.OfType<scneventsAttachPropToPerformer>()
            .Where(e => performers.Contains((uint)e.PerformerId.Id) && records.ContainsKey((uint)e.PropId.Id))
            .Select(e => (Record: records[(uint)e.PropId.Id], Bone: SlotBone(e.Slot.GetResolvedText())))
            .GroupBy(a => a.Record, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.GroupBy(a => a.Bone).OrderByDescending(b => b.Count()).First().Key))
            .ToList();
    }

    /// <summary>The .workspot and .scene files that use the .anims file; null without the database.</summary>
    private (List<string> Workspots, List<string> Scenes)? UserPaths(string animsPath)
    {
        using var db = new RedDBContext();
        if (!File.Exists(db.DbPath) || db.Files is null)
        {
            return null;
        }

        ulong animsHash = (ResourcePath)animsPath;
        var paths = db.Files.Include("Uses")
            .Where(f => f.Uses != null && f.Uses.Any(u => u.Hash == animsHash))
            .Select(f => f.Hash)
            .ToList()
            .Select(hash => _archiveManager.Lookup(hash, ArchiveManagerScope.Everywhere))
            .Where(f => f.HasValue)
            .Select(f => f.Value.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (
            paths.Where(p => p.EndsWith(".workspot", StringComparison.OrdinalIgnoreCase)).Take(MaxWorkspots).ToList(),
            paths.Where(p => p.EndsWith(".scene", StringComparison.OrdinalIgnoreCase)).Take(MaxWorkspots).ToList());
    }

    /// <summary>A file's root, null when it cannot be read.</summary>
    private RedBaseClass? TryRead(string path)
    {
        try
        {
            return Parent.GetFileFromDepotPathOrCache(path)?.RootChunk;
        }
        catch (Exception ex)
        {
            _loggerService.Warning($"Animation preview: {path} could not be read ({ex.Message})");
            return null;
        }
    }

    private static readonly string[] s_weaponWords =
        ["rifle", "sniper", "pistol", "handgun", "revolver", "shotgun", "smg", "gun", "weapon", "katana", "blade", "knife"];

    /// <summary>Whether the file's or its animations' names say a weapon is held.</summary>
    private bool HoldsWeapon() =>
        Clips.Select(c => c.Name).Append(Path.GetFileNameWithoutExtension(Parent.RelativePath))
            .Any(n => s_weaponWords.Any(w => n.Contains(w, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The character the file animates: the folder after main_characters (…\main_characters\panam\…), else the
    /// first part of an animation's name (panam__stand__2h_rifle__01).
    /// </summary>
    private string? CharacterName()
    {
        var folders = Parent.RelativePath.Split('\\');
        var index = Array.FindIndex(folders, f => f.Equals("main_characters", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < folders.Length - 1)
        {
            return folders[index + 1];
        }

        return Clips.Select(c => c.Name.Split("__")[0])
            .FirstOrDefault(n => n.Length > 2 && !n.Contains('_') && n != "synced");
    }

    /// <summary>A character record's weapons: Character.{name} (any case), its primary then secondary equipment's items.</summary>
    private static IEnumerable<(string Record, string Weapon)> CharacterWeapons(string name)
    {
        var record = Records("Character.").FirstOrDefault(r => r.Equals($"Character.{name}", StringComparison.OrdinalIgnoreCase));
        if (record is null)
        {
            yield break;
        }

        foreach (var equipment in new[] { "primaryEquipment", "secondaryEquipment" })
        {
            if (Flat($"{record}.{equipment}") is TweakDBID group && Record(group) is { } groupName)
            {
                foreach (var item in EquipmentItems(groupName, 0))
                {
                    yield return (record, item);
                }
            }
        }
    }

    /// <summary>The items of an equipment group or item record (NPCEquipmentGroup.equipmentItems, NPCEquipmentItem.item).</summary>
    private static IEnumerable<string> EquipmentItems(string record, int depth)
    {
        if (depth > 3)
        {
            yield break;
        }

        if (Flat($"{record}.item") is TweakDBID item && Record(item) is { } itemName)
        {
            yield return itemName;
        }

        if (Flat($"{record}.equipmentItems") is IEnumerable<TweakDBID> children)
        {
            foreach (var child in children.Select(Record).OfType<string>())
            {
                foreach (var found in EquipmentItems(child, depth + 1))
                {
                    yield return found;
                }
            }
        }
    }

    private static IRedType? Flat(string path)
    {
        try
        {
            return TweakDBService.GetFlat(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Why an item record gave no .ent, for the Props note.</summary>
    private string WhyNoEntity(string record)
    {
        try
        {
            if (TweakDBService.GetRecord(record) is null)
            {
                return "not in the TweakDB (not loaded yet? open the Tweak Browser once)";
            }

            return TweakDBService.GetFlat($"{record}.entityName") is CName name && name.GetResolvedText() is { Length: > 0 } entityName
                ? $"its entity name {entityName} is in no entity factory"
                : "it has no entityTemplatePath nor entityName";
        }
        catch (Exception ex)
        {
            return $"the TweakDB could not be read ({ex.Message})";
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

            // an item's looks: its appearance resource (a weapon: entityName is the bare weapon_root, its looks are
            // w_rifle_sniper__techtronika_grad__base1.ent), in the factories or by its file name
            if (TweakDBService.GetFlat($"{record}.appearanceResourceName") is CName looks &&
                looks.GetResolvedText() is { Length: > 0 } looksName && looksName != "None" &&
                (FactoryEntities().GetValueOrDefault(looksName) ?? EntityNamed(looksName)) is { } looksPath)
            {
                return looksPath;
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

    /// <summary>The game's .ent files by name (without the extension), listed once.</summary>
    private static Dictionary<string, string>? s_entitiesByName;

    /// <summary>The game's .ent file of that name, if there is one.</summary>
    private string? EntityNamed(string name)
    {
        if (s_entitiesByName is null)
        {
            try
            {
                if (_archiveManager.GetGroupedFiles(ArchiveManagerScope.Basegame).TryGetValue(".ent", out var files))
                {
                    var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in files)
                    {
                        byName.TryAdd(Path.GetFileNameWithoutExtension(file.FileName), file.FileName);
                    }

                    s_entitiesByName = byName;
                }
            }
            catch (Exception ex)
            {
                _loggerService.Warning($"Animation preview: the game's .ent files could not be listed ({ex.Message})");
                return null;
            }
        }

        return s_entitiesByName?.GetValueOrDefault(name);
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

        // the factories: the ones factories.csv lists, and every .csv in a factories folder (base, ep1)
        var factories = new List<string>();
        if (Parent.GetFileFromDepotPathOrCache(FactoriesList)?.RootChunk is C2dArray list)
        {
            factories.AddRange(list.Data
                .SelectMany(row => row.Select(cell => cell.ToString()))
                .Where(cell => cell.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)));
        }

        try
        {
            if (_archiveManager.GetGroupedFiles(ArchiveManagerScope.Basegame).TryGetValue(".csv", out var csvFiles))
            {
                factories.AddRange(csvFiles
                    .Select(f => f.FileName)
                    .Where(f => f.Contains(@"\factories\", StringComparison.OrdinalIgnoreCase)));
            }
        }
        catch (Exception ex)
        {
            _loggerService.Warning($"Animation preview: the entity factories could not be listed ({ex.Message})");
        }

        foreach (var factory in factories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            C2dArray? table = null;
            try
            {
                table = Parent.GetFileFromDepotPathOrCache(factory)?.RootChunk as C2dArray;
            }
            catch (Exception)
            {
                // not a readable table: skipped
            }

            if (table is null)
            {
                continue;
            }

            foreach (var row in table.Data)
            {
                var cells = row.Select(cell => cell.ToString()).ToList();
                var ent = cells.FirstOrDefault(c => c.EndsWith(".ent", StringComparison.OrdinalIgnoreCase));
                if (ent is not null && cells.Count > 0 && cells[0].Length > 0)
                {
                    entities.TryAdd(cells[0], ent);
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
}
