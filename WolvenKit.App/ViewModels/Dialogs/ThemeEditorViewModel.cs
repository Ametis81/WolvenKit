using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Services.Themes;

namespace WolvenKit.App.ViewModels.Dialogs;

/// <summary>How many colors the theme editor lists.</summary>
public enum ThemeEditorLevel
{
    /// <summary>The main colors; everything else follows them.</summary>
    Simple,

    /// <summary>All WolvenKit colors, grouped by area.</summary>
    Advanced,

    /// <summary>Also graph node colors, gray shades and library (Syncfusion, HandyControl) keys.</summary>
    All
}

/// <summary>
/// One color row in the theme editor.
/// </summary>
public partial class ThemeColorEntryViewModel : ObservableObject
{
    public ThemeColorEntryViewModel(ThemeKeyEntry entry, Color inherited, Color current, string? basicName = null)
    {
        Key = entry.Key;
        IsBasic = basicName is not null;
        DisplayName = basicName ?? entry.DisplayName;
        Group = IsBasic ? ThemeEditorViewModel.BasicGroup : entry.Group;
        IsExpert = !IsBasic && ThemeEditorViewModel.IsExpertGroup(entry.Group);
        var linked = ThemeService.GetLinkedSource(entry.Key);
        Description = (entry.Description ?? "") + (linked is null ? "" : $"{(entry.Description is null ? "" : " · ")}follows {linked} unless set");
        InheritedColor = inherited;
        Color = current;
    }

    public string Key { get; }

    public string DisplayName { get; }

    public string Group { get; }

    /// <summary>Where the color is used (from theme-keys.json); empty if unknown.</summary>
    public string Description { get; }

    public bool HasDescription => Description.Length > 0;

    public string ToolTip => HasDescription ? $"{Key}\n{Description}" : Key;

    /// <summary>One of the main colors shown in the simple view of the editor.</summary>
    public bool IsBasic { get; }

    /// <summary>Only listed with <see cref="ThemeEditorLevel.All"/> (node colors, gray shades, library keys).</summary>
    public bool IsExpert { get; }

    /// <summary>Value coming from the base theme (or the WolvenKit defaults).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverridden))]
    private Color _inheritedColor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverridden))]
    [NotifyPropertyChangedFor(nameof(Hex))]
    private Color _color;

    // An explicit value equal to the parent must survive a later change of parent.
    internal bool HasStoredValue { get; set; }

    public bool IsOverridden => HasStoredValue || Color != InheritedColor;

    public string Hex
    {
        get => ThemeService.ToHex(Color);
        set
        {
            if (ThemeService.TryParseColor(value) is { } color)
            {
                Color = color;
            }
            else
            {
                OnPropertyChanged(); // revert the text box
            }
        }
    }

    [ObservableProperty]
    private string _origin = "Default";

    [ObservableProperty]
    private string _effectiveHex = "";

    [NotifyPropertyChangedFor(nameof(ModeAction))]
    [NotifyPropertyChangedFor(nameof(ModeHint))]
    [ObservableProperty]
    private bool _manual;

    public string ModeAction => Manual ? "Auto" : "Pin";
    public string ModeHint => Manual ? "Remove the override and follow the base theme or calculation"
        : "Store this value even if its source changes";

    [RelayCommand]
    private void ToggleMode()
    {
        if (IsOverridden)
        {
            Reset();
            return;
        }

        HasStoredValue = true;
        OnPropertyChanged(nameof(IsOverridden));
        OnPropertyChanged(nameof(Color));
    }

    [RelayCommand]
    internal void Reset()
    {
        var notify = HasStoredValue && Color == InheritedColor;
        HasStoredValue = false;
        Color = InheritedColor;
        if (notify)
        {
            OnPropertyChanged(nameof(IsOverridden));
            OnPropertyChanged(nameof(Color));
        }
    }
}

/// <summary>
/// Edits a copy of a theme. Built-in themes are never modified: editing one creates a new user theme based on it.
/// </summary>
public partial class ThemeEditorViewModel : ObservableObject
{
    public const string BasicGroup = "Main colors";

