using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.Views.Documents;

public partial class RDTLutPreviewView : UserControl
{
    private sealed record Reference(int Width, int Height, int[] Pixels);
    private Reference _reference;
    // Keep only the last reference for this process. No source path is saved.
    private static Reference s_custom;
    private static string s_label;
    private static int s_choice;
    private LutPreviewGpu _gpu;
    private bool _rendering;
    private bool _dirty;
    private bool _failed;
    private double _zoom = 1;
    private Vector _offset;
    private Point? _pan;
    private double _scale = 1;
    private double _left;
    private double _lastSplit = .5;
    private ColorLut3D _lut;
    private CubeBounds _bounds;
    private CancellationTokenSource _pending;
    private int[] _before;
    private int[] _after;
    private int _width;
    private int _height;

    public RDTLutPreviewView()
    {
        InitializeComponent();
        Mode.SelectionChanged += (_, _) => ChangeMode();
        ProjectionChoice.SelectionChanged += (_, _) =>
        {
            LensPanel.SetCurrentValue(VisibilityProperty, ProjectionChoice.SelectedIndex == 0
                ? Visibility.Visible : Visibility.Collapsed);
            DrawCube();
        };
        FieldOfView.ValueChanged += (_, _) => DrawCube();
        Plot.SelectionChanged += (_, _) => FitCube();
        RangeChoice.SelectionChanged += (_, _) => FitCube();
        ReferenceAxis.Click += (_, _) => DrawCube();
        PrecisionChoice.SelectionChanged += (_, _) => RebuildCube();
        Highlight.SelectionChanged += (_, _) => DrawCube();
        Neutral.Click += (_, _) => DrawCube();
        ShowFrame.Click += (_, _) => DrawCube();
        ToneChoice.SelectionChanged += (_, _) =>
        {
            PreLut.SetCurrentValue(VisibilityProperty, ToneChoice.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed);
            LottesTools.SetCurrentValue(VisibilityProperty, ToneChoice.SelectedIndex == (int)LutTone.Lottes ? Visibility.Visible : Visibility.Collapsed);
            Refresh();
        };
        PreLut.Click += (_, _) => Refresh();
        foreach (var slider in new[] { CurveContrast, CurveMidIn, CurveMidOut, CurvePeak })
        {
            slider.ValueChanged += (_, _) => Refresh();
        }
        Density.ValueChanged += (_, _) => RebuildCube();
        Radius.ValueChanged += (_, _) => DrawCube();
        Loaded += (_, _) => InitializePreview();
        Unloaded += (_, _) => ReleasePreview();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                ReleasePreview();
            }
            else if (IsLoaded)
            {
                InitializePreview();
            }
        };
        Acceleration.Click += (_, _) =>
        {
            _failed = false;
            Refresh();
        };
        DataContextChanged += (_, _) => InitializePreview();
        SourceChoice.SelectionChanged += (_, _) => SelectReference();
        OutputChoice.SelectionChanged += (_, _) => Refresh();
        EncodingChoice.SelectionChanged += (_, _) => Refresh();
        Exposure.ValueChanged += (_, _) => Refresh();
        Intensity.ValueChanged += (_, _) => Refresh();
        Split.ValueChanged += (_, _) => UpdateSplit();
    }

    private void ReleasePreview()
    {
        _pending?.Cancel();
        _dirty = false;
        if (!_rendering)
        {
            _gpu?.Dispose();
            _gpu = null;
        }
        _reference = null;
        _lut = null;
        RangeWarning.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        ClearCube();
        _before = _after = null;
        _width = _height = 0;
        Original.SetCurrentValue(Image.SourceProperty, null);
        Graded.SetCurrentValue(Image.SourceProperty, null);
    }

    private void InitializePreview()
    {
        if (!IsLoaded || !IsVisible)
        {
            return;
        }
        _pending?.Cancel();
        _lut = null;
        RangeWarning.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        ClearCube();
        _width = _height = 0;
        _before = _after = null;
        Original.SetCurrentValue(Image.SourceProperty, null);
        Graded.SetCurrentValue(Image.SourceProperty, null);
        SetText(Readout, "");
        SetText(Status, "");
        SetText(Info, "");
        if (DataContext is not RDTLutPreviewViewModel vm)
        {
            return;
        }

        var texture = vm.Texture;
        SetText(Info, $"{texture.Width}³  ·  {texture.Setup.RawFormat}");
        try
        {
            Custom.SetCurrentValue(IsEnabledProperty, s_custom != null);
            SourceChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, s_choice);
            _lut = ColorLut3D.FromTexture(texture);
            _bounds = CubeBounds.Measure(_lut);
            if (_bounds.Outside > 0 || _bounds.NearBoundary > 0)
            {
                var total = _lut.Samples.Length;
                SetText(RangeTitle, _bounds.Outside > 0 ? "LUT outside 0–1" : "Near range limits");
                SetText(RangeDetails, $"{_bounds.Outside:N0} of {total:N0} entries ({(double)_bounds.Outside / total:P1}) " +
                    $"exceed 0–1 by more than 0.00001. {_bounds.NearBoundary:N0} within tolerance excluded." +
                    (_bounds.Outside > 0 ? " HDR values may clip in SDR." : ""));
                RangeWarning.SetCurrentValue(VisibilityProperty, Visibility.Visible);
            }
            Density.SetCurrentValue(Slider.MaximumProperty, (double)Math.Min(LutCubeRenderer.MaxGrid, _lut.Size));
            RebuildCube();
            SelectReference();
        }
        catch (Exception ex)
        {
            SetText(Status, $"Cannot read this LUT. {ex.Message}");
        }
    }

    private static void SetText(TextBlock block, string text) => block.SetCurrentValue(TextBlock.TextProperty, text);

    private void SelectReference()
    {
        if (_lut is null)
        {
            return;
        }
        s_choice = SourceChoice.SelectedIndex;
        SetText(FileLabel, s_choice == 2 ? s_label : "");
        _reference = s_choice == 2 ? s_custom :
            new Reference(960, 544, LutPreviewRenderer.Chart(960, 544, SourceChoice.SelectedIndex == 1));
        Fit();
        Refresh();
    }

    private void OpenImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Reference images|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(dialog.FileName);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            // Keep UHD and DCI 4K intact. Bound square images and D3D11 dispatch size.
            var edge = LoadSize.SelectedIndex == 0 ? 4096 : 1600;
            var scale = Math.Min(1d, Math.Min((double)edge / Math.Max(width, height),
                Math.Sqrt(4096d * 2304 / ((double)width * height))));
            if (width >= height)
            {
                image.DecodePixelWidth = Math.Max(1, (int)(width * scale));
            }
            else
            {
                image.DecodePixelHeight = Math.Max(1, (int)(height * scale));
            }
            image.EndInit();
            var source = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
            var pixels = new int[checked(source.PixelWidth * source.PixelHeight)];
            source.CopyPixels(pixels, source.PixelWidth * 4, 0);
            s_custom = new Reference(source.PixelWidth, source.PixelHeight, pixels);
            s_label = $"{Path.GetFileName(dialog.FileName)} · {s_custom.Width} × {s_custom.Height}";
            Custom.SetCurrentValue(IsEnabledProperty, true);
            SourceChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, 2);
            SelectReference();
        }
        catch (Exception ex)
        {
            SetText(Status, $"Cannot load image. {ex.Message}");
        }
    }

    private async void Refresh()
    {
        if (!IsVisible || _lut == null || _reference == null)
        {
            return;
        }

        // Coalesce slider events. Never starve the preview by cancelling every frame.
        _dirty = true;
        if (_rendering)
        {
            return;
        }
        _rendering = true;
        try
        {
            while (_dirty && IsVisible && _lut != null && _reference != null)
            {
                _dirty = false;
                await RenderFrame(_lut, _reference);
            }
        }
        finally
        {
            _rendering = false;
            if (!IsVisible || _lut == null)
            {
                _gpu?.Dispose();
                _gpu = null;
            }
        }
    }

    private async Task RenderFrame(ColorLut3D lut, Reference source)
    {
        using var request = new CancellationTokenSource();
        _pending = request;
        var token = request.Token;
        var useGpu = Acceleration.IsChecked == true && !_failed;
        var ev = (float)Exposure.Value;
        var strength = (float)Intensity.Value / 100;
        var mode = (LutInput)EncodingChoice.SelectedIndex;
        var output = (LutOutput)OutputChoice.SelectedIndex;
        var curve = LutCurve.Create((LutTone)ToneChoice.SelectedIndex, PreLut.IsChecked == true,
            (float)CurveContrast.Value, (float)CurveMidIn.Value, (float)CurveMidOut.Value, (float)CurvePeak.Value);
        try
        {
            var result = await Task.Run(() =>
            {
                if (useGpu)
                {
                    try
                    {
                        _gpu ??= new LutPreviewGpu();
                        return _gpu.Render(source.Pixels, lut, ev, strength, mode, output, curve);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning($"LUT preview GPU fallback: {ex.Message}");
                        _failed = true;
                        _gpu?.Dispose();
                        _gpu = null;
                    }
                }
                return LutPreviewRenderer.Render(source.Pixels, lut, ev, strength, mode, output, token, curve);
            }, token);
            token.ThrowIfCancellationRequested();
            if (source != _reference || _lut != lut)
            {
                return;
            }
            SetText(Backend, _failed ? "CPU · GPU unavailable" : useGpu ? "GPU · Direct3D 11" : "CPU");
            _width = source.Width;
            _height = source.Height;
            _before = result.Before;
            _after = result.After;
            Surface.SetCurrentValue(WidthProperty, (double)_width);
            Surface.SetCurrentValue(HeightProperty, (double)_height);
            Original.SetCurrentValue(Image.SourceProperty, Bitmap(_before));
            Graded.SetCurrentValue(Image.SourceProperty, Bitmap(_after));
            LayoutImage();
            SetText(Readout, "Move over the image to inspect RGB and HEX.");
            SetText(Status, "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer request owns the preview.
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                SetText(Status, ex.Message);
            }
        }
        finally
        {
            if (_pending == request)
            {
                _pending = null;
            }
        }
    }

    private BitmapSource Bitmap(int[] pixels) =>
        BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Bgr32, null, pixels, _width * 4);

    private void UpdateSplit()
    {
        if (Split.Value is > 0 and < 1)
        {
            _lastSplit = Split.Value;
        }
        var start = Math.Max(0, -_left / _scale);
        var end = Math.Min(_width, (Viewport.ActualWidth - _left) / _scale);
        var x = Math.Clamp(start + Split.Value * (end - start), 0, _width);
        Divider.SetCurrentValue(WidthProperty, Math.Max(2, 4 / _scale));
        Crop.SetCurrentValue(RectangleGeometry.RectProperty, new Rect(x, 0, _width - x, _height));
        Divider.SetCurrentValue(MarginProperty, new Thickness(x - Divider.Width / 2, 0, 0, 0));
        Divider.SetCurrentValue(OpacityProperty, Split.Value is > 0 and < 1 ? 1d : 0d);
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Fit();
            Split.SetCurrentValue(Slider.ValueProperty, _dragStart);
            return;
        }
        _dragStart = Split.Value;
        Surface.CaptureMouse();
        Inspect(sender, e);
    }

    private void EndDrag(object sender, MouseButtonEventArgs e) => Surface.ReleaseMouseCapture();

    private void Inspect(object sender, MouseEventArgs e)
    {
        if (_width == 0 || _height == 0)
        {
            return;
        }

        var p = e.GetPosition(Surface);
        if (Surface.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            Split.SetCurrentValue(Slider.ValueProperty, Math.Clamp((e.GetPosition(Viewport).X - Math.Max(0, _left)) / Math.Max(1, Math.Min(Viewport.ActualWidth, _width * _scale)), 0, 1));
        }
        var i = Math.Clamp((int)p.Y, 0, _height - 1) * _width + Math.Clamp((int)p.X, 0, _width - 1);
        static string ColorText(int rgb) => $"#{rgb:X6}  RGB({rgb >> 16}, {(rgb >> 8) & 255}, {rgb & 255})";
        SetText(Readout, $"Before  {ColorText(_before[i])}     After  {ColorText(_after[i])}");
    }

    private void UseSdr(object sender, RoutedEventArgs e) => ApplyPreset(LutInput.Direct, LutTone.None);
    private void UseHdr(object sender, RoutedEventArgs e) => ApplyPreset(LutInput.Direct, LutTone.Aces);
    private void Reset(object sender, RoutedEventArgs e)
    {
        ApplyPreset(LutInput.SrgbToLinear, LutTone.None);
        Split.SetCurrentValue(Slider.ValueProperty, .5d);
    }

    private void ApplyPreset(LutInput input, LutTone tone)
    {
        PreLut.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        ToneChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, (int)tone);
        CurveContrast.SetCurrentValue(Slider.ValueProperty, 1.25d);
        CurveMidIn.SetCurrentValue(Slider.ValueProperty, 0.5d);
        CurveMidOut.SetCurrentValue(Slider.ValueProperty, 0.5d);
        CurvePeak.SetCurrentValue(Slider.ValueProperty, 100d);

        Exposure.SetCurrentValue(Slider.ValueProperty, 0d);
        Intensity.SetCurrentValue(Slider.ValueProperty, 100d);
        OutputChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
        EncodingChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, (int)input);
        Refresh();
    }

    private double _dragStart;
    private void ShowBefore(object sender, RoutedEventArgs e) => Split.SetCurrentValue(Slider.ValueProperty, 1d);
    private void ShowAfter(object sender, RoutedEventArgs e) => Split.SetCurrentValue(Slider.ValueProperty, 0d);
    private void ShowSplit(object sender, RoutedEventArgs e) => Split.SetCurrentValue(Slider.ValueProperty, _lastSplit);
    private void FitClick(object sender, RoutedEventArgs e) => Fit();
    private void Resize(object sender, SizeChangedEventArgs e) => LayoutImage();

    private void Fit()
    {
        _zoom = 1;
        _offset = default;
        LayoutImage();
    }

    private void LayoutImage()
    {
        var w = Viewport.ActualWidth;
        var h = Viewport.ActualHeight;
        if (w <= 0 || h <= 0 || _width == 0)
        {
            return;
        }

        _scale = _zoom * Math.Min(w / _width, h / _height);
        var dx = (w - _width * _scale) / 2;
        var dy = (h - _height * _scale) / 2;
        _offset.X = Math.Clamp(_offset.X, Math.Min(0, dx), Math.Max(0, -dx));
        _offset.Y = Math.Clamp(_offset.Y, Math.Min(0, dy), Math.Max(0, -dy));
        _left = dx + _offset.X;
        TransformImage.SetCurrentValue(MatrixTransform.MatrixProperty,
            new Matrix(_scale, 0, 0, _scale, _left, dy + _offset.Y));
        SetText(ZoomLabel, $"{_zoom:0.##}×");
        UpdateSplit();
    }

    private void Zoom(object sender, MouseWheelEventArgs e)
    {
        var next = Math.Clamp(_zoom * Math.Pow(1.2, e.Delta / 120d), 1, 16);
        var cursor = e.GetPosition(Viewport) - new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);
        _offset = cursor + (_offset - cursor) * (next / _zoom);
        _zoom = next;
        LayoutImage();
        e.Handled = true;
    }

    private void BeginPan(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && Viewport.CaptureMouse())
        {
            _pan = e.GetPosition(Viewport);
            e.Handled = true;
        }
    }

    private void Pan(object sender, MouseEventArgs e)
    {
        if (_pan is { } previous)
        {
            var next = e.GetPosition(Viewport);
            _offset += next - previous;
            _pan = next;
            LayoutImage();
        }
    }

    private void FinishPan(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            Viewport.ReleaseMouseCapture();
        }
    }

    private void StopPan(object sender, MouseEventArgs e) => _pan = null;
}
