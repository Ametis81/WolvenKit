using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Moq;
using WolvenKit.App.Services;
using WolvenKit.App.Services.Themes;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Core.Interfaces;
using Xunit;

namespace Wolvenkit.Test.App.Services;

/// <summary>
/// Theme logic that doesn't need a running WPF application: loading, inheritance (basedOn), persistence,
/// import/export, fallbacks, the neutral color mapping and contrast checks.
/// Every test works on its own temporary themes folder.
/// </summary>
public class ThemeServiceTests
{
    private const string NightCity = "Night City Cyan";

    #region helpers

    private sealed class Fixture : IDisposable
    {
        private string? _activeTheme;

        public Fixture(string? activeTheme = null, string? legacyAccent = null, Action<string>? seed = null)
        {
            Directory = Path.Combine(Path.GetTempPath(), "wk-themes-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            seed?.Invoke(Directory);

            _activeTheme = activeTheme;
            Settings = new Mock<ISettingsManager>();
            Settings.SetupGet(s => s.ActiveTheme).Returns(() => _activeTheme);
            Settings.SetupSet(s => s.ActiveTheme = It.IsAny<string?>()).Callback<string?>(value =>
            {
                _activeTheme = value;
                Settings.Raise(s => s.PropertyChanged += null, new PropertyChangedEventArgs(nameof(ISettingsManager.ActiveTheme)));
            });
            Settings.SetupProperty(s => s.ThemeAccentString, legacyAccent);

            var logger = new Mock<ILoggerService>().Object;
            Service = new ThemeService(Settings.Object, logger, new ThemeRepository(logger, Directory));
            Service.Initialize();
        }

        public string Directory { get; }

        public Mock<ISettingsManager> Settings { get; }

        public ThemeService Service { get; }

        public string? ActiveTheme => _activeTheme;

        public ThemeDto Get(string name) => Service.Find(name) ?? throw new InvalidOperationException($"theme {name} not found");

        public ThemeDto SaveNew(string name, string? basedOn, params (string Key, string Hex)[] colors) =>
            Service.Save(new ThemeDto
            {
                Name = name,
                BasedOn = basedOn,
                Colors = colors.ToDictionary(c => c.Key, c => c.Hex, StringComparer.Ordinal)
            });

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, true);
            }
            catch (IOException)
            {
                // best effort
            }
        }
    }

    private static void WriteTheme(string directory, string fileName, string json) =>
        File.WriteAllText(Path.Combine(directory, fileName), json);

    private static Color Hex(string hex) => ThemeService.TryParseColor(hex) ?? throw new ArgumentException(hex);

    #endregion

    #region built-in themes

    [Fact]
    public void Initialize_LoadsBuiltInThemes_DefaultFirst()
    {
        using var f = new Fixture();

        var themes = f.Service.Themes;
        Assert.True(themes.Count >= 12, $"expected the built-in themes, got {themes.Count}");
        Assert.True(themes[0].IsDefault);
        Assert.Equal(IThemeService.DefaultThemeName, themes[0].Name);
        Assert.Equal(themes.Count, themes.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void BuiltInThemes_UseOnlyKnownKeys_AndValidColors()
    {
        using var f = new Fixture();

        foreach (var theme in f.Service.Themes.Where(t => t.IsBuiltIn))
        {
            foreach (var (key, value) in theme.Colors)
            {
                Assert.True(f.Service.Catalog.Find(key) is not null, $"{theme.Name}: unknown key {key}");
                Assert.True(ThemeService.TryParseColor(value) is not null, $"{theme.Name}: invalid color {value} for {key}");
            }
            Assert.True(theme.Accent is null || ThemeService.TryParseColor(theme.Accent) is not null, $"{theme.Name}: invalid accent");
            Assert.True(theme.BasedOn is null || f.Service.Find(theme.BasedOn) is not null, $"{theme.Name}: unknown base {theme.BasedOn}");
        }
    }

    [Fact]
    public void KeyCatalog_ParsesKindAsEnum()
    {
        var catalog = ThemeKeyCatalog.LoadEmbedded();

        Assert.Equal(ThemeKeyKind.Brush, catalog.Find("WolvenKitAccent")?.Kind);
        Assert.Contains(catalog.Entries, e => e.Kind == ThemeKeyKind.Color);
    }

    [Fact]
    public void EffectiveColors_DeriveVariantsOfMainColors()
    {
        using var f = new Fixture();
        var theme = new ThemeDto
        {
            Name = "Derived",
            Colors =
            {
                ["WolvenKitRedColor"] = "#C80000",
                ["WolvenKitCyanColor"] = "#00A0C0",
                ["WolvenKitCyanShadowColor"] = "#123456",
                ["ContentForeground"] = "#202020",
                ["WolvenKitPanelHeaderSelected"] = "#F0E0E0"
            }
        };

        var colors = f.Service.ResolveEffectiveColors(theme);

        // dark and translucent variants follow the main color
        Assert.Equal(Hex("#860000"), colors["WolvenKitRedShadowColor"]);
        Assert.Equal(Color.FromArgb(0x7F, 0x86, 0x00, 0x00), colors["WolvenKitRedShadow50Color"]);
        // an explicit variant wins, and its own variants follow it
        Assert.Equal(Hex("#123456"), colors["WolvenKitCyanShadowColor"]);
        Assert.Equal(Color.FromArgb(0x7F, 0x12, 0x34, 0x56), colors["WolvenKitCyanShadow50Color"]);
        // duplicates follow
        Assert.Equal(Hex("#202020"), colors["ForegroundColor"]);
        // text on a light colored surface uses the (dark) theme text, not white
        Assert.Equal(Hex("#202020"), colors["WolvenKitPanelHeaderSelectedForeground"]);
        Assert.Equal("WolvenKitRedColor", ThemeService.GetLinkedSource("WolvenKitRedShadowColor"));
    }

    [Fact]
    public void TextOnAccentShadow_BlackOnPaleAccents_WhiteWhereReadable()
    {
        using var f = new Fixture();

        // beige accent: its dark variant is still light, white text on it is about 2.5:1
        var pale = f.Service.ResolveEffectiveColors(new ThemeDto { Name = "Pale", Accent = "#F5F5DC" });
        // cyan accent: white text on its dark variant is about 4:1, as in the built-in themes; it stays white
        var cyan = f.Service.ResolveEffectiveColors(new ThemeDto { Name = "Cyan", Accent = "#00D0E0" });

        Assert.Equal(Colors.Black, pale["WolvenKitAccentShadowForeground"]);
        Assert.Equal(Colors.White, cyan["WolvenKitAccentShadowForeground"]);
    }

    [Fact]
    public void Overrides_FlattenTranslucentSurfaces()
    {
        using var f = new Fixture();
        var theme = new ThemeDto
        {
            Name = "Translucent",
            Colors = { ["ContentBackground"] = "#801F497D", ["WolvenKitCyan50"] = "#7F52F1FF" }
        };

        var overrides = f.Service.ResolveOverrides(theme);

        // surfaces: blended over black and opaque, so they look the same everywhere
        Assert.Equal(Hex("#10253F"), overrides["ContentBackground"]);
        // intentionally translucent keys keep their alpha
        Assert.Equal(0x7F, overrides["WolvenKitCyan50"].A);
    }

    [Fact]
    public void KeyCatalog_EveryKeyHasADescription()
    {
        var catalog = ThemeKeyCatalog.LoadEmbedded();

        var missing = catalog.Entries.Where(e => string.IsNullOrWhiteSpace(e.Description)).Select(e => e.Key).ToList();

        Assert.True(missing.Count == 0, "Add descriptions in tools/themes/theme-key-descriptions.json for: " + string.Join(", ", missing));
    }

    [Fact]
    public void KeyCatalog_ContainsEveryColorOfAppStyles()
    {
        // Same rules as tools/themes/generate_theme_keys.py: Color resources and SolidColorBrush resources with
        // a literal color (brushes derived via StaticResource/DynamicResource are not keys of their own).
        var stylesPath = FindRepositoryFile(Path.Combine("WolvenKit", "Themes", "App.Styles.xaml"));
        if (stylesPath is null)
        {
            return; // not running from a source checkout
        }

        var text = File.ReadAllText(stylesPath);
        var keys = Regex.Matches(text, @"<Color\s+x:Key=""([^""]+)""\s*>[^<]+</Color>")
            .Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(text, @"<SolidColorBrush\s+x:Key=""([^""]+)""\s+Color=""([^""]+)""\s*/>")
                .Where(m => !m.Groups[2].Value.TrimStart().StartsWith('{')
                            && !m.Groups[2].Value.Trim().Equals("Transparent", StringComparison.OrdinalIgnoreCase))
                .Select(m => m.Groups[1].Value));

        var catalog = ThemeKeyCatalog.LoadEmbedded();
        var missing = keys.Where(k => catalog.Find(k) is null).Distinct().ToList();

        Assert.True(missing.Count == 0,
            "theme-keys.json is out of date, run `python tools/themes/generate_theme_keys.py`. Missing: " + string.Join(", ", missing));
    }

    private static string? FindRepositoryFile(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    [Fact]
    public void BuiltInThemes_CannotBeSavedOrDeleted()
    {
        using var f = new Fixture();
        var builtIn = f.Get(NightCity);

        Assert.Throws<InvalidOperationException>(() => f.Service.Save(builtIn));
        Assert.Throws<InvalidOperationException>(() => f.Service.Delete(builtIn));
    }

    [Fact]
    public void Duplicate_OfBuiltIn_InheritsInsteadOfCopying()
    {
        using var f = new Fixture();

        var copy = f.Service.Duplicate(f.Get(NightCity), "My cyan");

        Assert.False(copy.IsBuiltIn);
        Assert.Equal(NightCity, copy.BasedOn);
        Assert.Empty(copy.Colors);
        Assert.True(File.Exists(copy.FilePath));
        Assert.Equal(f.Service.ResolveOverrides(f.Get(NightCity)), f.Service.ResolveOverrides(copy));
    }

    #endregion

    #region listeners

    private sealed class Listener(Action? onChanged = null) : IThemeAware
    {
        public int Calls { get; private set; }

        public void OnThemeChanged()
        {
            Calls++;
            onChanged?.Invoke();
        }
    }

    [Fact]
    public void PreviewAndRevert_NotifyViewsWithoutChangingTheActiveTheme()
    {
        using var f = new Fixture();
        var original = f.Service.Current;
        var setting = f.ActiveTheme;
        var listener = new Listener();
        f.Service.Register(listener);
        var activeChanges = 0;
        f.Service.CurrentThemeChanged += (_, _) => activeChanges++;

        f.Service.ApplyResources(f.Get(NightCity));
        Assert.Equal(1, listener.Calls);
        Assert.Equal(original.Name, f.Service.Current.Name);
        Assert.Equal(setting, f.ActiveTheme);
        f.Service.ApplyResources(f.Service.Current);
        Assert.Equal(2, listener.Calls);
        Assert.Equal(0, activeChanges);

        f.Service.SetActive(NightCity);
        Assert.Equal(3, listener.Calls);
        Assert.Equal(1, activeChanges);
    }

    [Fact]
    public void Register_IsIdempotentAcrossRepeatedLoads()
    {
        using var f = new Fixture();
        var listener = new Listener();
        f.Service.Register(listener);
        f.Service.Register(listener);
        f.Service.ApplyResources(f.Get(NightCity));
        Assert.Equal(1, listener.Calls);
    }

    [Fact]
    public void RegisteredListeners_AreNotified_EvenIfOneThrows()
    {
        using var f = new Fixture();
        var failing = new Listener(() => throw new InvalidOperationException("boom"));
        var listener = new Listener();
        f.Service.Register(failing);
        f.Service.Register(listener);

        f.Service.SetActive(NightCity);

        Assert.Equal(1, failing.Calls);
        Assert.Equal(1, listener.Calls);
    }

    #endregion

    [Fact]
    public void SwatchBrushesAreFrozenAndMatchResolvedColors()
    {
        using var f = new Fixture();
        var theme = f.Get(NightCity);
        var colors = f.Service.GetSwatchColors(theme);
        var (background, accent) = f.Service.GetSwatchBrushes(theme);
        Assert.True(background.IsFrozen);
        Assert.True(accent.IsFrozen);
        Assert.Equal(colors.Background, Assert.IsType<SolidColorBrush>(background).Color);
        Assert.Equal(colors.Accent, Assert.IsType<SolidColorBrush>(accent).Color);
    }

    #region repository

    [Theory]
    [InlineData("a/b", "a_b.json")]
    [InlineData("a:b", "a_b.json")]
    [InlineData("a?b", "a_b.json")]
    [InlineData("CON", "_CON.json")]
    [InlineData("com1.test", "_com1.test.json")]
    public void Repository_UsesSafeWindowsNames(string name, string expected)
    {
        using var f = new Fixture();
        var repository = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory);
        Assert.Equal(Path.Combine(f.Directory, expected), repository.Save(new ThemeDto { Name = name }));
    }

    [Fact]
    public void Repository_AllowsMissingOptionalFields()
    {
        using var f = new Fixture();
        var repository = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory);
        var path = Path.Combine(f.Directory, "Minimal.json");
        File.WriteAllText(path, """{"name":"Minimal"}""");
        var theme = repository.Read(path);
        Assert.Null(theme.Author);
        Assert.Null(theme.Description);
        Assert.Null(theme.BasedOn);
        Assert.Null(theme.Accent);
        Assert.Null(theme.AccentForeground);
        repository.Write(theme, path);
        using var saved = JsonDocument.Parse(File.ReadAllText(path));
        Assert.False(saved.RootElement.TryGetProperty("accent", out _));
    }

    [Fact]
    public void Repository_SaveThenRead_RoundTrips_AndSanitizesFileName()
    {
        using var f = new Fixture();
        var repository = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory);
        var theme = new ThemeDto { Name = "a/b", BasedOn = NightCity, Accent = "#112233" };
        theme.Colors["ContentBackground"] = "#101010";

        var path = repository.Save(theme);
        var read = repository.Read(path);

        Assert.Equal("a_b.json", Path.GetFileName(path));
        Assert.Equal("a/b", read.Name);
        Assert.Equal(NightCity, read.BasedOn);
        Assert.Equal("#112233", read.Accent);
        Assert.Equal("#101010", read.Colors["ContentBackground"]);
        Assert.Single(repository.LoadUserThemes(), t => t.FilePath == path);
    }

    [Fact]
    public void Repository_Read_RejectsNewerFormat()
    {
        using var f = new Fixture();
        var repository = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory);
        WriteTheme(f.Directory, "future.json", $$"""{ "formatVersion": {{ThemeDto.CurrentFormatVersion + 1}}, "name": "Future" }""");

        Assert.Throws<InvalidDataException>(() => repository.Read(Path.Combine(f.Directory, "future.json")));
        Assert.Empty(repository.LoadUserThemes());
    }

    #endregion

    #region fallbacks

    [Fact]
    public void MissingActiveTheme_FallsBackToDefault()
    {
        using var f = new Fixture(activeTheme: "Does not exist");

        Assert.Equal(IThemeService.DefaultThemeName, f.Service.Current.Name);
        Assert.Equal(IThemeService.DefaultThemeName, f.ActiveTheme);
    }

    [Fact]
    public void InvalidThemeFiles_AreSkipped()
    {
        using var f = new Fixture(seed: dir =>
        {
            WriteTheme(dir, "broken.json", "{ this is not json");
            WriteTheme(dir, "future.json", """{ "formatVersion": 99, "name": "From the future", "colors": {} }""");
            WriteTheme(dir, "nocolors.json", """{ "formatVersion": 1, "name": "No colors", "colors": null }""");
        });

        Assert.Null(f.Service.Find("broken"));
        Assert.Null(f.Service.Find("From the future"));
        Assert.NotNull(f.Service.Find("No colors"));
    }

    [Fact]
    public void InvalidColorValues_AreIgnored_OthersApply()
    {
        using var f = new Fixture();
        var theme = f.SaveNew("Partly broken", null, ("ContentBackground", "#123456"), ("BorderAlt", "#ZZZZZZ"));

        var overrides = f.Service.ResolveOverrides(theme);

        Assert.Equal(Hex("#123456"), overrides["ContentBackground"]);
        Assert.False(overrides.ContainsKey("BorderAlt"));
    }

    [Fact]
    public void LegacyAccent_IsMigratedToUserTheme()
    {
        using var f = new Fixture(legacyAccent: "#FF00FF00");

        Assert.Equal("Custom (migrated accent)", f.Service.Current.Name);
        Assert.Equal(Hex("#00FF00"), f.Service.ResolveAccent(f.Service.Current));
        Assert.True(File.Exists(f.Service.Current.FilePath));
    }

    [Fact]
    public void DefaultLegacyAccent_IsNotMigrated()
    {
        using var f = new Fixture(legacyAccent: "#FFDF2935");

        Assert.Equal(IThemeService.DefaultThemeName, f.Service.Current.Name);
        Assert.Empty(Directory.GetFiles(f.Directory));
    }

    #endregion

    #region inheritance

    [Fact]
    public void ResolveOverrides_MergesBasedOnChain_OwnValuesWin()
    {
        using var f = new Fixture();
        var nightCity = f.Service.ResolveOverrides(f.Get(NightCity));
        var theme = f.SaveNew("Child of night city", NightCity, ("ContentBackground", "#010203"));

        var overrides = f.Service.ResolveOverrides(theme);

        Assert.Equal(Hex("#010203"), overrides["ContentBackground"]);
        Assert.Equal(nightCity["BorderAlt"], overrides["BorderAlt"]);
        Assert.Equal(f.Service.ResolveAccent(f.Get(NightCity)), f.Service.ResolveAccent(theme));
    }

    [Fact]
    public void BasedOnCycle_DoesNotLoop()
    {
        using var f = new Fixture(seed: dir =>
        {
            WriteTheme(dir, "a.json", """{ "formatVersion": 1, "name": "A", "basedOn": "B", "colors": { "ContentBackground": "#111111" } }""");
            WriteTheme(dir, "b.json", """{ "formatVersion": 1, "name": "B", "basedOn": "A", "colors": { "BorderAlt": "#222222" } }""");
        });

        var overrides = f.Service.ResolveOverrides(f.Get("A"));

        Assert.Equal(Hex("#111111"), overrides["ContentBackground"]);
        Assert.Equal(Hex("#222222"), overrides["BorderAlt"]);
    }

    #endregion

    #region save, rename, delete

    [Fact]
    public void Save_Rename_UpdatesActiveThemeChildrenAndFile()
    {
        using var f = new Fixture();
        var parent = f.SaveNew("Parent", null, ("ContentBackground", "#111111"));
        f.SaveNew("Child", "Parent", ("BorderAlt", "#222222"));
        f.Service.SetActive("Parent");
        var oldFile = parent.FilePath;

        var renamed = f.Get("Parent").Clone();
        renamed.Name = "Parent 2";
        f.Service.Save(renamed, "Parent");

        Assert.Null(f.Service.Find("Parent"));
        Assert.NotNull(f.Service.Find("Parent 2"));
        Assert.Equal("Parent 2", f.Get("Child").BasedOn);
        Assert.Equal("Parent 2", f.ActiveTheme);
        Assert.False(File.Exists(oldFile));
    }

    [Fact]
    public void Save_NameOfAnotherTheme_Throws()
    {
        using var f = new Fixture();
        f.SaveNew("Mine", null);

        Assert.Throws<InvalidOperationException>(() => f.SaveNew(NightCity, null));
        Assert.Throws<InvalidOperationException>(() => f.SaveNew(IThemeService.DefaultThemeName.ToUpperInvariant(), null));
    }

    [Fact]
    public void Delete_KeepsColorsOfChildren()
    {
        using var f = new Fixture();
        f.SaveNew("Parent", NightCity, ("ContentBackground", "#111111"));
        f.SaveNew("Child", "Parent", ("BorderAlt", "#222222"));

        f.Service.Delete(f.Get("Parent"));

        var child = f.Get("Child");
        var overrides = f.Service.ResolveOverrides(child);
        Assert.Equal(NightCity, child.BasedOn);
        Assert.Equal(Hex("#111111"), overrides["ContentBackground"]);
        Assert.Equal(Hex("#222222"), overrides["BorderAlt"]);
    }

    [Fact]
    public void Delete_ActiveTheme_SwitchesToItsBase()
    {
        using var f = new Fixture();
        f.SaveNew("Child", NightCity);
        f.Service.SetActive("Child");

        f.Service.Delete(f.Get("Child"));

        Assert.Equal(NightCity, f.ActiveTheme);
        Assert.Equal(NightCity, f.Service.Current.Name);
    }

    #endregion

    #region import / export

    [Fact]
    public void Editor_TracksSourcesAndCanPinAndReleaseADerivedColor()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Colors.Black);
        f.Service.SetDefaultColor("WolvenKitGraphCanvasBackground", Colors.Black);
        f.Service.SetDefaultColor("WolvenKitRedColor", Colors.Red);
        f.SaveNew("Parent", null, ("ContentBackground", "#101010"));
        f.SaveNew("Other", null, ("ContentBackground", "#303030"));
        var editor = new ThemeEditorViewModel(f.Service, f.SaveNew("Child", "Parent"));
        var canvas = editor.Entries.Single(e => e.Key == "WolvenKitGraphCanvasBackground");
        Assert.Equal("Default", editor.Entries.Single(e => e.Key == "WolvenKitRedColor").Origin);
        Assert.Equal("Inherited · Parent", editor.Entries.Single(e => e.Key == "ContentBackground").Origin);
        Assert.Equal("Derived · ContentBackground", canvas.Origin);
        Assert.Equal("#101010", canvas.EffectiveHex);
        canvas.ToggleModeCommand.Execute(null);
        editor.BasedOn = "Other";
        Assert.Equal("Explicit", canvas.Origin);
        Assert.Equal("#101010", editor.BuildDefinition().Colors[canvas.Key]);
        var resources = f.Service.CreateResourceDictionary(editor.BuildDefinition());
        Assert.Equal(canvas.Color, Assert.IsType<SolidColorBrush>(resources["GraphCanvasBackground"]).Color);
        canvas.ToggleModeCommand.Execute(null);
        Assert.Equal("Derived · ContentBackground", canvas.Origin);
        Assert.Equal("#303030", canvas.EffectiveHex);
        Assert.Empty(editor.BuildDefinition().Colors);
    }

    [Fact]
    public void Editor_ShowsRenderedHexWhilePreservingStoredAlpha()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Colors.Black);
        var draft = f.SaveNew("Draft", null, ("ContentBackground", "#80FFFFFF"));
        var editor = new ThemeEditorViewModel(f.Service, draft);
        var row = editor.Entries.Single(e => e.Key == "ContentBackground");
        Assert.Equal("#808080", row.EffectiveHex);
        Assert.Equal("#80FFFFFF", editor.BuildDefinition().Colors[row.Key]);
    }

    [Fact]
    public void Editor_ResetAllPublishesOneCompletePaletteAndKeepsUnknownKeys()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Colors.Black);
        f.Service.SetDefaultColor("BorderAlt", Colors.Gray);
        f.SaveNew("Parent", null, ("ContentBackground", "#123456"), ("WolvenKitAccent", "#FFFFFF"));
        var child = f.SaveNew("Child", "Parent", ("ContentBackground", "#445566"),
            ("BorderAlt", "#808080"), ("WolvenKitAccent", "#000000"), ("FutureBrush", "#112233"));
        var editor = new ThemeEditorViewModel(f.Service, child);
        var updates = 0;
        editor.PaletteChanged += (_, _) => updates++;
        editor.ResetAllCommand.Execute(null);
        Assert.Equal(1, updates);
        Assert.Equal(0, editor.OverriddenCount);
        Assert.Equal(Colors.White, editor.Accent);
        Assert.Equal(Colors.Black, editor.AccentForeground);
        Assert.Equal(Hex("#123456"), editor.Entries.Single(e => e.Key == "ContentBackground").Color);
        var draft = editor.BuildDefinition();
        Assert.Null(draft.Accent);
        Assert.Null(draft.AccentForeground);
        Assert.Equal("#112233", Assert.Single(draft.Colors).Value);
    }

    [Fact]
    public void Editor_PreservesUnknownAndExplicitEqualValues_UntilReset()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("BorderAlt", Colors.Black);
        f.SaveNew("Parent", null, ("BorderAlt", "#123456"));
        var child = f.SaveNew("Child", "Parent", ("BorderAlt", "#123456"), ("FutureBrush", "#112233"));
        var editor = new ThemeEditorViewModel(f.Service, child);
        var border = editor.Entries.Single(e => e.Key == "BorderAlt");
        Assert.True(border.IsOverridden);
        Assert.Equal(Hex("#123456"), f.Service.ResolveOverrides(editor.BuildDefinition())["BorderAlt"]);
        Assert.Contains("BorderAlt", editor.BuildDefinition().Colors.Keys);
        border.ResetCommand.Execute(null);
        var result = editor.BuildDefinition();
        Assert.DoesNotContain("BorderAlt", result.Colors.Keys);
        Assert.Equal("#112233", result.Colors["FutureBrush"]);
    }

    [Fact]
    public void Accent_ChildAliasWinsOverParent_DedicatedFieldWinsWithinChild()
    {
        using var f = new Fixture();
        var child = new ThemeDto
        {
            Name = "Child", BasedOn = NightCity,
            Colors = { ["WolvenKitAccent"] = "#112233", ["WolvenKitAccentForeground"] = "#ABCDEF" }
        };
        Assert.Equal(Hex("#112233"), f.Service.ResolveAccent(child));
        child.Accent = "#334455";
        var map = f.Service.ResolveEffectiveColors(child);
        Assert.Equal(Hex("#334455"), map["WolvenKitAccent"]);
        Assert.Equal(Hex("#ABCDEF"), map["WolvenKitAccentForeground"]);
        var saved = new ThemeEditorViewModel(f.Service, child).BuildDefinition();
        Assert.DoesNotContain("WolvenKitAccent", saved.Colors.Keys);
        Assert.Equal(Hex("#334455"), f.Service.ResolveAccent(saved));
        Assert.Equal(Hex("#ABCDEF"), f.Service.ResolveAccentForeground(saved));
    }

    [Fact]
    public void Export_PreservesInheritedControlContrastAndNeutralMapping()
    {
        using var f = new Fixture();
        f.Service.Save(new ThemeDto { Name = "Parent", BasedOn = "High Contrast", DeriveNeutralColors = false });
        var child = f.SaveNew("Child", "Parent");
        var path = Path.Combine(f.Directory, "flat.json");
        f.Service.Export(child, path, flatten: true);
        var flat = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory).Read(path);
        Assert.Null(flat.BasedOn);
        Assert.False(flat.DeriveNeutralColors);
        Assert.Equal(f.Service.ResolveEffectiveColors(child).OrderBy(p => p.Key),
            f.Service.ResolveEffectiveColors(flat).OrderBy(p => p.Key));
        f.Service.Delete(f.Get("Parent"));
        Assert.False(f.Get("Child").DeriveNeutralColors);
    }

    [Fact]
    public void Export_Flattened_ContainsInheritedColors_AndNoBase()
    {
        using var f = new Fixture();
        var child = f.SaveNew("Child", NightCity, ("ContentBackground", "#010203"));
        var path = Path.Combine(f.Directory, "export.out");

        f.Service.Export(child, path, flatten: true);

        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var root = json.RootElement;
        Assert.False(root.TryGetProperty("basedOn", out _));
        var colors = root.GetProperty("colors");
        Assert.Equal("#010203", colors.GetProperty("ContentBackground").GetString());
        Assert.Equal(f.Get(NightCity).Colors["BorderAlt"], colors.GetProperty("BorderAlt").GetString());
        Assert.Equal(ThemeService.ToHex(f.Service.ResolveAccent(f.Get(NightCity))), root.GetProperty("accent").GetString());
    }

    [Fact]
    public void Import_RenamesOnNameConflict()
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Directory, "night.out");
        f.Service.Export(f.Get(NightCity), path, flatten: false);

        var imported = f.Service.Import(path);

        Assert.Equal(NightCity + " 2", imported.Name);
        Assert.False(imported.IsBuiltIn);
        Assert.Equal(f.Service.ResolveOverrides(f.Get(NightCity)), f.Service.ResolveOverrides(imported));
    }

    #endregion

    #region neutral colors, contrast, parsing

    [Theory]
    [InlineData("Militech Field")]
    [InlineData("Arasaka White")]
    [InlineData("Trauma Team Clinical")]
    [InlineData("Netrunner Daylight")]
    public void LightThemes_KeepPropertyAndLogTextReadable(string name)
    {
        using var f = new Fixture();
        var theme = f.Get(name);
        var colors = f.Service.ResolveEffectiveColors(theme);
        void Check(string key, string background) =>
            Assert.True(ThemeService.ContrastRatio(colors[key], colors[background]) >= 4.5,
                $"{name}: {key} on {background}");

        foreach (var key in new[] { "ForegroundColor_Grey_Dark", "WolvenKitTanColor" })
        {
            Check(key, "ContentBackground");
            Check(key, "ContentBackgroundAlt5");
        }
        foreach (var key in new[] { "WolvenKitPurpleColor", "WolvenKitYellowColor", "WolvenKitRedColor", "WolvenKitGreenColor" })
        {
            Check(key, "ContentBackground");
            Check(key, "ContentBackgroundAlt2");
        }

        var resources = f.Service.CreateResourceDictionary(theme);
        Color BrushColor(string key) => Assert.IsType<SolidColorBrush>(resources[key]).Color;
        Assert.True(ThemeService.ContrastRatio(BrushColor("GraphNodeId"), BrushColor("GraphCanvasBackground")) >= 4.5);
        Assert.True(ThemeService.ContrastRatio(BrushColor("GraphWire"), BrushColor("GraphCanvasBackground")) >= 3);
    }

    [Theory]
    [InlineData("#0B1513", "#D6F5EA", "#2EF2C2")]
    [InlineData("#F4F1E8", "#1A1810", "#E6B800")]
    public void ControlColors_FollowSurfaceAndRespectOverrides(string background, string foreground, string accent)
    {
        using var f = new Fixture();
        var theme = new ThemeDto
        {
            Name = "Control colors",
            Accent = accent,
            Colors = { ["ContentBackground"] = background, ["ContentForeground"] = foreground }
        };
        var colors = f.Service.ResolveEffectiveColors(theme);
        double Ratio(string key) => ThemeService.ContrastRatio(colors[key], Hex(background));
        Assert.InRange(Ratio("WolvenKitCheckBoxBorder"), 4.2, 4.5);
        Assert.True(Ratio("WolvenKitScrollThumb") >= 3);
        Assert.True(Ratio("WolvenKitPlaceholderForeground") >= 4.5);
        Assert.True(Ratio("WolvenKitControlHoverBorder") >= 3.5);

        theme.Colors["WolvenKitCheckBoxBorder"] = "#123456";
        theme.Colors["WolvenKitSearchBorder"] = "#ABCDEF";
        colors = f.Service.ResolveEffectiveColors(theme);
        Assert.Equal(Hex("#123456"), colors["WolvenKitCheckBoxBorder"]);
        Assert.Equal(Hex("#ABCDEF"), colors["WolvenKitSearchBorder"]);
    }

    [Fact]
    public void ControlColors_TintNeutralControlsFromTheThemeBorder()
    {
        using var f = new Fixture();
        var theme = new ThemeDto
        {
            Name = "Tinted",
            Colors = { ["ContentBackground"] = "#121212", ["ContentForeground"] = "#FFFFFF", ["BorderAlt"] = "#4A2443" }
        };
        var colors = f.Service.ResolveEffectiveColors(theme);
        foreach (var key in new[] { "WolvenKitSearchBorder", "WolvenKitButtonBorder", "WolvenKitScrollThumb", "WolvenKitCheckBoxBorder" })
        {
            var color = colors[key];
            Assert.True(color.R > color.G && color.B > color.G, key);
        }
        Assert.Equal(colors["WolvenKitSearchBorder"], colors["WolvenKitButtonBorder"]);
    }

    [Fact]
    public void NeutralMapper_InterpolatesGrays_KeepsColorsAndAlpha()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Hex("#202020"));
        f.Service.SetDefaultColor("ContentForeground", Hex("#E0E0E0"));
        var theme = new ThemeDto
        {
            Name = "Blue",
            Colors = { ["ContentBackground"] = "#102030", ["ContentForeground"] = "#D0E0F0" }
        };

        var map = f.Service.BuildNeutralMapper(theme);

        Assert.NotNull(map);
        Assert.Equal(Hex("#102030"), map(Hex("#202020")));
        Assert.Equal(Hex("#D0E0F0"), map(Hex("#E0E0E0")));

        var middle = map(Hex("#808080"));
        Assert.InRange(middle.R, (byte)0x10, (byte)0xD0);
        Assert.True(middle.B > middle.R, "a gray between the anchors takes the theme's tint");

        Assert.Equal(Hex("#FF0000"), map(Hex("#FF0000")));
        Assert.Equal(0x80, map(Hex("#80202020")).A);
    }

    [Fact]
    public void NeutralMapper_TextOnColoredSurfaces_IsNoAnchor()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Hex("#202020"));
        f.Service.SetDefaultColor("ContentForeground", Hex("#FFFFFF"));
        f.Service.SetDefaultColor("WolvenKitAccentForeground", Hex("#FFFFFF"));
        var light = new ThemeDto
        {
            Name = "Light",
            Colors =
            {
                ["WolvenKitAccentForeground"] = "#FFFFFF",
                ["ContentBackground"] = "#F0F0F0",
                ["ContentForeground"] = "#1A1A1A"
            }
        };

        var map = f.Service.BuildNeutralMapper(light);

        Assert.NotNull(map);
        // white icons follow the main text color, not the (still white) text on the accent
        Assert.Equal(Hex("#1A1A1A"), map(Hex("#FFFFFF")));
    }

    [Fact]
    public void NeutralMapper_NullWithoutTwoAnchors_OrWhenDisabled()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Hex("#202020"));
        f.Service.SetDefaultColor("ContentForeground", Hex("#E0E0E0"));

        var oneAnchor = new ThemeDto { Name = "One", Colors = { ["ContentBackground"] = "#102030" } };
        var disabled = new ThemeDto
        {
            Name = "Off",
            DeriveNeutralColors = false,
            Colors = { ["ContentBackground"] = "#102030", ["ContentForeground"] = "#D0E0F0" }
        };

        Assert.Null(f.Service.BuildNeutralMapper(oneAnchor));
        Assert.Null(f.Service.BuildNeutralMapper(disabled));
    }

    [Fact]
    public void BuiltInThemes_AllEditorContrastPairsMeetTheirThresholds()
    {
        using var f = new Fixture();
        var path = FindRepositoryFile(Path.Combine("WolvenKit", "Themes", "App.Styles.xaml"));
        Assert.NotNull(path);

        // The headless fixture has no Application.Resources. Use the actual stock
        // palette and the MaterialDark surfaces required by the editor checks.
        f.Service.SetDefaultColor("ContentBackground", Hex("#121212"));
        f.Service.SetDefaultColor("ContentBackgroundAlt2", Hex("#242424"));
        f.Service.SetDefaultColor("ContentForeground", Hex("#DDFFFFFF"));
        var styles = System.Xml.Linq.XDocument.Load(path);
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var element in styles.Root!.Elements())
        {
            if (element.Attribute(x + "Key")?.Value is not { } key || f.Service.Catalog.Find(key) is null)
                continue;

            var value = element.Name.LocalName == "Color" ? element.Value : element.Attribute("Color")?.Value;
            if (value is not null && !value.StartsWith('{') && ThemeService.TryParseColor(value) is { } color)
                f.Service.SetDefaultColor(key, color);
        }

        var themes = f.Service.Themes.Where(t => t.IsBuiltIn).ToArray();
        Assert.True(themes.Length >= 20);
        foreach (var theme in themes)
        {
            var editor = new ThemeEditorViewModel(f.Service, theme);
            Assert.Equal(15, editor.ContrastChecks.Count);
            foreach (var check in editor.ContrastChecks)
                Assert.False(check.IsLow, $"{theme.Name} / {check.Label}: {check.Result}, minimum {check.Minimum}");
        }
    }

    [Fact]
    public void EditorContrast_FollowsBaseAndCompositesTranslucentTextWithoutChangingTheDraft()
    {
        using var f = new Fixture();
        f.Service.SetDefaultColor("ContentBackground", Colors.White);
        f.Service.SetDefaultColor("ContentForeground", Colors.Black);
        f.SaveNew("Paper", null, ("ContentBackground", "#FFFFFF"), ("ContentForeground", "#000000"));
        f.SaveNew("Ink", null, ("ContentBackground", "#000000"), ("ContentForeground", "#FFFFFF"));
        var editor = new ThemeEditorViewModel(f.Service, f.SaveNew("Draft", "Paper"));
        ThemeEditorViewModel.ContrastCheck MainText() =>
            editor.ContrastChecks.Single(c => c.Keys == "ContentForeground / ContentBackground");

        Assert.Equal(21.0, MainText().Ratio, 2);
        editor.BasedOn = "Ink";
        Assert.Equal(Colors.Black, MainText().Surface);
        var text = editor.Entries.Single(e => e.Key == "ContentForeground");
        text.Color = Color.FromArgb(64, 255, 255, 255);
        Assert.Equal(Color.FromRgb(64, 64, 64), MainText().TextColor);
        Assert.True(MainText().IsLow);
        Assert.True(editor.ContrastChecks.First().IsLow);
        Assert.NotNull(editor.ContrastWarning);
        Assert.Equal(text.Color, ThemeService.TryParseColor(editor.BuildDefinition().Colors[text.Key]));
        text.ResetCommand.Execute(null);
        Assert.False(MainText().IsLow);
        Assert.DoesNotContain(text.Key, editor.BuildDefinition().Colors.Keys);
    }

    [Fact]
    public void ContrastRatio_FollowsWcag()
    {
        Assert.Equal(21.0, ThemeEditorViewModel.ContrastRatio(Colors.Black, Colors.White), 1);
        Assert.Equal(1.0, ThemeEditorViewModel.ContrastRatio(Hex("#336699"), Hex("#336699")), 3);
        Assert.Equal(
            ThemeEditorViewModel.ContrastRatio(Hex("#123456"), Hex("#ABCDEF")),
            ThemeEditorViewModel.ContrastRatio(Hex("#ABCDEF"), Hex("#123456")),
            6);
    }

    [Theory]
    [InlineData("#DF2935", "#DF2935")]
    [InlineData("#ffdf2935", "#DF2935")]
    [InlineData("#80FFFFFF", "#80FFFFFF")]
    public void ColorHex_RoundTrips(string input, string expected) =>
        Assert.Equal(expected, ThemeService.ToHex(Hex(input)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#ZZZZZZ")]
    [InlineData("not a color")]
    [InlineData("sc#1")]
    [InlineData("sc#1,2,3,4,5")]
    public void TryParseColor_RejectsInvalid(string? value) =>
        Assert.Null(ThemeService.TryParseColor(value));

    [Fact]
    public void ReadableAccentForeground_BlackOnLightAccents_ThemeValueWins()
    {
        using var f = new Fixture();

        // white stays (null = default) where it is readable, the stock red included
        Assert.Null(f.Service.ResolveReadableAccentForeground(new ThemeDto { Name = "Stock" }));
        Assert.Null(f.Service.ResolveReadableAccentForeground(new ThemeDto { Name = "Blue", Accent = "#1E5AA8" }));

        Assert.Equal(Colors.Black, f.Service.ResolveReadableAccentForeground(new ThemeDto { Name = "Yellow", Accent = "#FFE000" }));
        Assert.Equal(Hex("#102030"),
            f.Service.ResolveReadableAccentForeground(new ThemeDto { Name = "Set", Accent = "#FFE000", AccentForeground = "#102030" }));
    }

    #endregion

    #region file names

    [Fact]
    public void Save_NamesWithTheSameFileName_KeepBothFiles()
    {
        using var f = new Fixture();

        // '/' is not allowed in file names: both names map to a_b.json
        var first = f.SaveNew("a/b", null, ("ContentBackground", "#101010"));
        var second = f.SaveNew("a_b", null, ("ContentBackground", "#202020"));

        Assert.Equal("a_b.json", Path.GetFileName(first.FilePath));
        Assert.Equal("a_b (2).json", Path.GetFileName(second.FilePath));
        var repository = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory);
        Assert.Equal("#101010", repository.Read(first.FilePath!).Colors["ContentBackground"]);
        Assert.Equal("#202020", repository.Read(second.FilePath!).Colors["ContentBackground"]);
    }

    [Fact]
    public void Save_DoesNotOverwriteAFileSkippedWhenLoading()
    {
        const string broken = "{ this is not json";
        using var f = new Fixture(seed: dir => WriteTheme(dir, "broken.json", broken));

        var saved = f.SaveNew("broken", null, ("ContentBackground", "#101010"));

        Assert.Equal("broken (2).json", Path.GetFileName(saved.FilePath));
        Assert.Equal(broken, File.ReadAllText(Path.Combine(f.Directory, "broken.json")));
    }

    [Fact]
    public void Save_RenameThatOnlyChangesCase_KeepsTheFile()
    {
        using var f = new Fixture();
        var saved = f.SaveNew("Mytheme", null, ("ContentBackground", "#101010"));

        var renamed = saved.Clone();
        renamed.Name = "MyTheme";
        var result = f.Service.Save(renamed, "Mytheme");

        Assert.Equal(saved.FilePath, result.FilePath);
        Assert.Equal("MyTheme", f.Get("MyTheme").Name);
        Assert.Single(System.IO.Directory.GetFiles(f.Directory, "*.json"));
    }

    [Fact]
    public void Import_LeavesOutValuesThatAreNotColors()
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Directory, "import.out");
        File.WriteAllText(path, """
            {
              "formatVersion": 1,
              "name": "Imported",
              "accent": "not a color",
              "colors": { "ContentBackground": "#123456", "BorderAlt": "sc#1" }
            }
            """);

        var imported = f.Service.Import(path);
        var stored = new ThemeRepository(new Mock<ILoggerService>().Object, f.Directory).Read(imported.FilePath!);

        Assert.Equal(new[] { "ContentBackground" }, stored.Colors.Keys);
        Assert.Null(stored.Accent);
        Assert.Equal(Hex("#123456"), f.Service.ResolveOverrides(imported)["ContentBackground"]);
    }

    #endregion
}
