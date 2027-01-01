using System.Windows.Threading;
using WolvenKit.App.Services.Themes;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using ReactiveUI;
using Splat;
using WolvenKit.App.Extensions;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.HomePage;
using WolvenKit.App.ViewModels.HomePage.Pages;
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
            IsVisibleChanged += (_, _) => QueueThemeRefresh();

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

        private bool _themePending;
        private bool _themeQueued;

        void IThemeAware.OnThemeChanged()
        {
            _themePending = true;
            QueueThemeRefresh();
        }

        // Only the selected tab is attached. Recreate each page in its live host so
        // its controls inherit the current skin and get a fresh layout on attachment.
        private static void RefreshPage(Border host)
        {
            host.Loaded -= OnPageLoaded;
            if (!host.IsLoaded)
            {
                host.Loaded += OnPageLoaded;
                return;
            }

            host.Child = host.Child switch
            {
                Pages.WelcomePageView welcome => new Pages.WelcomePageView(welcome.ViewModel),
                Pages.PluginsToolView plugins => new Pages.PluginsToolView(plugins.ViewModel),
                Pages.SettingsPageView settings => new Pages.SettingsPageView(settings.ViewModel),
                _ => host.Child
            };
        }

        private static void OnPageLoaded(object sender, RoutedEventArgs e) => RefreshPage((Border)sender);

        private void QueueThemeRefresh()
        {
            if (!_themePending || _themeQueued || !IsVisible) return;
            _themeQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new System.Action(() =>
            {
                _themeQueued = false;
                if (!IsVisible) return;
                _themePending = false;

                RefreshPage(WelcomeHost);
                RefreshPage(PluginsHost);
                RefreshPage(SettingsHost);
            }));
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

        //private void PluginsPageTab_Selected(object sender, RoutedEventArgs e)
        //{
        //    if (sender is TabItem tab && tab.Content is Pages.PluginsToolView view && view.DataContext is PluginsToolViewModel vm)
        //    {
        //        //vm.ReloadCommand.SafeExecute();
        //    }
        //}
    }
}
