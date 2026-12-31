using System.Windows;
using System.Windows.Media;

namespace UserTaskManager.Controls;

/// <summary>
/// 直近の値を表示する簡易グラフ。外部ライブラリなし。
/// ・塗りつぶしの面（AreaValues）: 0〜AreaMaximum の目盛り
/// ・線（LineValues）: 0〜LineMaximum の目盛り。LineMaximum が NaN なら値に合わせて自動
/// どちらも右端がいちばん新しい値で、Capacity 個ぶんの幅で左へ流れていく。
/// </summary>
public sealed class MiniChart : FrameworkElement
{
    public static readonly DependencyProperty AreaValuesProperty = Register(nameof(AreaValues), typeof(IReadOnlyList<double>), null);
    public static readonly DependencyProperty LineValuesProperty = Register(nameof(LineValues), typeof(IReadOnlyList<double>), null);
    public static readonly DependencyProperty AreaMaximumProperty = Register(nameof(AreaMaximum), typeof(double), 100.0);
    public static readonly DependencyProperty LineMaximumProperty = Register(nameof(LineMaximum), typeof(double), double.NaN);
    public static readonly DependencyProperty CapacityProperty = Register(nameof(Capacity), typeof(int), 60);
    public static readonly DependencyProperty AreaBrushProperty = Register(nameof(AreaBrush), typeof(Brush), Brushes.SteelBlue);
    public static readonly DependencyProperty LineBrushProperty = Register(nameof(LineBrush), typeof(Brush), Brushes.Orange);
    public static readonly DependencyProperty BackgroundProperty = Register(nameof(Background), typeof(Brush), Brushes.White);
    public static readonly DependencyProperty GridBrushProperty = Register(nameof(GridBrush), typeof(Brush), new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)));

    private static DependencyProperty Register(string name, Type type, object? defaultValue) =>
        DependencyProperty.Register(name, type, typeof(MiniChart),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? AreaValues { get => (IReadOnlyList<double>?)GetValue(AreaValuesProperty); set => SetValue(AreaValuesProperty, value); }
    public IReadOnlyList<double>? LineValues { get => (IReadOnlyList<double>?)GetValue(LineValuesProperty); set => SetValue(LineValuesProperty, value); }
    public double AreaMaximum { get => (double)GetValue(AreaMaximumProperty); set => SetValue(AreaMaximumProperty, value); }
    public double LineMaximum { get => (double)GetValue(LineMaximumProperty); set => SetValue(LineMaximumProperty, value); }
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }
    public Brush AreaBrush { get => (Brush)GetValue(AreaBrushProperty); set => SetValue(AreaBrushProperty, value); }
    public Brush LineBrush { get => (Brush)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public Brush Background { get => (Brush)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;

        var bounds = new Rect(0, 0, w, h);
        var gridPen = new Pen(GridBrush, 1);
        gridPen.Freeze();

        dc.DrawRectangle(Background, gridPen, bounds);
        dc.PushClip(new RectangleGeometry(bounds));

        // 25% ごとの横線
        for (int i = 1; i < 4; i++)
        {
            double y = Math.Round(h * i / 4) + 0.5;
            dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
        }

        int capacity = Math.Max(2, Capacity);
        double step = w / (capacity - 1);

        if (AreaValues is { Count: > 0 } area)
        {
            double max = AreaMaximum > 0 ? AreaMaximum : 100;
            var points = ToPoints(area, max, w, h, step);
            var fill = AreaBrush.Clone();
            fill.Opacity = 0.25;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(points[0].X, h), true, true);
                ctx.PolyLineTo(points, true, true);
                ctx.LineTo(new Point(points[^1].X, h), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(fill, null, geo);
            DrawPolyline(dc, points, new Pen(AreaBrush, 1.5));
        }

        if (LineValues is { Count: > 0 } line)
        {
            double max = LineMaximum;
            if (double.IsNaN(max) || max <= 0)
            {
                // 自動目盛り: いちばん大きい値が上から 2 割下に来るように
                max = Math.Max(line.Max() * 1.25, 1);
            }
            var points = ToPoints(line, max, w, h, step);
            DrawPolyline(dc, points, new Pen(LineBrush, 2));
        }

        dc.Pop();
    }

    private static Point[] ToPoints(IReadOnlyList<double> values, double max, double w, double h, double step)
    {
        // 右端がいちばん新しい値
        var points = new Point[values.Count];
        double x0 = w - step * (values.Count - 1);
        for (int i = 0; i < values.Count; i++)
        {
            double v = Math.Clamp(values[i] / max, 0, 1);
            points[i] = new Point(x0 + step * i, h - 1 - v * (h - 2));
        }
        return points;
    }

    private static void DrawPolyline(DrawingContext dc, Point[] points, Pen pen)
    {
        if (points.Length == 1)
        {
            dc.DrawEllipse(pen.Brush, null, points[0], 1.5, 1.5);
            return;
        }
        pen.LineJoin = PenLineJoin.Round;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            ctx.PolyLineTo(points[1..], true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
