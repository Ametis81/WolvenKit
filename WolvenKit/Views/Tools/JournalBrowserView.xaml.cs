using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;
using ReactiveUI;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Tools;

namespace WolvenKit.Views.Tools;

public partial class JournalBrowserView : ReactiveUserControl<JournalBrowserViewModel>
{
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };
    private JournalCatalog _catalog;
    private bool _updating;

    public JournalBrowserView()
    {
        InitializeComponent();
        _delay.Tick += (_, _) => Refresh();
        WolvenKit.Helpers.SearchInput.Connect(QueryBar, Refresh, () =>
        {
            _delay.Stop();
            _delay.Start();
        });
        foreach (var filter in new[] { Category, Edition, Kind })
        {
            filter.SelectionChanged += (_, _) => Refresh();
        }
        Unloaded += (_, _) => _delay.Stop();
    }

    private static void Text(TextBlock block, string text) => block.SetCurrentValue(TextBlock.TextProperty, text);

    private async void StartBrowser(object sender, RoutedEventArgs e)
    {
        if (_catalog != null || !Browse.IsEnabled || !Download.IsEnabled) return;
        if (DataContext is JournalBrowserViewModel { Catalog: { } cached })
        {
            Display(cached);
            return;
        }
        await LoadOfficial(false);
    }

    private async void DownloadJournal(object sender, RoutedEventArgs e) => await LoadOfficial(true);

    private async Task LoadOfficial(bool force)
    {
        Download.SetCurrentValue(IsEnabledProperty, false);
        try
        {
            var directory = JournalBrowserViewModel.JournalPath;
            if (!force)
            {
                var local = Path.Combine(AppContext.BaseDirectory, "Resources", "Journal");
                if (Directory.Exists(directory))
                {
                    await LoadFolder(directory);
                    force = _catalog == null;
                }
                if (_catalog == null && Directory.Exists(local)) await LoadFolder(local);
            }
            // A manual selection while the download is in flight takes precedence.
            var previous = _catalog;
            Text(UpdateLine, "Checking official journal data…");
            var (updated, message) = await JournalBrowserViewModel.UpdateJournalAsync(force);
            Text(UpdateLine, message);
            if (previous == _catalog && Browse.IsEnabled && Directory.Exists(directory) &&
                (updated || _catalog == null))
            {
                await LoadFolder(directory);
            }
            if (_catalog == null) Text(Hint, "Open a folder containing quests.json, contacts.json or onscreens.json.");
        }
        catch (Exception ex)
        {
            Text(UpdateLine, $"Could not update the journal. {ex.Message}");
        }
        finally
        {
            Download.SetCurrentValue(IsEnabledProperty, true);
        }
    }

    private async void PickFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select journal dump folder" };
        if (dialog.ShowDialog() == true)
        {
            await LoadFolder(dialog.FolderName);
        }
    }

    private async Task LoadFolder(string directory)
    {
        Browse.SetCurrentValue(IsEnabledProperty, false);
        Text(StatusLine, "Reading journal…");
        try
        {
            var catalog = await Task.Run(() => JournalCatalog.Load(directory));
            if (DataContext is JournalBrowserViewModel vm)
            {
                vm.Catalog = catalog;
                vm.DirectoryPath = directory;
            }
            Display(catalog);
        }
        catch (Exception ex)
        {
            if (_catalog != null) Refresh();
            Text(StatusLine, $"Could not open journal. {ex.Message}");
        }
        finally
        {
            Browse.SetCurrentValue(IsEnabledProperty, true);
        }
    }

    private void Display(JournalCatalog catalog)
    {
        _catalog = catalog;
        Text(Hint, "");
        _updating = true;
        Hierarchy.Items.Clear();
        foreach (var root in catalog.Roots) Hierarchy.Items.Add(CreateItem(root));
        Category.SetCurrentValue(ItemsControl.ItemsSourceProperty, catalog.Roots.Select(r => r.Category).Distinct().Prepend("All categories").ToArray());
        Edition.SetCurrentValue(ItemsControl.ItemsSourceProperty, new[] { "All editions", "Base game", "Phantom Liberty" });
        Kind.SetCurrentValue(ItemsControl.ItemsSourceProperty, catalog.Records.Select(r => r.ClassName).Distinct().Order().Prepend("All classes").ToArray());
        var source = (DataContext as JournalBrowserViewModel)?.DirectoryPath ?? "";
        Text(SourceLine, $"Source: {source}");
        SourceLine.SetCurrentValue(ToolTipProperty, source);
        ResetFilters(this, new RoutedEventArgs());
    }

    private static TreeViewItem CreateItem(JournalRecord record)
    {
        var item = new TreeViewItem { Header = record.Label, Tag = record, ToolTip = record.Path };
        if (record.Children.Length > 0)
        {
            item.Items.Add(string.Empty);
            item.Expanded += Expand;
        }
        return item;
    }

    private static void Expand(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem item || item != e.OriginalSource) return;
        item.Expanded -= Expand;
        item.Items.Clear();
        foreach (var child in ((JournalRecord)item.Tag).Children) item.Items.Add(CreateItem(child));
    }

    private void ResetFilters(object sender, RoutedEventArgs e)
    {
        _updating = true;
        QueryBar.SetCurrentValue(TextBox.TextProperty, string.Empty);
        foreach (var box in new[] { Category, Edition, Kind }) box.SetCurrentValue(Selector.SelectedIndexProperty, 0);
        _updating = false;
        Refresh();
    }

    private void Refresh()
    {
        _delay.Stop();
        if (_updating || _catalog == null) return;
        var query = QueryBar.Text.Trim();
        var category = Category.SelectedIndex > 0 ? Category.SelectedItem as string : null;
        var type = Kind.SelectedIndex > 0 ? Kind.SelectedItem as string : null;
        bool? expansion = Edition.SelectedIndex > 0 ? Edition.SelectedIndex == 2 : null;
        var filtered = query.Length > 0 || category != null || type != null || expansion != null;
        Hierarchy.SetCurrentValue(VisibilityProperty, filtered ? Visibility.Collapsed : Visibility.Visible);
        Matches.SetCurrentValue(VisibilityProperty, filtered ? Visibility.Visible : Visibility.Collapsed);
        Reveal.SetCurrentValue(VisibilityProperty, filtered ? Visibility.Visible : Visibility.Collapsed);
        var results = filtered ? _catalog.Records.Where(r => r.Matches(query, category, type, expansion)).ToArray() : null;
        Matches.SetCurrentValue(ItemsControl.ItemsSourceProperty, results);
        if (filtered) Matches.SetCurrentValue(Selector.SelectedIndexProperty, results.Length > 0 ? 0 : -1);
        Show(filtered ? Matches.SelectedItem as JournalRecord : (Hierarchy.SelectedItem as TreeViewItem)?.Tag as JournalRecord);
        Text(StatusLine, filtered ? $"{results.Length:N0} matches · {_catalog.Records.Count:N0} entries" :
            $"{_catalog.Records.Count:N0} entries · {_catalog.Roots.Count} roots");
    }

    private void TreeChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        Show((e.NewValue as TreeViewItem)?.Tag as JournalRecord);

    private void ResultChanged(object sender, SelectionChangedEventArgs e) => Show(Matches.SelectedItem as JournalRecord);

    private void Show(JournalRecord record)
    {
        Reveal.SetCurrentValue(IsEnabledProperty, record != null);
        Fields.SetCurrentValue(ItemsControl.ItemsSourceProperty, record?.Fields.Select(p =>
            new JournalField(p.Key, p.Value.ToString())).ToArray());
        Raw.SetCurrentValue(TextBox.TextProperty, record == null ? "" : JsonSerializer.Serialize(record.Fields, s_json));
        Raw.ScrollToHome();
        DetailsScroll.ScrollToTop();
    }

    private void RevealEntry(object sender, RoutedEventArgs e)
    {
        var path = new Stack<JournalRecord>();
        for (var entry = Matches.SelectedItem as JournalRecord; entry != null; entry = entry.Parent) path.Push(entry);
        ResetFilters(sender, e);
        ItemsControl container = Hierarchy;
        while (path.TryPop(out var current))
        {
            var item = container.Items.OfType<TreeViewItem>().First(i => i.Tag == current);
            if (path.Count == 0)
            {
                item.SetCurrentValue(TreeViewItem.IsSelectedProperty, true);
                Dispatcher.InvokeAsync(() => item.BringIntoView(), DispatcherPriority.Loaded);
            }
            else item.SetCurrentValue(TreeViewItem.IsExpandedProperty, true);
            container = item;
        }
    }

    private void SearchTweaks(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: JournalField { CanSearchTweaks: true } field }
            && DataContext is JournalBrowserViewModel vm)
        {
            var browser = vm.SearchTweaks(field.Value);
            Dispatcher.InvokeAsync(() => WolvenKit.Views.Shell.DockingAdapter.G_Dock?.ActivatePane(browser),
                DispatcherPriority.Loaded);
        }
    }

    private void CopyField(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value }) Clipboard.SetDataObject(value);
    }
}
