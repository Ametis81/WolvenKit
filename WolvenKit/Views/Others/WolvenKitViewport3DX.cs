#nullable enable

using System;
using System.Windows.Input;
using HelixToolkit.Wpf.SharpDX;
using Splat;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Views.Others;

/// <summary>
/// Helix's viewport, safe when Direct3D fails: Helix then drops its render host and only shows the error text, but a
/// click still hit-tests the view cube with no render context and throws (issue #2996: Linux / Proton, where the
/// D3D11 to D3D9Ex to WPF image interop isn't supported). Here a click does nothing until a host renders again, and the
/// error goes to the log once, so a report has the real cause.
/// </summary>
public class WolvenKitViewport3DX : Viewport3DX
{
    private bool _reported;

    public WolvenKitViewport3DX() => RenderExceptionOccurred += (_, e) => Report(e.Exception);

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
}