    /// <summary>
    /// Colors of the simple view, in display order, with names a theme author understands.
    /// Dark / translucent variants, duplicates and text on colored surfaces follow these (see ThemeService).
    /// </summary>
    private static readonly (string Key, string Name)[] s_basicColors =
    [
        ("ContentBackground", "Background"),
        ("ContentBackgroundAlt2", "Panels"),
        ("ContentBackgroundAlt3", "Raised surfaces"),
        ("ContentBackgroundAlt4", "Hover / selection"),
        ("BorderAlt", "Borders"),
        ("ContentForeground", "Text"),
        ("ForegroundColor_Grey1", "Secondary text"),
        ("BackgroundColor_Control", "Input fields"),
        ("WolvenKitStatusBarReady", "Status bar"),
        ("WolvenKitProjectSource", "Project Explorer: SOURCE"),
        ("WolvenKitProjectResources", "Project Explorer: RESOURCES"),
        ("WolvenKitRedColor", "Errors (red)"),
        ("WolvenKitYellowColor", "Warnings (yellow)"),
        ("WolvenKitGreenColor", "Success (green)"),
    ];

    /// <summary>Groups only listed with <see cref="ThemeEditorLevel.All"/>.</summary>
    private static readonly HashSet<string> s_expertGroups = new(StringComparer.Ordinal)
    {
        "Quest nodes", "Scene nodes", "Grays", "HandyControl", "Surfaces"
    };

    public static bool IsExpertGroup(string group) => s_expertGroups.Contains(group);

    public IReadOnlyList<ThemeEditorLevel> Levels { get; } = Enum.GetValues<ThemeEditorLevel>();

    private readonly IThemeService _themeService;

    private bool _deferPaletteUpdates;

    /// <summary>Name of the stored theme this editor overwrites; null for a new theme.</summary>
    private string? _storedName;

    private Color _inheritedAccent;

    /// <summary>Not editable in the UI yet; kept so saving doesn't drop it.</summary>
    private readonly bool? _deriveNeutralColors;
    private readonly Dictionary<string, string> _unlistedColors = new(StringComparer.Ordinal);
    private bool _storedAccent;
    private bool _storedAccentForeground;
    private Color _inheritedAccentForeground;

    public ThemeEditorViewModel(IThemeService themeService, ThemeDto source)
    {
        _themeService = themeService;
        _deferPaletteUpdates = true;
        _deriveNeutralColors = source.IsBuiltIn ? null : source.DeriveNeutralColors;

        IsNewTheme = source.IsBuiltIn;
        SourceName = source.Name;

        if (source.IsBuiltIn)
        {
            Name = themeService.GetUniqueName($"{source.Name} (copy)");
            BasedOn = source.Name;
        }
        else
        {
            foreach (var (key, value) in source.Colors)
            {
                if (key is not ("WolvenKitAccent" or "WolvenKitAccentForeground"))
                {
                    _unlistedColors[key] = value;
                }
            }
            _storedName = source.Name;
            Name = source.Name;
            BasedOn = source.BasedOn ?? IThemeService.DefaultThemeName;
            Author = source.Author;
            Description = source.Description;
        }

        var baseTheme = GetBaseTheme();
        _inheritedAccent = baseTheme is null ? IThemeService.DefaultAccent : themeService.ResolveAccent(baseTheme);

        var ownAccent = source.IsBuiltIn ? null : ThemeService.OwnAccent(source);
        var ownAccentForeground = source.IsBuiltIn ? null : ThemeService.OwnAccentForeground(source);
        _storedAccent = ownAccent.HasValue;
        _storedAccentForeground = ownAccentForeground.HasValue;
        Accent = ownAccent ?? _inheritedAccent;
        _inheritedAccentForeground = InheritedAccentForegroundFor(baseTheme, Accent);
        AccentForeground = ownAccentForeground ?? _inheritedAccentForeground;

        var basicOrder = s_basicColors.Select((b, i) => (b.Key, b.Name, i)).ToDictionary(b => b.Key, b => (b.Name, Index: b.i), StringComparer.Ordinal);

        // main colors first, so their group is shown on top
        foreach (var entry in themeService.Catalog.Entries
                     .OrderBy(e => basicOrder.TryGetValue(e.Key, out var b) ? b.Index : int.MaxValue))
        {
            // The dedicated accent pickers own both legacy aliases.
            if (entry.Key is "WolvenKitAccent" or "WolvenKitAccentForeground" ||
                themeService.GetDefaultColor(entry.Key) is not { } defaultColor)
            {
                continue; // resource does not exist in this build
            }

            // RefreshInheritedColors resolves the entire draft once after all rows exist.
            var own = !source.IsBuiltIn && source.Colors.TryGetValue(entry.Key, out var hex) ? ThemeService.TryParseColor(hex) : null;

            var vm = new ThemeColorEntryViewModel(entry, defaultColor, own ?? defaultColor,
                basicOrder.TryGetValue(entry.Key, out var basic) ? basic.Name : null);
            vm.HasStoredValue = own.HasValue;
            _unlistedColors.Remove(entry.Key);
            vm.PropertyChanged += OnEntryChanged;
            Entries.Add(vm);
        }

        // ordered like the theme lists: default theme first
        BaseThemeNames = themeService.Themes
            .Where(t => !IsSelfOrDescendant(t))
            .Select(t => t.Name)
            .ToList();

        RefreshInheritedColors();

        _deferPaletteUpdates = false;
        UpdateContrastWarning();
    }

