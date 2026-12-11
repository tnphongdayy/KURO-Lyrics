using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kuro.UpdateCenter;

/// <summary>Lightweight, non-interactive monochrome blossom scene.</summary>
public sealed class PetalField : FrameworkElement
{
    private readonly record struct Petal(double X, double Phase, double Period,
        double Size, double Spin, double Sway, int Tone);
    private readonly Petal[] _petals;
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer;
    private readonly Geometry _petal;
    private readonly Brush[] _brushes;
    private readonly Pen _twig;
    private readonly Brush _blossom;
    private bool _motion;

    public PetalField()
    {
        IsHitTestVisible = false;
        _petal = Geometry.Parse("M 0,0 C -7,-7 -8,-15 -3,-20 Q 0,-22 1,-18 Q 4,-22 7,-18 C 11,-10 5,-3 0,0 Z");
        _petal.Freeze();
        _brushes = new[] { Gray(205), Gray(155), Gray(105), Gray(240) };
        _twig = new Pen(Gray(117), 1.3);
        _twig.Freeze();
        _blossom = Gray(205);
        var random = new Random(731);
        _petals = Enumerable.Range(0, 22).Select(i => new Petal(
            random.NextDouble(), random.NextDouble(), 11 + 13 * random.NextDouble(),
            0.43 + 0.72 * random.NextDouble(), -16 + random.NextDouble() * 32,
            0.7 + random.NextDouble() * 1.1, i % 4)).ToArray();
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(34) };
        _timer.Tick += (_, _) => InvalidateVisual();
        Loaded += (_, _) => RefreshMotion();
        Unloaded += (_, _) => { _timer.Stop(); _clock.Stop(); };
        IsVisibleChanged += (_, _) => RefreshMotion();
    }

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
        InvalidateVisual();
    }

    private void RefreshMotion()
    {
        if (_motion && IsLoaded && IsVisible)
        {
            _clock.Start();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            _clock.Stop();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 1 || h < 1) return;
        dc.PushOpacity(0.23);
        DrawBranch(dc, w - 7, 4, -1, 1);
        DrawBranch(dc, 6, h - 8, 1, -1);
        dc.Pop();
        var seconds = _clock.Elapsed.TotalSeconds;
        foreach (var p in _petals)
        {
            var phase = (p.Phase + seconds / p.Period) % 1.0;
            var x = p.X * (w + 44) - 22 + Math.Sin(seconds * 0.65 * p.Sway + p.Phase * 18) * 28 + phase * 26;
            var y = -32 + phase * (h + 64);
            var fade = Math.Min(1, Math.Min(phase, 1 - phase) * 9);
            var opacity = (0.22 + p.Size * 0.20) * fade;
            var tilt = 0.42 + 0.58 * Math.Abs(Math.Cos(seconds * p.Sway + p.Phase * 9));
            dc.PushOpacity(opacity);
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new RotateTransform(p.Phase * 360 + seconds * p.Spin));
            dc.PushTransform(new ScaleTransform(p.Size * tilt, p.Size));
            dc.DrawGeometry(_brushes[p.Tone], null, _petal);
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        }
    }

    private void DrawBranch(DrawingContext dc, double x, double y, double sx, double sy)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(sx, sy));
        dc.DrawLine(_twig, new Point(0, 0), new Point(103, 49));
        dc.DrawLine(_twig, new Point(36, 17), new Point(65, 7));
        dc.DrawLine(_twig, new Point(63, 31), new Point(90, 64));
        DrawBloom(dc, new Point(32, 16), 0.49);
        DrawBloom(dc, new Point(65, 7), 0.42);
        DrawBloom(dc, new Point(78, 37), 0.57);
        DrawBloom(dc, new Point(103, 49), 0.34);
        DrawBloom(dc, new Point(90, 64), 0.33);
        dc.Pop(); dc.Pop();
    }

    private void DrawBloom(DrawingContext dc, Point center, double scale)
    {
        dc.PushTransform(new TranslateTransform(center.X, center.Y));
        dc.PushTransform(new ScaleTransform(scale, scale));
        for (int i = 0; i < 5; i++)
        {
            dc.PushTransform(new RotateTransform(i * 72));
            dc.DrawGeometry(_blossom, null, _petal);
            dc.Pop();
        }
        dc.DrawEllipse(_brushes[2], null, new Point(0, 0), 2.7, 2.7);
        dc.Pop(); dc.Pop();
    }
}
