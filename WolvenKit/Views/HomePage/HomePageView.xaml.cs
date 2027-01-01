using System.Windows.Threading;
using WolvenKit.App.Services.Themes;
using WolvenKit.Core.Interfaces;
using System.Reactive.Disposables;
using System.Windows;
using ReactiveUI;
using Splat;
using WolvenKit.App.ViewModels.HomePage;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Views.Shell;

namespace WolvenKit.Views.HomePage
{
    public partial class HomePageView : IThemeAware
    {
        public HomePageView()
        {
            InitializeComponent();
            Locator.Current.GetService<IThemeService>()?.Register(this);
            WelcomePage.IsVisibleChanged += PageVisibilityChanged;
            PluginsTool.IsVisibleChanged += PageVisibilityChanged;
            SettingsPage.IsVisibleChanged += PageVisibilityChanged;

            this.WhenActivated(disposables =>
            {
                this.Bind(ViewModel,
                        viewmodel => viewmodel.SelectedIndex,
                        view => view.HomeTabs.SelectedIndex)
                    .DisposeWith(disposables);

                this.BindCommand(ViewModel,
                        viewModel => viewModel.CloseHomePageCommand,
                        view => view.ToEditorButton)
                    .DisposeWith(disposables);
                this.BindCommand(ViewModel,
                        viewModel => viewModel.CheckForUpdatesCommand,
                        view => view.CheckForUpdateButton)
                    .DisposeWith(disposables);
            });

        }

        private readonly System.Collections.Generic.HashSet<FrameworkElement> _pendingLayout = new();

        void IThemeAware.OnThemeChanged()
        {
            foreach (var page in new FrameworkElement[] { WelcomePage, PluginsTool, SettingsPage })
            {
                _pendingLayout.Add(page);
                if (page.IsVisible) QueueLayoutReport(page);
            }
        }

        private void PageVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true && sender is FrameworkElement page && _pendingLayout.Contains(page))
                QueueLayoutReport(page);
        }

        private void QueueLayoutReport(FrameworkElement page)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!page.IsVisible || !page.IsLoaded || !_pendingLayout.Remove(page)) return;

                var details = page == WelcomePage
                    ? $"cards={WelcomePage.RecentCardView.RenderSize}, recent={WelcomePage.RecentCardView.Items.Count}, pinned={WelcomePage.PinnedCardView.Items.Count}"
                    : page == PluginsTool
                        ? $"list={PluginsTool.PluginList.RenderSize}, plugins={PluginsTool.PluginList.Items.Count}"
                        : $"grid={SettingsPage.SettingsPropertygrid.RenderSize}, settingsBound={SettingsPage.SettingsPropertygrid.SelectedObject != null}";
                Locator.Current.GetService<ILoggerService>()?.Info(
                    $"Home layout: {page.Name} {page.RenderSize}, parent={(page.Parent as FrameworkElement)?.RenderSize}, measured={page.IsMeasureValid}, arranged={page.IsArrangeValid}, {details}");
            }, DispatcherPriority.ApplicationIdle);
        }

        private void Grid_MouseLeftButtonDown_1(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);

            if (!e.Handled)
            {
                var mainWindow = (MainView)Locator.Current.GetService<IViewFor<AppViewModel>>();
                mainWindow?.DragMove();
            }
        }

        private void Grid_MouseLeftButtonDown_2(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount != 2)
            {
                base.OnMouseLeftButtonDown(e);
                var mainWindow = (MainView)Locator.Current.GetService<IViewFor<AppViewModel>>();
                mainWindow?.DragMove();
            }
        }
    }
}
