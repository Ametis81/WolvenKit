using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace WolvenKit.App.Helpers;

public sealed record JournalField(string Key, string Value)
{
    public string DisplayValue => Key is "description" or "text" or "title" or "name"
        ? Value.Replace(@"\r\n", "\n").Replace(@"\n", "\n").Replace(@"\r", "\n")
        : Value;

    public bool CanSearchTweaks => Key is "avatarID" or "recommendedLevelID" or "districtID"
        && !string.IsNullOrWhiteSpace(Value) && Value is not ("[No String]" or "[No ID]" or "None" or "0");
}

public sealed class JournalRecord
{
    public string Id { get; }
    public string Path { get; }
    public uint Hash { get; }
    public string ClassName { get; }
    public string Label { get; }
    public bool Expansion { get; }
    public string Category { get; }
    public JournalRecord? Parent { get; }
    public JournalRecord[] Children { get; }
    public IReadOnlyDictionary<string, JsonElement> Fields { get; }
    private readonly string _search;

    internal JournalRecord(JsonElement item, JournalRecord? parent, List<JournalRecord> index)
    {
        Parent = parent;
        var fields = item.EnumerateObject().Where(p => p.Name != "entries")
            .ToDictionary(p => p.Name, p => p.Value);
        Fields = fields;
        string Required(string key) => fields.TryGetValue(key, out var value) && value.GetString() is string text
            ? text : throw new InvalidDataException($"Missing journal field '{key}'.");
        Id = Required("id");
        Path = Required("path");
        ClassName = Required("className");
        if (!fields.TryGetValue("hash", out var hash) || !hash.TryGetUInt32(out var number))
        {
            throw new InvalidDataException($"Invalid hash in {Path}.");
        }
        Hash = number;
        Expansion = parent?.Expansion ?? Path.StartsWith("ep1/", StringComparison.OrdinalIgnoreCase);
        Category = parent?.Category ?? Id;
        var title = new[] { "title", "name", "text", "description", "editorName" }
            .Select(key => fields.TryGetValue(key, out var v) ? v.ToString() : null)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s) && s != "[No String]") ?? Id;
        Label = parent == null ? $"{Id} · {(Expansion ? "Phantom Liberty" : "Base game")}" :
            title.Length > 100 ? title[..100] + "…" : title;
        _search = string.Join("\n", fields.Values.Select(v => v.ToString()));
        index.Add(this);
        Children = item.TryGetProperty("entries", out var children)
            ? children.EnumerateArray().Select(child => new JournalRecord(child, this, index)).ToArray()
            : Array.Empty<JournalRecord>();
    }

    public bool Matches(string query, string? category, string? type, bool? expansion) =>
        (category == null || category == Category) && (expansion == null || expansion == Expansion)
        && (type == null || type == ClassName) && _search.Contains(query, StringComparison.OrdinalIgnoreCase);
}

public sealed class JournalCatalog
{
    public List<JournalRecord> Roots { get; } = new();
    public List<JournalRecord> Records { get; } = new();

    internal static readonly string[] Categories = ["quests", "contacts", "onscreens"];

    public static JournalCatalog Load(string directory, bool requireAll = false)
    {
        var catalog = new JournalCatalog();
        foreach (var name in Categories)
        {
            var file = Path.Combine(directory, name + ".json");
            if (!File.Exists(file))
            {
                if (requireAll) throw new InvalidDataException($"Missing {name}.json.");
                continue;
            }
            using var stream = File.OpenRead(file);
            var roots = JsonSerializer.Deserialize<JsonElement>(stream);
            if (requireAll && roots.GetArrayLength() == 0) throw new InvalidDataException($"Empty {name}.json.");
            foreach (var root in roots.EnumerateArray())
            {
                var record = new JournalRecord(root, null, catalog.Records);
                if (requireAll && record.Path != name && record.Path != "ep1/" + name)
                {
                    throw new InvalidDataException($"Unexpected root in {name}.json.");
                }
                catalog.Roots.Add(record);
            }
        }
        if (catalog.Roots.Count == 0)
        {
            throw new InvalidDataException("Select a folder containing quests.json, contacts.json or onscreens.json.");
        }
        return catalog;
    }
}
