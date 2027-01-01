using System;
using System.Diagnostics;
using System.IO;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using DynamicData.Binding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReactiveUI;
using Serilog;
using Splat;
using Splat.Microsoft.Extensions.DependencyInjection;
using Syncfusion.SfSkinManager;
using Syncfusion.Themes.MaterialDark.WPF;
using WolvenKit.App;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.Services.Themes;
using WolvenKit.Common.Services;
using WolvenKit.Core.Compression;
using WolvenKit.Core.Exceptions;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.Helpers;
using WolvenKit.RED4.CR2W;
using WolvenKit.Views.Dialogs.Windows;

namespace WolvenKit
{
    public partial class AppImpl //: Application
    {
        // Determines if the application is in design mode.
        //public static bool IsInDesignMode => !(Current is App) || (bool)DesignerProperties.IsInDesignModeProperty.GetMetadata(typeof(DependencyObject)).DefaultValue;

        private ISettingsManager _settingsManager;
        private ILoggerService _loggerService;
        private IThemeService _themeService;

        // Constructor #1
        static AppImpl()
        {

        }

        // Constructor #2
        public AppImpl()
        {
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);

            Init();

            SetupExceptionHandling();

            // load oodle
            _settingsManager = Locator.Current.GetService<ISettingsManager>();
            if (_settingsManager?.IsHealthy() == true && !Oodle.Load(_settingsManager.GetRED4OodleDll()))
            {
                throw new FileNotFoundException($"{Core.Constants.Oodle} not found.");
            }
        }

        // Application OnStartup Override.
        protected override void OnStartup(StartupEventArgs e)
        {
            _settingsManager ??= Locator.Current.GetService<ISettingsManager>();

            _loggerService = Locator.Current.GetService<ILoggerService>();
            _loggerService.Info("Starting application");
            _loggerService.Info($"Version: {_settingsManager.GetVersionNumber()}");

            // Apply the WolvenKit color theme before any window is created:
            // views resolve StaticResource colors when they are loaded.
            _themeService = Locator.Current.GetService<IThemeService>();
            try
            {
                _themeService.Initialize();
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Exception while loading color themes: {ex.Message}");
            }

            // Register themes before loading any UI to avoid exceptions.
            try
            {
                _loggerService.Info("Registering themes...");
                var themeSettings = BuildTheme(_themeService.Current);
                SfSkinManager.RegisterThemeSettings("MaterialDark", themeSettings);
                SfSkinManager.ApplyStylesOnApplication = true;
                RefreshMaterialAccent(themeSettings);
                _loggerService.Info("Themes registered successfully.");
            }
            catch (WolvenKitException ex)
            {
                _loggerService.Error($"Exception while registering themes: {ex.Message}");
            }

            Interactions.ShowFirstTimeSetup = () =>
            {
                var dialog = new FirstSetupView();

                var result = dialog.ShowDialog() == true;
                return result;
            };


            _loggerService.Debug("Initializing red database");
            Initializations.InitializeThemeHelper();

            Initializations.InitializeSyntaxHighlighting();

            // main app viewmodel
            _loggerService.Debug("Initializing Shell");
            WolvenKit.Helpers.LiveGridParts.Register();
            Initializations.InitializeShell(_settingsManager);

            RedImage.LoggerService = _loggerService;
            DiscordHelper.LoggerService = _loggerService;

            _loggerService.Debug("Initializing Discord RPC API");
            DiscordHelper.SetEnabled(_settingsManager.IsDiscordRPCEnabled);
            DiscordHelper.InitializeDiscordRPC();

            _settingsManager
                .WhenPropertyChanged(settings => settings.UiScale)
                .Skip(1)
                .Subscribe(_ => OnUiScaleChanged());

            // Preview and revert apply resources without changing the persisted theme.
            _themeService.ResourcesApplied += OnPaletteApplied;
            _themeService.CurrentThemeChanging += (_, _) => OnThemeChanging();
            _themeService.CurrentThemeChanged += (_, _) => OnThemeChanged();

            // Text inputs without a context menu of their own get the white system menu from WPF. Many have styles
            // of their own (number fields, name editors, library controls), so the menu isn't set by a style but
            // on every text input when it loads.
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.TextBoxBase), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(GiveTextInputThemedMenu));

            // The main window is already shown (InitializeShell) and usually active: its first activation came
            // before this subscription, so the library colors were only bridged after the next one (Alt+Tab),
            // and until then the AdonisUI controls (the settings page, message boxes) kept their own gray colors.
            // Bridge them now; the first activation still re-does it.
            ApplyThemeOverridesOnTop();

            // SfSkinManager may merge its own brush dictionaries when the main window gets its theme;
            // keep the WolvenKit theme overrides on top of them.
            Activated += OnFirstActivated;

            StartDeferredServiceLoad();

            base.OnStartup(e);
        }

        private static void StartDeferredServiceLoad()
        {
            var thread = new Thread(() =>
            {
                // ~250 ms; cheap, so get it out of the way first
                var cruidService = Locator.Current.GetService<CRUIDService>();
                cruidService?.Load();

                // ~5 000 ms
                var hashService = Locator.Current.GetService<IHashService>();
                hashService?.Load();
            })
            {
                Name = "WolvenKit.DeferredServiceLoad",
                Priority = ThreadPriority.BelowNormal,
                IsBackground = true
            };

            thread.Start();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Log.Information("Exiting application...");
            Log.CloseAndFlush();

            base.OnExit(e);
        }

        private IServiceProvider Container { get; set; }

        private IHost _host;

        private void Init()
        {
            // Set application licenses.
            Initializations.InitializeLicenses();
            //protobuf
            //RuntimeTypeModel.Default[typeof(IGameArchive)].AddSubType(20, typeof(Archive));

            _host = GenericHost.CreateHostBuilder().Build();

            // Since MS DI container is a different type,
            // we need to re-register the built container with Splat again
            Container = _host.Services;
            Container.UseMicrosoftDependencyResolver();

            MoveOldLogs();

            var path = Path.Combine(ISettingsManager.GetLogsDir(), "applog.txt");
            var outputTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}";

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
#if DEBUG

                .WriteTo.Async(a => a.Console(), bufferSize: 1000)
