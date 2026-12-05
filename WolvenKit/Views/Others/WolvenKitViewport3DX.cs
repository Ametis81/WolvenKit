#nullable enable

using System;
using System.Windows.Input;
using HelixToolkit.Wpf.SharpDX;
using Splat;
using WolvenKit.App.Services;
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
    private static bool s_adapterLogged;
    private bool _reported;

    public WolvenKitViewport3DX()
    {
        // render to its own window, without the D3D9Ex / WPF image interop Wine may lack (set before the template)
        SetCurrentValue(EnableSwapChainRenderingProperty,
            Locator.Current.GetService<ISettingsManager>()?.UseSwapChainRendering == true);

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
    }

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

    /// <summary>Once per run, after a frame rendered: the adapter and Direct3D level, for reports of preview issues.</summary>
    private void LogAdapter()
    {
        if (s_adapterLogged || EffectsManager?.Device is not { } device)
        {
            return;
        }

        s_adapterLogged = true;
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
