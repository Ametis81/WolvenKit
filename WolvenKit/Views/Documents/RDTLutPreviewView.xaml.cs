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
    private Reference _custom;
    private ColorLut3D _lut;
    private CancellationTokenSource _pending;
    private int[] _before;
    private int[] _after;
    private int _width;
    private int _height;

    public RDTLutPreviewView()
    {
        InitializeComponent();
        Loaded += (_, _) => InitializePreview();
        Unloaded += (_, _) => _pending?.Cancel();
        DataContextChanged += (_, _) => InitializePreview();
        SourceChoice.SelectionChanged += (_, _) => SelectReference();
        EncodingChoice.SelectionChanged += (_, _) => Refresh();
        Exposure.ValueChanged += (_, _) => Refresh();
        Intensity.ValueChanged += (_, _) => Refresh();
        Split.ValueChanged += (_, _) => UpdateSplit();
    }

    private void InitializePreview()
    {
        if (!IsLoaded)
        {
            return;
        }
        _pending?.Cancel();
        _lut = null;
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
            _lut = ColorLut3D.FromTexture(texture);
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
        _reference = SourceChoice.SelectedIndex == 2 ? _custom :
            new Reference(960, 544, LutPreviewRenderer.Chart(960, 544, SourceChoice.SelectedIndex == 1));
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
            if (width >= height)
            {
                image.DecodePixelWidth = Math.Min(width, 1600);
            }
            else
            {
                image.DecodePixelHeight = Math.Min(height, 1600);
            }
            image.EndInit();
            var source = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
            var pixels = new int[checked(source.PixelWidth * source.PixelHeight)];
            source.CopyPixels(pixels, source.PixelWidth * 4, 0);
            _custom = new Reference(source.PixelWidth, source.PixelHeight, pixels);
            SetText(FileLabel, $"{Path.GetFileName(dialog.FileName)} · {_custom.Width} × {_custom.Height}");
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
        if (!IsLoaded || _lut is not { } lut || _reference is not { } source)
        {
            return;
        }

        _pending?.Cancel();
        using var request = new CancellationTokenSource();
        _pending = request;
        var token = request.Token;
        var ev = (float)Exposure.Value;
        var strength = (float)Intensity.Value / 100;
        var log = EncodingChoice.SelectedIndex == 1;
        try
        {
            SetText(Status, "Rendering…");
            await Task.Delay(75, token);
            var result = await Task.Run(() => LutPreviewRenderer.Render(source.Pixels, lut, ev, strength, log, token), token);
            token.ThrowIfCancellationRequested();
            _width = source.Width;
            _height = source.Height;
            _before = result.Before;
            _after = result.After;
            Surface.SetCurrentValue(WidthProperty, (double)_width);
            Surface.SetCurrentValue(HeightProperty, (double)_height);
            Original.SetCurrentValue(Image.SourceProperty, Bitmap(_before));
            Graded.SetCurrentValue(Image.SourceProperty, Bitmap(_after));
            UpdateSplit();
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
        var x = Split.Value * _width;
        Crop.SetCurrentValue(RectangleGeometry.RectProperty, new Rect(x, 0, _width - x, _height));
        Divider.SetCurrentValue(MarginProperty, new Thickness(x - 2, 0, 0, 0));
        Divider.SetCurrentValue(OpacityProperty, x > 0 && x < _width ? 1d : 0d);
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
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
        if (Surface.IsMouseCaptured)
        {
            Split.SetCurrentValue(Slider.ValueProperty, Math.Clamp(p.X / _width, 0, 1));
        }
        var i = Math.Clamp((int)p.Y, 0, _height - 1) * _width + Math.Clamp((int)p.X, 0, _width - 1);
        static string ColorText(int rgb) => $"#{rgb:X6}  RGB({rgb >> 16}, {(rgb >> 8) & 255}, {rgb & 255})";
        SetText(Readout, $"Before  {ColorText(_before[i])}     After  {ColorText(_after[i])}");
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        Exposure.SetCurrentValue(Slider.ValueProperty, 0d);
        Intensity.SetCurrentValue(Slider.ValueProperty, 100d);
        Split.SetCurrentValue(Slider.ValueProperty, .5d);
        EncodingChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
    }
}
