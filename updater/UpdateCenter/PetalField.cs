using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kuro.UpdateCenter;

/// <summary>Dedicated, retained-vector sakura artwork; no per-frame layout invalidation.</summary>
public sealed class PetalField : FrameworkElement
{
    private readonly record struct Petal(double X, double Phase, double Period,
        double Size, double Spin, double Sway, int Tone);
    private readonly Petal[] _petals;
    private readonly DrawingVisual _scene = new();
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer;
    private readonly Geometry _petal;
    private readonly Geometry _branch;
    private readonly Brush[] _brushes;
    private readonly Pen _vein;
    private readonly Pen _twig;
    private bool _motion;
    internal long MotionFrames { get; private set; }
    internal double MotionSeconds => _clock.Elapsed.TotalSeconds;
    internal bool MotionRunning => _timer.IsEnabled;

    public PetalField()
    {
        IsHitTestVisible = false;
        AddVisualChild(_scene);
        _petal = Geometry.Parse("M 0,0 C -5,-3 -8,-10 -7,-15 Q -6,-20 -2,-19 L 0,-16 Q 3,-21 6,-17 C 11,-10 6,-3 0,0 Z");
        _petal.Freeze();
        _branch = Geometry.Parse("M 0,0 C 23,5 45,18 73,40 M 31,15 Q 48,9 60,6 M 51,27 Q 65,29 79,24 M 67,36 L 83,48");
        _branch.Freeze();
        _brushes = new[] { Gray(244), Gray(196), Gray(149), Gray(220) };
        _twig = new Pen(Gray(133), 1.0); _twig.Freeze();
        _vein = new Pen(Gray(110), 0.48); _vein.Freeze();
        var random = new Random(731);
        _petals = Enumerable.Range(0, 15).Select(i => new Petal(
            random.NextDouble(), random.NextDouble(), 4.8 + 4.8 * random.NextDouble(),
            0.40 + 0.43 * random.NextDouble(), -36 + random.NextDouble() * 72,
            0.8 + random.NextDouble() * 1.0, i % 4)).ToArray();
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => { MotionFrames++; DrawFrame(); };
        Loaded += (_, _) => RefreshMotion();
        Unloaded += (_, _) => { _timer.Stop(); _clock.Stop(); };
        IsVisibleChanged += (_, _) => RefreshMotion();
        SizeChanged += (_, _) => DrawFrame();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) =>
        index == 0 ? _scene : throw new ArgumentOutOfRangeException(nameof(index));

    private static Brush Gray(byte value)
    {
        var b = new SolidColorBrush(Color.FromRgb(value, value, value));
        b.Freeze();
        return b;
    }

    public void SetMotion(bool enabled)
    {
        _motion = enabled;
        RefreshMotion();
    }

    private void RefreshMotion()
    {
        if (_motion && IsLoaded && IsVisible)
        {
            if (!_clock.IsRunning) _clock.Start();
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            _timer.Stop();
            _clock.Stop();
        }
        DrawFrame();
    }

    private void DrawFrame()
    {
        using var dc = _scene.RenderOpen();
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        // A small ink branch lives in the upper right; the artwork has its own
        // visible viewport, so opaque cards can no longer hide the petals.
        dc.PushOpacity(0.43);
        dc.PushTransform(new TranslateTransform(w - 2, 2));
        dc.PushTransform(new ScaleTransform(-0.78, 0.78));
        dc.DrawGeometry(null, _twig, _branch);
        DrawBloom(dc, new Point(18, 8), .47);
        DrawBloom(dc, new Point(60, 6), .40);
        DrawBloom(dc, new Point(78, 25), .46);
        DrawBloom(dc, new Point(83, 48), .36);
        dc.Pop(); dc.Pop(); dc.Pop();
        if (!_motion) return;
        double t = _clock.Elapsed.TotalSeconds;
        foreach (var p in _petals)
        {
            double phase = (p.Phase + t / p.Period) % 1.0;
            double x = p.X * (w + 26) - 13 + Math.Sin(t * 1.5 * p.Sway + p.Phase * 18) * 16 + phase * 19;
            double y = -23 + phase * (h + 46);
            double fade = Math.Min(1, Math.Min(phase, 1 - phase) * 12);
            double opacity = (.48 + .38 * p.Size) * fade;
            double tilt = .38 + .62 * Math.Abs(Math.Cos(t * p.Sway * 1.8 + p.Phase * 9));
            dc.PushOpacity(opacity);
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new RotateTransform(p.Phase * 360 + t * p.Spin));
            dc.PushTransform(new ScaleTransform(p.Size * tilt, p.Size));
            dc.DrawGeometry(_brushes[p.Tone], null, _petal);
            dc.DrawLine(_vein, new Point(0,-2), new Point(0,-12));
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        }
    }

    private void DrawBloom(DrawingContext dc, Point center, double scale)
    {
        dc.PushTransform(new TranslateTransform(center.X, center.Y));
        dc.PushTransform(new ScaleTransform(scale, scale));
        for (int i = 0; i < 5; i++)
        {
            dc.PushTransform(new RotateTransform(i * 72));
            dc.DrawGeometry(_brushes[1], null, _petal);
            dc.Pop();
        }
        dc.DrawEllipse(_brushes[2], null, new Point(0, 0), 2.6, 2.6);
        dc.Pop(); dc.Pop();
    }
}
