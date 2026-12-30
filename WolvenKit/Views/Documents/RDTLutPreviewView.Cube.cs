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
    private const int PageSize = 150;
    private LutCubeRenderer.PaletteReport _palette;
    private int _page;

    private void OpenPalette(object sender, RoutedEventArgs e)
    {
        if (_cube == null || _palette != null) return;
        var report = _palette = _cube.AnalyzePalette();
        var flat = report.Edges == 0 ? "n/a" : $"{(double)report.Flat / report.Edges:P1}";
        var limited = report.Limited ? "Limited palette (≤256)" : "More than 256 colors";
        var quantized = report.Limited && report.Stepped ? "Likely palette quantization" : limited;
        var stepped = report.Stepped ? "Possible posterization" : "No strong step pattern";
        SetText(PaletteStats, $"{quantized}\n{stepped}\nFlat edges  {flat}\nJumps ≥ 0.05  {report.Jumps:N0}");
        PaletteStats.SetCurrentValue(ToolTipProperty, "Palette uses the selected precision. Raw RGB neighbors along all three axes are compared " +
            "excluding black and white clipping plateaus. Possible posterization means at least half are flat " +
            "(within 0.00001) and at least one channel jumps by 0.05 or more. A heuristic, before interpolation.");
        _page = 0;
        ShowPalettePage();
    }

    private void ChangePage(object sender, RoutedEventArgs e)
    {
        if (_palette == null) return;
        _page = Math.Clamp(_page + (sender == NextPalette ? 1 : -1), 0, (_palette.Colors.Length - 1) / PageSize);
        ShowPalettePage();
    }

    private void ShowPalettePage()
    {
        Swatches.Children.Clear();
        var colors = _palette.Colors;
        var end = Math.Min((_page + 1) * PageSize, colors.Length);
        static byte ByteValue(float x) => (byte)MathF.Round(Math.Clamp(x, 0, 1) * 255);
        for (var i = _page * PageSize; i < end; i++)
        {
            var (rgb, count) = colors[i];
            var brush = new SolidColorBrush(Color.FromRgb(ByteValue(rgb.X), ByteValue(rgb.Y), ByteValue(rgb.Z)));
            brush.Freeze();
            Swatches.Children.Add(new Border
            {
                Height = 15, Margin = new Thickness(.5), Background = brush,
                ToolTip = $"RGB  {rgb.X:G9}  {rgb.Y:G9}  {rgb.Z:G9}\n{count:N0} inputs ({(double)count / _cube.Analyzed:P3})"
            });
        }
        PrevPalette.SetCurrentValue(IsEnabledProperty, _page > 0);
        NextPalette.SetCurrentValue(IsEnabledProperty, end < colors.Length);
        SetText(PageInfo, $"{_page + 1} / {(colors.Length + PageSize - 1) / PageSize}");
    }

    private LutCubeRenderer _cube;
    private WriteableBitmap _bitmap;
    private Point _previous;
    private Vector2 _shift;
    private bool _moving;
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

    private const int Bins = 64;
    private int[,] _histogram;

    private void DrawHistogram()
    {
        _histogram = LutCubeRenderer.Histogram(_lut, _bounds, Bins);
        HistogramPlot.Children.Clear();
        var peak = 0;
        foreach (var count in _histogram) peak = Math.Max(peak, count);
        Brush[] colors = [Brushes.Salmon, Brushes.LightGreen, Brushes.DeepSkyBlue];
        for (var channel = 0; channel < 3; channel++)
        {
            var curve = new Polyline { Stroke = colors[channel], StrokeThickness = 1.5 };
            for (var i = 0; i < Bins; i++)
            {
                var y = 87 - 84 * Math.Log(1 + _histogram[channel, i]) / Math.Log(1 + peak);
                curve.Points.Add(new Point(i * 3, y));
                curve.Points.Add(new Point(i * 3 + 3, y));
            }
            HistogramPlot.Children.Add(curve);
        }
        SetText(HistogramScale, $"Raw RGB  {_bounds.Low:G4} … {_bounds.High:G4}");
        ShowHistogramHint();
    }

    private void ShowHistogramHint() => SetText(HistogramInfo, "Log counts · Hover for RGB totals");
    private void LeaveHistogram(object sender, MouseEventArgs e) => ShowHistogramHint();

    private void InspectHistogram(object sender, MouseEventArgs e)
    {
        if (_histogram == null) return;
        var i = Math.Clamp((int)(e.GetPosition(HistogramPlot).X / 3), 0, Bins - 1);
        var step = ((double)_bounds.High - _bounds.Low) / Bins;
        SetText(HistogramInfo, $"{_bounds.Low + i * step:G4} … {_bounds.Low + (i + 1) * step:G4}\n" +
            $"R {_histogram[0, i]}  G {_histogram[1, i]}  B {_histogram[2, i]}");
    }

    private readonly Line _curveCursor = new()
    {
        Y1 = 0, Y2 = 112, Stroke = Brushes.White, Opacity = .7, IsHitTestVisible = false
    };

    private void DrawCurves()
    {
        Curves.Children.Clear();
        var low = _bounds.Low;
        var high = _bounds.High;
        double Y(float value) => 108 - 104 * ((double)value - low) / (high - low);
        SetText(CurveScale, $"Raw output  {low:G4} … {high:G4}");
        foreach (var level in new[] { 0f, 1f })
        {
            Curves.Children.Add(new Line { X2 = 192, Y1 = Y(level), Y2 = Y(level), Stroke = Brushes.Gray });
        }
        Curves.Children.Add(new Line { X2 = 192, Y1 = Y(0), Y2 = Y(1), Stroke = Brushes.Gold,
            StrokeDashArray = new DoubleCollection { 4, 3 } });
        Brush[] colors = [Brushes.Salmon, Brushes.LightGreen, Brushes.DeepSkyBlue];
        for (var channel = 0; channel < 3; channel++)
        {
            var curve = new Polyline { Stroke = colors[channel], StrokeThickness = 1.6 };
            for (var i = 0; i <= 192; i++)
            {
                curve.Points.Add(new Point(i, Y(LutCubeRenderer.SampleNeutral(_lut, i / 192f)[channel])));
            }
            Curves.Children.Add(curve);
        }
        Curves.Children.Add(_curveCursor);
        ShowCurveHint();
    }

    private void ShowCurveHint()
    {
        _curveCursor.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        SetText(CurveInfo, "Neutral input 0–1 · Hover for raw RGB");
    }

    private void LeaveCurve(object sender, MouseEventArgs e) => ShowCurveHint();

    private void InspectCurve(object sender, MouseEventArgs e)
    {
        if (_lut == null) return;
        var x = Math.Clamp(e.GetPosition(Curves).X, 0, 192);
        _curveCursor.SetCurrentValue(Line.X1Property, x);
        _curveCursor.SetCurrentValue(Line.X2Property, x);
        _curveCursor.SetCurrentValue(VisibilityProperty, Visibility.Visible);
        var input = (float)x / 192;
        var v = LutCubeRenderer.SampleNeutral(_lut, input);
        SetText(CurveInfo, $"Input {input:P1}\nR {v.X:G4}  G {v.Y:G4}  B {v.Z:G4}");
    }

    private StreamGeometry NeutralPath(Matrix4x4 projection, bool output, CubeRange range, bool reference)
    {
        StreamGeometry line = null;
        if ((reference ? ReferenceAxis : Neutral).IsChecked == true)
        {
            line = new StreamGeometry();
            using (var path = line.Open())
            {
                var start = true;
                var steps = (_lut.Size - 1) * 4;
                for (var i = 0; i <= steps; i++)
                {
                    var v = new Vector3((float)i / steps);
                    if (output)
                    {
                        if (!reference) v = LutCubeRenderer.SampleNeutral(_lut, v.X);
                        if (range == CubeRange.Hide && LutCubeRenderer.Outside(v))
                        {
                            start = true;
                            continue;
                        }
                        v = LutCubeRenderer.Map(v, range, _bounds);
                    }
                    var p = LutCubeRenderer.Project(v, projection, out _);
                    var point = new Point(p.X, p.Y);
                    if (start) path.BeginFigure(point, false, false);
                    else path.LineTo(point, true, false);
                    start = false;
                }
            }
            line.Freeze();
        }
        return line;
    }

    private void DrawNeutral(Matrix4x4 projection, bool output, CubeRange range)
    {
        ReferenceLine.SetCurrentValue(Path.DataProperty, NeutralPath(projection, output, range, true));
        var line = NeutralPath(projection, output, range, false);
        NeutralLine.SetCurrentValue(Path.DataProperty, line);
        NeutralOutline.SetCurrentValue(Path.DataProperty, line);
    }

    private void ClearCube()
    {
        _cube = null;
        _palette = null;
        Swatches.Children.Clear();
        _histogram = null;
        HistogramPlot.Children.Clear();
        Curves.Children.Clear();
        ReferenceLine.SetCurrentValue(Path.DataProperty, null);
        NeutralLine.SetCurrentValue(Path.DataProperty, null);
        NeutralOutline.SetCurrentValue(Path.DataProperty, null);
        _bitmap = null;
        Dots.SetCurrentValue(Image.SourceProperty, null);
        FrameLines.Children.Clear();
        HideInspector();
        SetText(CubeStats, "");
    }

    private void RebuildCube()
    {
        if (_lut == null || Mode.SelectedIndex != 1)
        {
            ClearCube();
            return;
        }

        if (_histogram == null)
        {
            DrawHistogram();
            DrawCurves();
        }
        var digits = PrecisionChoice.SelectedIndex switch { 1 => 6, 2 => 4, 3 => 2, _ => -1 };
        _cube = new LutCubeRenderer(_lut, (int)Density.Value, Side, digits);
        _palette = null;
        if (PalettePanel.IsExpanded) OpenPalette(PalettePanel, null);
        var scope = _cube.Analyzed == _lut.Samples.Length ? "total" : "sampled";
        var (red, green, blue) = _cube.ChannelLevels;
        SetText(UniqueInfo, $"Levels  R {red:N0}  G {green:N0}  B {blue:N0}\n" +
            $"{_cube.Unique:N0} unique colors\n{_cube.Analyzed:N0} {scope} entries");
        SetText(HeatKey, $"Blue = 1 input. Yellow = peak ({_cube.Peak:N0}). Log scale.");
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
        var bounds = _bounds;
        var raw = output && range == CubeRange.Raw;
        var low = raw ? Vector3.Min(bounds.Min, Vector3.Zero) : Vector3.Zero;
        var high = raw ? Vector3.Max(bounds.Max, Vector3.One) : Vector3.One;
        var fov = ProjectionChoice.SelectedIndex == 0 ? (float)FieldOfView.Value : 0;
        var projection = LutCubeRenderer.Camera(low, high, _yaw, _pitch, fov, _magnification, _shift, Side);
        var hidden = output && range == CubeRange.Hide;
        Highlight.SetCurrentValue(IsEnabledProperty, !hidden);
        var channels = !hidden && Highlight.SelectedIndex == 2;
        ChannelKey.SetCurrentValue(VisibilityProperty, channels ? Visibility.Visible : Visibility.Collapsed);
        var heat = !hidden && Highlight.SelectedIndex == 3;
        HeatKey.SetCurrentValue(VisibilityProperty, heat ? Visibility.Visible : Visibility.Collapsed);
        _cube.Draw(projection, output, (int)Radius.Value, range, bounds, !hidden && Highlight.SelectedIndex > 0, channels, heat);
        DrawNeutral(projection, output, range);
        _bitmap.WritePixels(new Int32Rect(0, 0, Side, Side), _cube.Pixels, Side * 4, 0);
        static string Triplet(Vector3 c) => $"{c.X:G5}  {c.Y:G5}  {c.Z:G5}";
        var total = _lut.Samples.Length;
        var sampled = _cube.Count;
        var coverage = sampled == total ? "100%" : $"{100d * sampled / total:0.###}%";
        var resolution = sampled == total ? "Full resolution" : "Sampled grid";
        var filter = hidden ? $"\n{sampled - _cube.Plotted:N0} hidden · {_cube.Plotted:N0} plotted" : "";
        SetText(CubeStats, $"{resolution} · {Density.Value:0}³\n{sampled:N0} / {total:N0} ({coverage}){filter}\n" +
            $"Zoom {_magnification:P0}\n\nLUT output · RGB\n" +
            $"Min  {Triplet(bounds.Min)}\nMax  {Triplet(bounds.Max)}");
        HideInspector();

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
        if (_cube?.Pick((int)p.X, (int)p.Y) is not { } node)
        {
            HideInspector();
            return;
        }
        SetText(CubeReadout, $"Input  {Rgb(node.Input)}     Output  {Rgb(node.Output)}");
        SetText(PointInfo, $"In   {Rgb(node.Input)}\nOut  {Rgb(node.Output)}\nMatching inputs  {_cube.Matches(node.Output):N0} / {_cube.Analyzed:N0}");
        PointCard.SetCurrentValue(VisibilityProperty, Visibility.Visible);
        PointCard.Measure(new Size(Side, Side));
        var size = PointCard.DesiredSize;
        Canvas.SetLeft(PointCard, p.X + 18 + size.Width < Side ? p.X + 18 : Math.Max(0, p.X - size.Width - 18));
        Canvas.SetTop(PointCard, Math.Min(p.Y + 12, Side - size.Height));
    }

    private void LeaveCube(object sender, MouseEventArgs e) => HideInspector();

    private void HideInspector()
    {
        PointCard.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        SetText(CubeReadout, "");
    }
}
