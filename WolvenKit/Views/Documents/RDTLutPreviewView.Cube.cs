using System;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WolvenKit.App.Helpers;

namespace WolvenKit.Views.Documents;

public partial class RDTLutPreviewView
{
    private const int Side = 900;
    private LutCubeRenderer _cube;
    private WriteableBitmap _bitmap;
    private Point _previous;
    private Vector2 _shift;
    private bool _moving;
    private CubeBounds? _bounds;
    private float _yaw = -.55f;
    private float _pitch = .35f;
    private float _magnification = 1;

    private void ChangeMode()
    {
        var cube = Mode.SelectedIndex == 1;
        var plotVisibility = cube ? Visibility.Visible : Visibility.Collapsed;
        var imageVisibility = cube ? Visibility.Collapsed : Visibility.Visible;
        CubeTools.SetCurrentValue(VisibilityProperty, plotVisibility);
        CubePanel.SetCurrentValue(VisibilityProperty, plotVisibility);
        ImageTools.SetCurrentValue(VisibilityProperty, imageVisibility);
        ImagePanel.SetCurrentValue(VisibilityProperty, imageVisibility);
        RebuildCube();
    }

    private void ClearCube()
    {
        if (_lut == null) _bounds = null;
        _cube = null;
        _bitmap = null;
        Dots.SetCurrentValue(Image.SourceProperty, null);
        FrameLines.Children.Clear();
        SetText(CubeReadout, "");
        SetText(CubeStats, "");
    }

    private void RebuildCube()
    {
        if (_lut == null || Mode.SelectedIndex != 1)
        {
            ClearCube();
            return;
        }

        _bounds ??= CubeBounds.Measure(_lut);
        _cube = new LutCubeRenderer(_lut, (int)Density.Value, Side);
        _bitmap ??= new WriteableBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32, null);
        Dots.SetCurrentValue(Image.SourceProperty, _bitmap);
        DrawCube();
    }

    private void FitCube()
    {
        _shift = Vector2.Zero;
        _magnification = 1;
        DrawCube();
    }

    private void DrawCube()
    {
        if (_cube == null)
        {
            return;
        }

        var output = Plot.SelectedIndex == 1;
        RangeChoice.SetCurrentValue(IsEnabledProperty, output);
        var range = (CubeRange)RangeChoice.SelectedIndex;
        var bounds = _bounds.Value;
        var raw = output && range == CubeRange.Raw;
        var low = raw ? Vector3.Min(bounds.Min, Vector3.Zero) : Vector3.Zero;
        var high = raw ? Vector3.Max(bounds.Max, Vector3.One) : Vector3.One;
        var fov = ProjectionChoice.SelectedIndex == 0 ? (float)FieldOfView.Value : 0;
        var projection = LutCubeRenderer.Camera(low, high, _yaw, _pitch, fov, _magnification, _shift, Side);
        _cube.Draw(projection, output, (int)Radius.Value, range, bounds);
        _bitmap.WritePixels(new Int32Rect(0, 0, Side, Side), _cube.Pixels, Side * 4, 0);
        var total = _lut.Samples.Length;
        static string Triplet(Vector3 c) => $"{c.X:0.###}  {c.Y:0.###}  {c.Z:0.###}";
        SetText(CubeStats, $"{_cube.Plotted:N0} points  ·  {_magnification:P0}\n\nLUT output · RGB\n" +
            $"Min  {Triplet(bounds.Min)}\nMax  {Triplet(bounds.Max)}\n" +
            $"Outside 0–1  {bounds.Outside:N0} / {total:N0} ({(double)bounds.Outside / total:P1})");
        SetText(CubeReadout, "");

        Vector3 Corner(int i) => LutCubeRenderer.Project(new Vector3(i & 1, (i >> 1) & 1, i >> 2), projection, out _);
        FrameLines.Children.Clear();
        if (ShowFrame.IsChecked != true) return;
        Brush[] brushes = [Brushes.Salmon, Brushes.LightGreen, Brushes.DeepSkyBlue];
        for (var axis = 0; axis < 3; axis++)
        {
            var bit = 1 << axis;
            for (var i = 0; i < 8; i++)
            {
                if ((i & bit) != 0)
                {
                    continue;
                }
                var a = Corner(i);
                var b = Corner(i | bit);
                FrameLines.Children.Add(new Line
                {
                    X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y,
                    Stroke = brushes[axis], StrokeThickness = i == 0 ? 3 : 1.5, Opacity = i == 0 ? 1 : .48
                });
            }
            var end = Corner(bit);
            var label = new TextBlock { Text = "RGB"[axis].ToString(), Foreground = brushes[axis], FontSize = 21 };
            Canvas.SetLeft(label, end.X + (end.X < Side / 2 ? -23 : 10));
            Canvas.SetTop(label, end.Y - 14);
            FrameLines.Children.Add(label);
        }
    }

    private void FrontCamera(object sender, RoutedEventArgs e) => SetCamera(0, 0);
    private void TopCamera(object sender, RoutedEventArgs e) => SetCamera(0, MathF.PI / 2);
    private void SideCamera(object sender, RoutedEventArgs e) => SetCamera(-MathF.PI / 2, 0);

    private void SetCamera(float yaw, float pitch)
    {
        (_yaw, _pitch) = (yaw, pitch);
        FitCube();
    }

    private void ResetCamera(object sender, RoutedEventArgs e)
    {
        FieldOfView.SetCurrentValue(Slider.ValueProperty, 40d);
        SetCamera(-.55f, .35f);
    }

    private void CubeWheel(object sender, MouseWheelEventArgs e)
    {
        _magnification = Math.Clamp(_magnification * MathF.Pow(1.12f, e.Delta / 120f), .1f, 5);
        DrawCube();
        e.Handled = true;
    }

    private void CubeDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Middle)) return;
        _moving = e.ChangedButton == MouseButton.Middle;
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            ResetCamera(sender, e);
            return;
        }
        _previous = e.GetPosition(CubeSurface);
        CubeSurface.CaptureMouse();
    }

    private void CubeUp(object sender, MouseButtonEventArgs e) => CubeSurface.ReleaseMouseCapture();

    private void CubeMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(CubeSurface);
        if (CubeSurface.IsMouseCaptured)
        {
            if (_moving)
            {
                _shift += new Vector2((float)(p.X - _previous.X), (float)(p.Y - _previous.Y));
                _previous = p;
                DrawCube();
                return;
            }
            _yaw += (float)(p.X - _previous.X) * .008f;
            _pitch = Math.Clamp(_pitch + (float)(p.Y - _previous.Y) * .008f, -1.57f, 1.57f);
            _previous = p;
            DrawCube();
            return;
        }

        static string Rgb(Vector3 v) => $"({v.X:F4}, {v.Y:F4}, {v.Z:F4})";
        SetText(CubeReadout, _cube?.Pick((int)p.X, (int)p.Y) is { } node
            ? $"Input  {Rgb(node.Input)}     Output  {Rgb(node.Output)}" : "");
    }
}