#endif
                .WriteTo.MySink(_host.Services.GetService<MySink>())
                .WriteTo.Async(
                    a => a.File(
                        path,
                        outputTemplate: outputTemplate,
                        rollingInterval: RollingInterval.Day,
                        fileSizeLimitBytes: 100 * 1000 * 1024, // MaxFileSize: 100 MB
                        retainedFileCountLimit: 10,
                        buffered: true, // Allow internal buffering.
                        flushToDiskInterval: TimeSpan.FromMinutes(1)), // Write once per minute.
                    bufferSize: 1000)
                .CreateLogger();
        }

        private void MoveOldLogs()
        {
            var logFolder = ISettingsManager.GetLogsDir();

            var existingLogs = Directory.GetFiles(logFolder, "*.txt");

            foreach (var file in Directory.GetFiles(ISettingsManager.GetAppData(), "applog*.txt", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(file);
                var destFileName = Path.Combine(logFolder, fileName);

                var rotatingIndex = 1;

                while (existingLogs.Contains(destFileName))
                {
                    destFileName = Path.Combine(logFolder, $"{fileName.Replace(".txt", "")}_{rotatingIndex:D3}.txt");
                    rotatingIndex++;
                }

                FileHelper.SafeMove(file, destFileName);
            }
        }

        private void OnFirstActivated(object sender, EventArgs e)
        {
            Activated -= OnFirstActivated;
            ApplyThemeOverridesOnTop();
        }

        /// <summary>The theme dictionary back on top, and the theme colors copied to the AdonisUI / MahApps keys.</summary>
        private void ApplyThemeOverridesOnTop()
        {
            _themeService.EnsureResourcesOnTop();
            Container.GetRequiredService<WolvenKit.Helpers.AdonisThemeBridge>().Apply();
        }

        private MaterialDarkThemeSettings BuildTheme(ThemeDto theme)
        {
            var accentForeground = _themeService.ResolveReadableAccentForeground(theme);

            var settings = new MaterialDarkThemeSettings
            {
                PrimaryBackground = new SolidColorBrush(_themeService.ResolveAccent(theme)),
                BodyFontSize = 11 * _settingsManager.UiScalePercentage,
                HeaderFontSize = 14 * _settingsManager.UiScalePercentage,
                SubHeaderFontSize = 13 * _settingsManager.UiScalePercentage,
                TitleFontSize = 13 * _settingsManager.UiScalePercentage,
                SubTitleFontSize = 12 * _settingsManager.UiScalePercentage,
                BodyAltFontSize = 11 * _settingsManager.UiScalePercentage,
                FontFamily = new FontFamily("Segoe UI")
            };

            settings.PrimaryForeground = new SolidColorBrush(accentForeground ?? Colors.White);
            return settings;
        }

        // MaterialDark templates use typed dynamic keys in addition to the string
        // palette. Let the installed skin compute its own shades and opacity steps.
        private void RefreshMaterialAccent(MaterialDarkThemeSettings palette)
        {
            static ThemeKey Key(string name) => new() { Theme = typeof(MaterialDarkSkinHelper), Key = name };

            void Publish(string name, Brush brush, bool publishColor = false)
            {
                Resources[Key(name)] = brush;
                if (publishColor && brush is SolidColorBrush solid)
                    Resources[Key(name + ".Color")] = solid.Color;
            }

            Publish(nameof(palette.PrimaryBackground), palette.PrimaryBackground, publishColor: true);
            Publish(nameof(palette.PrimaryBackgroundOpacity), palette.PrimaryBackgroundOpacity);
            Publish(nameof(palette.PrimaryBackgroundOpacity2), palette.PrimaryBackgroundOpacity2, publishColor: true);
            Publish(nameof(palette.PrimaryBackgroundOpacity3), palette.PrimaryBackgroundOpacity3);
            Publish(nameof(palette.PrimaryColorForeground), palette.PrimaryColorForeground);
            Publish(nameof(palette.PrimaryDarkest), palette.PrimaryDarkest);
            Publish(nameof(palette.PrimaryDarken), palette.PrimaryDarken, publishColor: true);
            Publish(nameof(palette.PrimaryDark), palette.PrimaryDark, publishColor: true);
            Publish(nameof(palette.PrimaryLight), palette.PrimaryLight);
            Publish(nameof(palette.PrimaryLighten), palette.PrimaryLighten);
            Publish(nameof(palette.PrimaryLightest), palette.PrimaryLightest, publishColor: true);
            Publish(nameof(palette.PrimaryForeground), palette.PrimaryForeground, publishColor: true);
            if (palette.PrimaryForeground is SolidColorBrush foreground)
                Publish("PrimaryForegroundDisabled", new SolidColorBrush(foreground.Color) { Opacity = 137d / 255 });
        }

        // NOTE: used for debug environment
        private void UpdateTheme()
        {
            var window = Application.Current.MainWindow;
            // NOTE: trick SfSkinManager to unregister current ThemeSettings.
            var theme = SfSkinManager.GetTheme(window);

            theme.ThemeName = "";
            var themeSettings = BuildTheme(_themeService.Current);

            SfSkinManager.RegisterThemeSettings("MaterialDark", themeSettings);
            SfSkinManager.ApplyStylesOnApplication = true;
            SfSkinManager.SetTheme(window, new Theme("MaterialDark"));
            RefreshMaterialAccent(themeSettings);
            _themeService.EnsureResourcesOnTop();
            window.InvalidateVisual();
            window.UpdateLayout();
            // Keep the root participating in layout during the hidden UpdateLayout pass.
            window.Visibility = Visibility.Hidden;

            Task.Delay(1000).ContinueWith(_ =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    window.InvalidateVisual();
                    window.UpdateLayout();
                    window.Visibility = Visibility.Visible;
                });
            });
        }

        private void OnUiScaleChanged()
        {
            DispatcherHelper.RunOnMainThread(async () =>
            {
#if DEBUG
                // NOTE: Allow dynamic scaling to speed-up workflow when working on UI.
                //       You might need to restart manually in some cases.
                UpdateTheme();
                await Task.CompletedTask;
#else
                await Interactions.ShowMessageBoxAsync("WolvenKit will restart to apply UI changes.", "Restart to scale UI", WMessageBoxButtons.Ok);
                ProcessHelper.Restart(Current);
#endif
            });
        }

        private static readonly Stopwatch s_themeSwitchWatch = new();

        private void OnThemeChanging()
        {
            s_themeSwitchWatch.Restart();
            Locator.Current.GetService<INotificationService>()?.Info($"Applying theme \"{_themeService.Current.Name}\"… WolvenKit may freeze for a few seconds.");
            if (Locator.Current.GetService<IProgressService<double>>() is { } progress)
            {
                progress.IsIndeterminate = true;
                progress.Status = EStatus.Running;
            }
        }

        /// <summary>
        /// Puts the themed Cut / Copy / Paste menu (App.Styles.xaml, a new one each time) on a text input that has
        /// no context menu, so WPF doesn't build its system menu for it.
        /// </summary>
        private static void GiveTextInputThemedMenu(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Primitives.TextBoxBase { ContextMenu: null } input &&
                Current?.TryFindResource("WolvenKitTextEditContextMenu") is System.Windows.Controls.ContextMenu menu)
            {
                input.SetCurrentValue(FrameworkElement.ContextMenuProperty, menu);
            }
        }

        private void OnPaletteApplied(ThemeDto theme)
        {
            try
            {
                RefreshMaterialAccent(BuildTheme(theme));
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Could not update Syncfusion colors for {theme.Name}: {ex.Message}");
                _loggerService.Debug(ex.ToString());
            }
        }

        private void OnThemeChanged()
        {
            try
            {
                // ThemeService has already patched the palette. Reinstalling MaterialDark
                // removes application styles while WPF is recycling item containers.
                WolvenKit.App.ViewModels.GraphEditor.Nodes.GraphNodeStyling.ClearBrushCache();
                Container.GetRequiredService<WolvenKit.Helpers.AdonisThemeBridge>().Apply();
                QueuePropertyGridRefresh();
                _loggerService.Info($"Theme \"{_themeService.Current.Name}\" applied in {s_themeSwitchWatch.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Could not apply the theme without restart: {ex.Message}");
                _loggerService.Debug(ex.ToString());
                _ = Interactions.ShowMessageBoxAsync(
                    "The theme could not be applied completely. Restart WolvenKit to see it everywhere.",
                    "Theme",
                    WMessageBoxButtons.Ok);
            }
            finally
            {
                if (Locator.Current.GetService<IProgressService<double>>() is { } progress)
                {
                    progress.IsIndeterminate = false;
                    progress.Status = EStatus.Ready;
                }
            }
        }

        private bool _gridRefreshQueued;

        private void QueuePropertyGridRefresh()
        {
            if (_gridRefreshQueued) return;
            _gridRefreshQueued = true;
            Dispatcher.InvokeAsync(() =>
            {
                _gridRefreshQueued = false;
                // Property grids resolve static brushes when their styles are created.
                WolvenKit.Helpers.SyncfusionFreshStyles.RefreshPropertyGrids(_loggerService);
                _loggerService.Debug($"Themes: palette refresh done in {s_themeSwitchWatch.ElapsedMilliseconds} ms without reinstalling the skin.");
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        //https://stackoverflow.com/a/46804709/16407587
        private void SetupExceptionHandling()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogUnhandledException((Exception)e.ExceptionObject, "AppDomain.CurrentDomain.UnhandledException");
                if (e.IsTerminating) // And we have no choice but to exit, flush/write any pending logs.
                {
                    Log.CloseAndFlush();
                }
            };

            DispatcherUnhandledException += (s, e) =>
            {
                LogUnhandledException(e.Exception, "Application.Current.DispatcherUnhandledException");
                e.Handled = true;
            };

            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                LogUnhandledException(e.Exception, "TaskScheduler.UnobservedTaskException");
                e.SetObserved();
            };

            RxApp.DefaultExceptionHandler = new DefaultObserverExceptionHandler();
        }

        /// <summary>
        /// This isn't great but can used until each TaskCommand ThrownExceptions can be properly subscribed to.
        /// </summary>
        // https://www.reactiveui.net/docs/handbook/default-exception-handler/
        public class DefaultObserverExceptionHandler : IObserver<Exception>
        {
            public void OnNext(Exception ex)
            {
                if (Debugger.IsAttached) // If we're debugging, break.
                {
                    Debugger.Break();
                }

                LogUnhandledException(ex, "RxApp.DefaultExceptionHandler");
            }

            public void OnError(Exception ex)
            {
                if (Debugger.IsAttached) // If we're debugging, break.
                {
                    Debugger.Break();
                }

                LogUnhandledException(ex, "RxApp.DefaultExceptionHandler");
            }

            public void OnCompleted()
            {
                if (Debugger.IsAttached) // If we're debugging, break.
                {
                    Debugger.Break();
                }
            }
        }

        private static void LogUnhandledException(Exception exception, string source)
        {
            var _logger = Splat.Locator.Current.GetService<ILoggerService>();
            if (_logger == null)
            {
                return;
            }

            var message = $"Unhandled exception ({source})";
            try
            {
                var assemblyName = System.Reflection.Assembly.GetExecutingAssembly().GetName();
                message = string.Format("Unhandled exception in {0} v{1}", assemblyName.Name, assemblyName.Version);
                _logger.Error(message);
            }
            catch (Exception ex)
            {
                _logger.Error(ex);
            }
            finally
            {
                var isInner = false;
                while (exception != null)
                {
                    if (isInner)
                    {
                        _logger.Error("--------- InnerException ---------");
                    }
                    _logger.Error(exception);

                    exception = exception.InnerException;
                    isInner = true;
                }
                //Application.Current.Shutdown();
            }
        }
    }
}
