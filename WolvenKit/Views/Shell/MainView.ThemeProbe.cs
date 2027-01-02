#if DEBUG
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Splat;
using WolvenKit.App.Services.Themes;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Views.Shell;

public partial class MainView
{
    private bool _themeProbeRunning;
    private bool _stopThemeProbe;

    private async void OnThemeProbeKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F9 || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift))
            return;
        e.Handled = true;
        if (e.IsRepeat)
            return;
        if (_themeProbeRunning)
        {
            _stopThemeProbe = true;
            return;
        }

        if (Locator.Current.GetService<IThemeService>() is not { } themes)
            return;

        var documents = ViewModel.DockedViews.OfType<IDocumentViewModel>().ToArray();
        var active = ViewModel.ActiveDocument;
        if (documents.Length == 0)
        {
            MessageBox.Show(this, "Open a document before starting the test.", "Theme check");
            return;
        }

        _themeProbeRunning = true;
        _stopThemeProbe = false;
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"WK-Theme53-{DateTime.Now:yyyyMMdd-HHmmss-fff}.csv");
            using var report = new StreamWriter(path) { AutoFlush = true };
            using var process = Process.GetCurrentProcess();
            var original = themes.Current;
            var dark = themes.Themes.Single(t => t.IsDefault);
            var order = new[] { "V", "Militech Field", "Clouds", "Arasaka White" };
            var cycle = themes.Themes.Where(t => t.IsBuiltIn && !t.IsDefault)
                .OrderBy(t => Array.IndexOf(order, t.Name) switch { -1 => order.Length, var index => index })
                .Append(dark).ToArray();
            var keys = themes.Catalog.Entries.SelectMany(entry => new[] { entry.Key }.Concat(entry.DerivedBrushes ?? []))
                .Concat(new[] { "GraphCanvasBackground", "GraphNodeText", "GraphNodeDetail", "GraphSocketDetail",
                    "GraphNodeId", "GraphWire", "GraphHighlight", "GraphSelection" })
                .Distinct(StringComparer.Ordinal).ToArray();

            Dictionary<string, Color> Snapshot()
            {
                var colors = new Dictionary<string, Color>(StringComparer.Ordinal);
                foreach (var key in keys)
                {
                    switch (Application.Current.TryFindResource(key))
                    {
                        case SolidColorBrush brush: colors[key] = brush.Color; break;
                        case Color color: colors[key] = color; break;
                    }
                }
                return colors;
            }

            var originalColors = Snapshot();
            var baselines = new Dictionary<string, Dictionary<string, Color>>(StringComparer.Ordinal);
            if (original.IsDefault)
                baselines.Add(dark.Name, originalColors);
            var checkpoints = new List<long>();
            var times = new List<long>();
            var failures = 0;
            var completed = 0;
            report.WriteLine("round,theme,apply_ms,settled_ms,private_bytes,managed_bytes,handles,documents,resources,changes");
            try
            {
                // Prime Dark, then run a warm-up and two measured passes. Compare at the same
                // point in the cycle, after the dispatcher has processed deferred template work.
                for (var round = -1; round < 3 && !_stopThemeProbe; round++)
                {
                    foreach (var theme in round < 0 ? new[] { dark } : cycle)
                    {
                        if (_stopThemeProbe || !IsLoaded || themes.Current != original)
                        {
                            _stopThemeProbe = true;
                            break;
                        }
                        await Measure(theme, round);
                        if (round >= 0)
                            completed++;
                    }
                }
            }
            finally
            {
                if (IsLoaded && !Dispatcher.HasShutdownStarted)
                    await Measure(themes.Current, -2);
            }

            if (IsLoaded)
            {
                var status = _stopThemeProbe ? "Stopped" : "Finished";
                var memory = string.Join(" → ", checkpoints.Select(value => $"{value / 1048576.0:F1}"));
                var timing = times.Count == 0 ? "" : $"Mean apply time after warm-up: {times.Average():F0} ms.\n";
                MessageBox.Show(this, $"{status}. {completed} switches, {failures} rows with differences.\n" +
                    timing + $"Private memory at Dark checkpoints (MiB): {memory}\n{path}", "Theme check");
            }

            async System.Threading.Tasks.Task Measure(ThemeDto theme, int round)
            {
                var timer = Stopwatch.StartNew();
                themes.ApplyResources(theme);
                var apply = timer.ElapsedMilliseconds;
                await Dispatcher.Yield(DispatcherPriority.SystemIdle);
                await System.Threading.Tasks.Task.Delay(150);
                await Dispatcher.Yield(DispatcherPriority.SystemIdle);
                timer.Stop();
                var colors = Snapshot();
                var issues = new List<string>();
                if (round > 0)
                    times.Add(apply);
                baselines.TryAdd(theme.Name, colors);
                var expected = round == -2 && theme == original ? originalColors : baselines[theme.Name];
                issues.AddRange(keys.Where(k => expected.ContainsKey(k) != colors.ContainsKey(k) ||
                    expected.GetValueOrDefault(k) != colors.GetValueOrDefault(k)));
                // A consistently stale palette would pass a repeatability check alone.
                foreach (var (key, value) in themes.ResolveOverrides(theme))
                {
                    if ((key is "ContentBackground" or "ContentForeground" or "ContentBackgroundAlt2" or "BorderAlt")
                        && (!colors.TryGetValue(key, out var actual) || actual != value))
                        issues.Add("Mismatch-" + key);
                }
                if (!colors.ContainsKey("ContentBackground") || !colors.ContainsKey("ContentForeground"))
                    issues.Add("MissingSurfaces");
                var currentDocs = ViewModel.DockedViews.OfType<IDocumentViewModel>().ToArray();
                if (!documents.SequenceEqual(currentDocs, ReferenceEqualityComparer.Instance))
                    issues.Add("Documents");
                if (!ReferenceEquals(active, ViewModel.ActiveDocument))
                    issues.Add("ActiveDocument");
                if (issues.Count != 0)
                    failures++;

                // Full collection only at comparable checkpoints. Never include it in switch time.
                var managed = GC.GetTotalMemory(theme == dark || round == -2);
                process.Refresh();
                if (theme == dark && round >= 0)
                    checkpoints.Add(process.PrivateMemorySize64);
                var name = round == -2 ? "Restore" : theme.Name;
                report.WriteLine($"{round},{name},{apply},{timer.ElapsedMilliseconds},{process.PrivateMemorySize64},{managed},{process.HandleCount},{currentDocs.Length},{colors.Count},{string.Join("|", issues)}");
            }
        }
        catch (Exception ex)
        {
            if (IsLoaded && !Dispatcher.HasShutdownStarted)
                MessageBox.Show(this, ex.Message, "Theme check failed");
        }
        finally
        {
            _themeProbeRunning = false;
        }
    }
}
#endif
