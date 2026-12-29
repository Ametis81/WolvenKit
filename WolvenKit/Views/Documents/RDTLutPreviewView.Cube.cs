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

        _cube = new LutCubeRenderer(_lut, (int)Density.Value, Side);
        _bitmap ??= new WriteableBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32, null);
        Dots.SetCurrentValue(Image.SourceProperty, _bitmap);
        DrawCube();
    }

    private void DrawCube()
    {
        if (_cube == null)
        {
            return;
        }

        var scale = 470 * _magnification;
        var projection = Matrix4x4.CreateTranslation(-.5f, -.5f, -.5f)
            * Matrix4x4.CreateRotationY(_yaw) * Matrix4x4.CreateRotationX(_pitch)
            * Matrix4x4.CreateScale(scale, -scale, 1) * Matrix4x4.CreateTranslation(Side / 2, Side / 2, 0);
        _cube.Draw(projection, Plot.SelectedIndex == 1, (int)Radius.Value);
        _bitmap.WritePixels(new Int32Rect(0, 0, Side, Side), _cube.Pixels, Side * 4, 0);
        SetText(CubeStats, $"{_cube.Count:N0} points  ·  {_magnification:P0}");
        SetText(CubeReadout, "");

        Vector3 Corner(int i) => Vector3.Transform(new Vector3(i & 1, (i >> 1) & 1, i >> 2), projection);
        FrameLines.Children.Clear();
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

    private void ResetCamera(object sender, RoutedEventArgs e)
    {
        (_yaw, _pitch, _magnification) = (-.55f, .35f, 1);
        DrawCube();
    }

    private void CubeWheel(object sender, MouseWheelEventArgs e)
    {
        _magnification = Math.Clamp(_magnification * MathF.Pow(1.12f, e.Delta / 120f), .1f, 5);
        DrawCube();
        e.Handled = true;
    }

    private void CubeDown(object sender, MouseButtonEventArgs e)
    {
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
