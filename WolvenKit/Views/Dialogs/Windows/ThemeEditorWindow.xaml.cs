using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services.Themes;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Views.Dialogs.Windows
{
    /// <summary>
    /// Theme editor: list of all themeable colors on the left, live preview on the right.
    /// </summary>
    public partial class ThemeEditorWindow : Window
    {
        private readonly IThemeService _themeService;
        private readonly ThemeEditorViewModel _viewModel;
        private readonly CollectionViewSource _entriesView;
        private readonly DispatcherTimer _previewTimer;

        private bool _appPreviewActive;
        private bool _localPreviewPending;

        public ThemeEditorWindow(IThemeService themeService, ThemeDto theme)
        {
            _themeService = themeService;
            _viewModel = new ThemeEditorViewModel(themeService, theme);

            InitializeComponent();
            DataContext = _viewModel;
            InitializeSamples();

            _entriesView = (CollectionViewSource)Resources["EntriesView"];
            _entriesView.SetCurrentValue(CollectionViewSource.SourceProperty, _viewModel.Entries);
            _entriesView.Filter += (_, e) => e.Accepted = e.Item is ThemeColorEntryViewModel entry && _viewModel.Matches(entry);

            // Coalesce picker movement before touching the entire application.
            _previewTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _previewTimer.Tick += (_, _) =>
            {
                _previewTimer.Stop();
                ApplyAppPreview();
            };
            _viewModel.PaletteChanged += (_, _) =>
            {
                // A reset or a change of base can raise multiple notifications in one turn.
                if (!_localPreviewPending)
                {
                    _localPreviewPending = true;
                    Dispatcher.InvokeAsync(() =>
                    {
                        _localPreviewPending = false;
                        if (IsLoaded)
                            UpdatePreview();
                    }, DispatcherPriority.Render);
                }
                if (_viewModel.PreviewInApp)
                {
                    _previewTimer.Stop();
                    _previewTimer.Start();
                }
            };
            _themeService.CurrentThemeChanged += OnActiveThemeChanged;
            _viewModel.PropertyChanged += ViewModel_OnPropertyChanged;

            UpdatePreview();
        }

        /// <summary>The theme saved by "Save and use", or the last saved theme.</summary>
        public ThemeDto SavedTheme { get; private set; }

        private void ViewModel_OnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(ThemeEditorViewModel.FilterText):
                case nameof(ThemeEditorViewModel.ShowOnlyOverridden):
                case nameof(ThemeEditorViewModel.Level):
                    _entriesView.View?.Refresh();
                    break;
                case nameof(ThemeEditorViewModel.PreviewInApp):
                    _previewTimer.Stop();
                    if (_viewModel.PreviewInApp)
                        ApplyAppPreview();
                    else
                        RevertAppPreview();
                    break;
                default:
                    break;
            }
        }

        private sealed record SampleFile(string Name, string Kind);

        private void InitializeSamples()
        {
            SampleFile[] files =
            [
                new("jacket.mesh", "Mesh"), new("idle.anims", "Animation"), new("neon.xbm", "Texture"),
                new("street.mesh", "Mesh"), new("walk.anims", "Animation"), new("asphalt.xbm", "Texture"),
                new("visor.mesh", "Mesh"), new("run.anims", "Animation"), new("glass.xbm", "Texture"),
                new("bike.mesh", "Mesh"), new("jump.anims", "Animation"), new("leather.xbm", "Texture")
            ];
            var view = new ListCollectionView(files);
            SampleKind.SetCurrentValue(ItemsControl.ItemsSourceProperty, files.Select(f => f.Kind).Distinct().Prepend("All types").ToArray());
            SampleKind.SetCurrentValue(Selector.SelectedIndexProperty, 0);
            SampleFiles.SetCurrentValue(ItemsControl.ItemsSourceProperty, view);
            view.Filter = item => item is SampleFile file &&
                (SampleKind.SelectedIndex == 0 || file.Kind == (string)SampleKind.SelectedItem) &&
                file.Name.Contains(SampleSearch.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            SampleFiles.SetCurrentValue(Selector.SelectedIndexProperty, 0);
            SampleSearch.TextChanged += (_, _) => view.Refresh();
            SampleKind.SelectionChanged += (_, _) => view.Refresh();
        }

        private void NextSample(object sender, RoutedEventArgs e)
        {
            if (!SampleFiles.HasItems)
                return;

            SampleFiles.SetCurrentValue(Selector.SelectedIndexProperty, (SampleFiles.SelectedIndex + 1) % SampleFiles.Items.Count);
            SampleFiles.ScrollIntoView(SampleFiles.SelectedItem);
        }

        private void ResetSamples(object sender, RoutedEventArgs e)
        {
            SampleSearch.Clear();
            SampleKind.SetCurrentValue(Selector.SelectedIndexProperty, 0);
            SampleFiles.SetCurrentValue(Selector.SelectedIndexProperty, 0);
        }

        private void OnActiveThemeChanged(object sender, EventArgs e)
        {
            // Saving an active theme or its parent can complete after a newer edit.
            _appPreviewActive = false;
            if (_viewModel.PreviewInApp && (_viewModel.IsDirty || SavedTheme?.Name != _themeService.Current.Name))
                _previewTimer.Start();
        }

        private void UpdatePreview() =>
            PreviewHost.Resources = _themeService.CreateResourceDictionary(_viewModel.BuildDefinition(), complete: true);

        private void ApplyAppPreview()
        {
            _appPreviewActive = true;
            _themeService.ApplyResources(_viewModel.BuildDefinition());
        }

        private void RevertAppPreview()
        {
            if (!_appPreviewActive)
            {
                return;
            }
            _themeService.ApplyResources(_themeService.Current);
            _appPreviewActive = false;
        }

        private bool TrySave()
        {
            try
            {
                SavedTheme = _viewModel.Save();
                return true;
            }
            catch (Exception ex)
            {
                Interactions.ShowMessageBox(ex.Message, "Could not save theme", WMessageBoxButtons.Ok, WMessageBoxImage.Error);
                return false;
            }
        }

        private void SaveButton_OnClick(object sender, RoutedEventArgs e) => TrySave();

        private void SaveApplyButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (!TrySave())
            {
                return;
            }

            // Make sure the closing logic does not revert to the old theme.
            _appPreviewActive = false;
            _themeService.SetActive(SavedTheme.Name);
            DialogResult = true;
        }

        private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();

        private void ExportButton_OnClick(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Export theme",
                Filter = "WolvenKit theme (*.json)|*.json",
                FileName = $"{_viewModel.Name}.json"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                // Flatten, so the file also works for people who don't have the base theme.
                _themeService.Export(_viewModel.BuildDefinition(), dialog.FileName, flatten: true);
            }
            catch (Exception ex)
            {
                Interactions.ShowMessageBox(ex.Message, "Could not export theme", WMessageBoxButtons.Ok, WMessageBoxImage.Error);
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (DialogResult != true && _viewModel.IsDirty)
            {
                var result = Interactions.ShowMessageBox(
                    "Save changes to this theme?",
                    "Unsaved changes",
                    WMessageBoxButtons.YesNoCancel,
                    WMessageBoxImage.Question);

                if (result == WMessageBoxResult.Cancel || (result == WMessageBoxResult.Yes && !TrySave()))
                {
                    e.Cancel = true;
                    return;
                }
            }

            _themeService.CurrentThemeChanged -= OnActiveThemeChanged;
            _previewTimer.Stop();
            RevertAppPreview();
            base.OnClosing(e);
        }
    }
}
