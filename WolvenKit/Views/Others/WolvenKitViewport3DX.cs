#nullable enable

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using HelixToolkit.Wpf.SharpDX;
using Splat;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Views.Others;

/// <summary>
/// Helix's viewport, safe when Direct3D fails: Helix then drops its render host, but a click still hit-tests the view
/// cube with no render context and throws (issue #2996: Linux / Proton, where the D3D11 to D3D9Ex to WPF image interop
/// isn't supported). Here a click does nothing until a host renders again, the viewport says what failed in a few
/// words, and the error goes to the log once; the graphics adapter it renders with is logged once too.
/// </summary>
public class WolvenKitViewport3DX : Viewport3DX
{
    /// <summary>The modes (swap chain or not) whose adapter was logged since the setting last changed.</summary>
    private static readonly bool[] s_adapterLogged = new bool[2];
    private static bool s_watchingSetting;
    private bool _reported;
    private AppViewModel? _app;

    public WolvenKitViewport3DX()
    {
        // render to its own window, without the D3D9Ex / WPF image interop Wine may lack (set before the template)
        var settings = Locator.Current.GetService<ISettingsManager>();
        SetCurrentValue(EnableSwapChainRenderingProperty, settings?.UseSwapChainRendering == true);
        if (settings is not null && !s_watchingSetting)
        {
            // switched: the next preview opened logs its adapter again, in the mode it renders with
            s_watchingSetting = true;
            settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ISettingsManager.UseSwapChainRendering))
                {
                    Array.Clear(s_adapterLogged);
                }
            };
        }

        RenderExceptionOccurred += (_, e) =>
        {
            Report(e.Exception);

            // instead of the whole exception in the viewport (Helix's text when nobody handles it)
            SetCurrentValue(MessageTextProperty,
                "3D preview can't render: Direct3D 11 failed (see the log).\n" +
                "On Linux / Proton, the prefix needs working Direct3D 11 (DXVK); " +
                "try Settings > Display > render to their own window (swap chain).");
            e.Handled = true;
        };
        OnRendered += (_, _) => LogAdapter();

        // a swap chain draws its own window over everything WPF draws in this one: hidden while the home page
        // (settings) or a dialog is shown over it
        Loaded += (_, _) =>
        {
            if (!EnableSwapChainRendering || _app is not null)
            {
                return;
            }

            _app = Locator.Current.GetService<AppViewModel>();
            if (_app is not null)
            {
                _app.PropertyChanged += OnAppPropertyChanged;
                UpdateCovered();
            }
        };
        Unloaded += (_, _) =>
        {
            if (_app is not null)
            {
                _app.PropertyChanged -= OnAppPropertyChanged;
                _app = null;
            }
        };
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppViewModel.IsOverlayShown) or nameof(AppViewModel.IsDialogShown))
        {
            Dispatcher.BeginInvoke(new Action(UpdateCovered));
        }
    }

    private void UpdateCovered() =>
        SetCurrentValue(VisibilityProperty,
            _app is { IsOverlayShown: true } or { IsDialogShown: true } ? Visibility.Hidden : Visibility.Visible);

    /// <summary>Whether Direct3D renders here: false after a render error (Helix removed its host).</summary>
    public bool CanRender => RenderContext is not null;

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (!CanRender)
        {
            return;
        }

        base.OnPreviewMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!CanRender)
        {
            return;
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (!CanRender)
        {
            return;
        }

        base.OnMouseUp(e);
    }

    private void Report(Exception exception)
    {
        if (_reported)
        {
            return;
        }

        _reported = true;
        var logger = Locator.Current.GetService<ILoggerService>();
        logger?.Error("The 3D preview can't render (Direct3D 11 failed). On Linux / Proton, 3D previews need a prefix " +
                      "with working Direct3D 11 (DXVK).");
        logger?.Error(exception);
    }

    /// <summary>
    /// Once per mode (and again after the setting changes), after a frame rendered: the adapter and Direct3D level,
    /// for reports of preview issues.
    /// </summary>
    private void LogAdapter()
    {
        var mode = EnableSwapChainRendering ? 1 : 0;
        if (s_adapterLogged[mode] || EffectsManager?.Device is not { } device)
        {
            return;
        }

        s_adapterLogged[mode] = true;
        try
        {
            using var dxgiDevice = device.QueryInterface<SharpDX.DXGI.Device>();
            using var adapter = dxgiDevice.Adapter;
            Locator.Current.GetService<ILoggerService>()?.Info(
                $"3D previews render with {adapter.Description.Description.TrimEnd('\0')} ({device.FeatureLevel}" +
                (EnableSwapChainRendering ? ", swap chain)" : ")"));
        }
        catch (SharpDX.SharpDXException)
        {
            // only for the log
        }
    }
}
