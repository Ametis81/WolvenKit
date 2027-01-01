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
                if (page.IsVisible) QueueLayout(page);
            }
        }

        private void PageVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true && sender is FrameworkElement page && _pendingLayout.Contains(page))
                QueueLayout(page);
        }

        private void QueueLayout(FrameworkElement page)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!page.IsVisible || !page.IsLoaded || !_pendingLayout.Remove(page)) return;

                // A skin swap can leave cached child sizes even after InvalidateMeasure.
                // Measure at a different constraint once, without resizing the window.
                var margin = page.Margin;
                try
                {
                    page.SetCurrentValue(MarginProperty, new Thickness(margin.Left, margin.Top,
                        margin.Right + 1, margin.Bottom + 1));
                    page.UpdateLayout();
                }
                finally
                {
                    page.SetCurrentValue(MarginProperty, margin);
                }

                page.UpdateLayout();
                var details = page == WelcomePage
                    ? $"recent={WelcomePage.RecentCardView.Items.Count}, pinned={WelcomePage.PinnedCardView.Items.Count}"
                    : page == PluginsTool
                        ? $"plugins={PluginsTool.PluginList.Items.Count}"
                        : $"settingsBound={SettingsPage.SettingsPropertygrid.SelectedObject != null}";
                Locator.Current.GetService<ILoggerService>()?.Info(
                    $"Home layout: {page.Name} {page.RenderSize}, content={(page as System.Windows.Controls.UserControl)?.Content is FrameworkElement child && child.IsVisible}, {details}");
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