    public event EventHandler? PaletteChanged;

    public ObservableCollection<ThemeColorEntryViewModel> Entries { get; } = [];

    public IReadOnlyList<string> BaseThemeNames { get; }

    /// <summary>true when the editor was opened on a built-in theme and will create a copy.</summary>
    public bool IsNewTheme { get; private set; }

    public string SourceName { get; }

    public string Title => IsNewTheme ? $"New theme based on \"{SourceName}\"" : $"Edit theme \"{_storedName}\"";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationError))]
    private string _name = "";

    [ObservableProperty]
    private string? _author;

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private string _basedOn = IThemeService.DefaultThemeName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccentOverridden))]
    private Color _accent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccentForegroundOverridden))]
    private Color _accentForeground;

    /// <summary>Also apply the edited palette to the whole application while editing.</summary>
    [ObservableProperty]
    private bool _previewInApp;

    [ObservableProperty]
    private string? _filterText;

    [ObservableProperty]
    private bool _showOnlyOverridden;

    /// <summary>How many colors are listed (searching always looks through all of them).</summary>
    [ObservableProperty]
    private ThemeEditorLevel _level;

    [ObservableProperty]
    private bool _isDirty;

    public bool IsAccentOverridden => _storedAccent || Accent != _inheritedAccent;

    public bool IsAccentForegroundOverridden => _storedAccentForeground || AccentForeground != _inheritedAccentForeground;

    public int OverriddenCount => Entries.Count(e => e.IsOverridden)
        + (IsAccentOverridden ? 1 : 0) + (IsAccentForegroundOverridden ? 1 : 0);

    public string AccentAction => IsAccentOverridden ? "Auto" : "Pin";
    public string AccentForegroundAction => IsAccentForegroundOverridden ? "Auto" : "Pin";

    [RelayCommand]
    private void ToggleAccent()
    {
        if (IsAccentOverridden)
        {
            ResetAccent();
            return;
        }
        _storedAccent = true;
        OnPropertyChanged(nameof(IsAccentOverridden));
        RefreshInheritedColors();
        RaisePaletteChanged();
    }

    [RelayCommand]
    private void ToggleAccentForeground()
    {
        if (IsAccentForegroundOverridden)
        {
            ResetAccentForeground();
            return;
        }
        _storedAccentForeground = true;
        OnPropertyChanged(nameof(IsAccentForegroundOverridden));
        RefreshInheritedColors();
        RaisePaletteChanged();
    }

    /// <summary>Text/background pairs that are hard to read (WCAG contrast ratio), or null.</summary>
    [ObservableProperty]
    private string? _contrastWarning;

    /// <summary>(label, text color key, background color key, minimum ratio)</summary>
    private static readonly (string Label, string Foreground, string Background, double Minimum)[] s_contrastPairs =
    [
        ("text on background", "ContentForeground", "ContentBackground", 4.5),
        ("text on panels", "ForegroundColor", "ContentBackgroundAlt2", 4.5),
        ("text on controls", "ForegroundColor", "BackgroundColor_Control", 4.5),
        ("text on hovered tabs", "WolvenKitAccentShadowForeground", "WolvenKitAccentShadow", 4.5),
        ("active panel title", "WolvenKitPanelHeaderSelectedForeground", "WolvenKitPanelHeaderSelected", 4.5),
        ("unchanged property", "ForegroundColor_Grey_Dark", "ContentBackground", 4.5),
        ("selected property", "ForegroundColor_Grey_Dark", "WolvenKitListSelection", 4.5),
        ("type name", "WolvenKitTanColor", "ContentBackground", 4.5),
        ("selected type name", "WolvenKitTanColor", "WolvenKitListSelection", 4.5),
        ("log message", "WolvenKitLogText", "WolvenKitPanelLogBackground", 4.5),
        ("log debug", "WolvenKitPurpleColor", "WolvenKitPanelLogBackground", 4.5),
        ("log warning", "WolvenKitYellowColor", "WolvenKitPanelLogBackground", 4.5),
        ("log error", "WolvenKitLogError", "WolvenKitPanelLogBackground", 4.5),
        ("log success", "WolvenKitGreenColor", "WolvenKitPanelLogBackground", 4.5),
        ("text on accent", "WolvenKitAccentForeground", "WolvenKitAccent", 3),
    ];

    public sealed record ContrastCheck(string Label, string Keys, Color TextColor, Color Surface, double Ratio, double Minimum)
    {
        public bool IsLow => Ratio < Minimum;
        public string Result => $"{(IsLow ? "Low" : "OK")}  {Ratio:0.00}:1";
    }

    [ObservableProperty]
    private IReadOnlyList<ContrastCheck> _contrastChecks = [];

    private void UpdateContrastWarning()
    {
        var colors = Entries.ToDictionary(e => e.Key, e => e.Color, StringComparer.Ordinal);
        colors["WolvenKitAccent"] = Accent;
        colors["WolvenKitAccentForeground"] = AccentForeground;
        var canvas = colors.GetValueOrDefault("ContentBackground", Colors.Black);
        var checks = new List<ContrastCheck>();
        foreach (var (label, foreground, background, minimum) in s_contrastPairs)
        {
            if (!colors.TryGetValue(foreground, out var fg) || !colors.TryGetValue(background, out var bg))
                continue;

            var surface = Over(bg, canvas);
            var text = Over(fg, surface);
            checks.Add(new(label, $"{foreground} / {background}", text, surface, ContrastRatio(text, surface), minimum));
        }

        ContrastChecks = checks.OrderByDescending(c => c.IsLow).ThenBy(c => c.Ratio).ToList();
        var low = checks.Count(c => c.IsLow);
        ContrastWarning = low == 0 ? null : $"Low contrast in {low} of {checks.Count} pairs. See Preview → Contrast.";
    }

    // Composite translucent colors before computing relative luminance.
    private static Color Over(Color top, Color bottom)
    {
        byte Mix(byte a, byte b) => (byte)((a * top.A + b * (255 - top.A) + 127) / 255);
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    public static double ContrastRatio(Color a, Color b) => ThemeService.ContrastRatio(a, b);

    public string? ValidationError
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                return "Enter a theme name.";
            }
            var existing = _themeService.Find(Name.Trim());
            if (existing is not null && !string.Equals(existing.Name, _storedName, StringComparison.OrdinalIgnoreCase))
            {
                return existing.IsBuiltIn
                    ? $"\"{existing.Name}\" is a built-in theme name."
                    : $"A theme named \"{existing.Name}\" already exists.";
            }
            return null;
        }
    }

    public bool Matches(ThemeColorEntryViewModel entry)
    {
        if (ShowOnlyOverridden && !entry.IsOverridden)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(FilterText))
        {
            // anything this theme already changes is always listed
            return entry.IsOverridden || Level switch
            {
                ThemeEditorLevel.Simple => entry.IsBasic,
                ThemeEditorLevel.Advanced => !entry.IsExpert,
                ThemeEditorLevel.All => true,
                _ => true
            };
        }
        var filter = FilterText.Trim();
        return entry.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
               || entry.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)
               || entry.Group.Contains(filter, StringComparison.OrdinalIgnoreCase)
               || entry.Description.Contains(filter, StringComparison.OrdinalIgnoreCase)
               || entry.Origin.Contains(filter, StringComparison.OrdinalIgnoreCase)
               || entry.Hex.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The edited theme as it would be saved: only values that differ from the base theme.</summary>
    public ThemeDto BuildDefinition() => new()
    {
        Name = Name.Trim(),
        Author = string.IsNullOrWhiteSpace(Author) ? null : Author.Trim(),
        Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
        BasedOn = BasedOn,
        Accent = IsAccentOverridden ? ThemeService.ToHex(Accent) : null,
        AccentForeground = IsAccentForegroundOverridden ? ThemeService.ToHex(AccentForeground) : null,
        DeriveNeutralColors = _deriveNeutralColors,
        Colors = BuildOverrides()
    };

    /// <summary>Saves the theme and returns the stored definition.</summary>
    public ThemeDto Save()
    {
        if (ValidationError is { } error)
        {
            throw new InvalidOperationException(error);
        }

        var saved = _themeService.Save(BuildDefinition(), _storedName);
        _storedName = saved.Name;
        IsNewTheme = false;
        IsDirty = false;
        OnPropertyChanged(nameof(Title));
        return saved;
    }

    [RelayCommand]
    private void ResetAll()
    {
        // A reset is one edit, even when hundreds of colors were pinned.
        _deferPaletteUpdates = true;
        try
        {
            foreach (var entry in Entries)
                entry.Reset();
            _storedAccent = _storedAccentForeground = false;
            Accent = _inheritedAccent;
            _inheritedAccentForeground = InheritedAccentForegroundFor(GetBaseTheme(), Accent);
            AccentForeground = _inheritedAccentForeground;
            OnPropertyChanged(nameof(IsAccentOverridden));
            OnPropertyChanged(nameof(IsAccentForegroundOverridden));
        }
        finally
        {
            _deferPaletteUpdates = false;
        }
        RefreshInheritedColors();
        RaisePaletteChanged();
    }

    [RelayCommand]
    private void ResetAccent()
    {
        _storedAccent = false;
        if (Accent == _inheritedAccent)
        {
            OnPropertyChanged(nameof(IsAccentOverridden));
            RefreshInheritedColors();
            RaisePaletteChanged();
            return;
        }
        Accent = _inheritedAccent;
    }

    [RelayCommand]
    private void ResetAccentForeground()
    {
        _storedAccentForeground = false;
        if (AccentForeground == _inheritedAccentForeground)
        {
            OnPropertyChanged(nameof(IsAccentForegroundOverridden));
            RefreshInheritedColors();
            RaisePaletteChanged();
            return;
        }
        AccentForeground = _inheritedAccentForeground;
    }

    partial void OnBasedOnChanged(string value)
    {
        if (_deferPaletteUpdates)
        {
            return;
        }

        var baseTheme = GetBaseTheme();

        var newAccent = baseTheme is null ? IThemeService.DefaultAccent : _themeService.ResolveAccent(baseTheme);
        var accentWasOverridden = IsAccentOverridden;
        var accentForegroundWasOverridden = IsAccentForegroundOverridden;
        _inheritedAccent = newAccent;
        _inheritedAccentForeground = InheritedAccentForegroundFor(baseTheme, accentWasOverridden ? Accent : newAccent);
        if (!accentWasOverridden)
        {
            Accent = newAccent;
        }
        if (!accentForegroundWasOverridden)
        {
            AccentForeground = _inheritedAccentForeground;
        }
        OnPropertyChanged(nameof(IsAccentOverridden));
        OnPropertyChanged(nameof(IsAccentForegroundOverridden));

        RefreshInheritedColors();
        RaisePaletteChanged();
    }

    private bool _isRefreshing;

    [ObservableProperty]
    private string _accentInfo = "";

    [ObservableProperty]
    private string _accentForegroundInfo = "";

    private void RefreshInheritedColors()
    {
        var baseTheme = GetBaseTheme();
        var baseColors = baseTheme is null || !Entries.Any(e => e.IsOverridden)
            ? null : _themeService.ResolveEffectiveColors(baseTheme);
        var currentColors = _themeService.ResolveEditorColors(BuildDefinition());
        OnPropertyChanged(nameof(AccentAction));
        OnPropertyChanged(nameof(AccentForegroundAction));
        AccentInfo = $"{ThemeService.ToHex(Accent)} · {currentColors["WolvenKitAccent"].Source}";
        AccentForegroundInfo = $"{ThemeService.ToHex(AccentForeground)} · {currentColors["WolvenKitAccentForeground"].Source}";

        _isRefreshing = true;
        try
        {
            foreach (var entry in Entries)
            {
                var fallback = _themeService.GetDefaultColor(entry.Key) ?? entry.InheritedColor;
                var resolved = currentColors[entry.Key];
                entry.Origin = resolved.Source;
                entry.EffectiveHex = ThemeService.ToHex(resolved.Color);
                // Keep an edited value pinned even when a new base happens to match it.
                entry.HasStoredValue = entry.IsOverridden;
                entry.Manual = entry.IsOverridden;
                if (entry.IsOverridden)
                {
                    entry.InheritedColor = baseColors is not null && baseColors.TryGetValue(entry.Key, out var b) ? b : fallback;
                }
                else
                {
                    var effective = resolved.Color;
                    entry.InheritedColor = effective;
                    entry.Color = effective;
                }
            }
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    partial void OnAccentChanged(Color value)
    {
        if (!_deferPaletteUpdates)
        {
            // A text color this theme does not set follows the accent, as when the theme is applied:
            // white, or black on a light accent.
            var followsAccent = !IsAccentForegroundOverridden;
            _inheritedAccentForeground = InheritedAccentForegroundFor(GetBaseTheme(), value);
            if (followsAccent)
            {
                AccentForeground = _inheritedAccentForeground;
            }
            OnPropertyChanged(nameof(IsAccentForegroundOverridden));
            RefreshInheritedColors();
        }
        RaisePaletteChanged();
    }

    /// <summary>
    /// Text on the accent when this theme sets none: the one of the base theme, else readable on
    /// <paramref name="accent"/> (see <see cref="ThemeService.ReadableTextOn"/>).
    /// </summary>
    private Color InheritedAccentForegroundFor(ThemeDto? baseTheme, Color accent) =>
        (baseTheme is null ? null : _themeService.ResolveAccentForeground(baseTheme)) ?? ThemeService.ReadableTextOn(accent);

    partial void OnAccentForegroundChanged(Color value)
    {
        if (!_deferPaletteUpdates)
            RefreshInheritedColors();
        RaisePaletteChanged();
    }

    partial void OnNameChanged(string value) => MarkDirty();

    partial void OnAuthorChanged(string? value) => MarkDirty();

    partial void OnDescriptionChanged(string? value) => MarkDirty();

    private Dictionary<string, string> BuildOverrides()
    {
        var colors = new Dictionary<string, string>(_unlistedColors, StringComparer.Ordinal);
        foreach (var entry in Entries.Where(e => e.IsOverridden))
        {
            colors[entry.Key] = ThemeService.ToHex(entry.Color);
        }
        return colors;
    }

    private void MarkDirty()
    {
        if (!_deferPaletteUpdates)
        {
            IsDirty = true;
        }
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThemeColorEntryViewModel.Color) && !_isRefreshing)
        {
            if (!_deferPaletteUpdates)
            {
                RefreshInheritedColors();
            }
            RaisePaletteChanged();
        }
    }

    private void RaisePaletteChanged()
    {
        if (_deferPaletteUpdates)
        {
            return;
        }

        IsDirty = true;
        OnPropertyChanged(nameof(OverriddenCount));
        UpdateContrastWarning();
        PaletteChanged?.Invoke(this, EventArgs.Empty);
    }

    private ThemeDto? GetBaseTheme() => _themeService.Find(BasedOn);

    /// <summary>A theme can't be based on itself or on a theme that inherits from it.</summary>
    private bool IsSelfOrDescendant(ThemeDto theme)
    {
        if (_storedName is null)
        {
            return false;
        }
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var t = theme; t is not null && visited.Add(t.Name); t = _themeService.Find(t.BasedOn))
        {
            if (string.Equals(t.Name, _storedName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
