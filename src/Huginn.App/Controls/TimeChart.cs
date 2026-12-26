using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Huginn.Core.Telemetry;

namespace Huginn.App.Controls;

public sealed record ChartSeries(string Name, IBrush Brush, Func<TelemetryPacket, double> Value);
public sealed record ReferenceLine(double Value, string Label);

/// <summary>Zaman çizelgesi. Okunamayan değerlerde çizgi kesilir, imleç diğer grafiklerle paylaşılır.</summary>
public sealed class TimeChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<Sample>> SamplesProperty =
        AvaloniaProperty.Register<TimeChart, IReadOnlyList<Sample>>(nameof(Samples), []);
    public static readonly StyledProperty<double> HoverSecondsProperty =
        AvaloniaProperty.Register<TimeChart, double>(nameof(HoverSeconds), double.NaN, defaultBindingMode: BindingMode.TwoWay);

    public IReadOnlyList<Sample> Samples { get => GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    public double HoverSeconds { get => GetValue(HoverSecondsProperty); set => SetValue(HoverSecondsProperty, value); }

    public string Title { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Format { get; set; } = "0.0";
    /// <summary>Dikey eksenin en dar aralığı; durağan bir değerin gürültüsü dağ gibi görünmesin diye.</summary>
    public double MinimumRange { get; set; } = 1;
    public bool FromZero { get; set; }
    public bool Large { get; set; }
    public IReadOnlyList<ChartSeries> Series { get; set; } = [];
    public IReadOnlyList<ReferenceLine> References { get; set; } = [];

    bool UnitInTitle => !Large && Series.Count > 1;

    Rect _plot;
    double _start, _end;

    static TimeChart() => AffectsRender<TimeChart>(SamplesProperty, HoverSecondsProperty);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var x = e.GetPosition(this).X;
        HoverSeconds = Samples.Count == 0 || x < _plot.Left || x > _plot.Right || _plot.Width <= 0
            ? double.NaN
            : _start + (x - _plot.Left) / _plot.Width * (_end - _start);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoverSeconds = double.NaN;
    }

    static readonly Pen GridPen = new(new SolidColorBrush(Palette.LineColor, 0.75), 1), LimitPen = new(Palette.Muted, 1, new DashStyle([2, 5], 0), PenLineCap.Round);
    static readonly IBrush PhaseShade = new SolidColorBrush(Colors.White, 0.018);

    public override void Render(DrawingContext g)
    {
        Palette.DrawPanel(g, Bounds.Size);
        const double pad = 14;
        var small = Large ? 12.0 : 11.0;
        var top = Large ? 76 : 42;
        var height = Math.Max(0, Bounds.Height - top - 28);
        var samples = Samples;
        var focus = Nearest(samples, HoverSeconds);

        // Dar grafikte iki değer yan yana sığsın diye birim başlığa taşınır.
        var title = Palette.Text(UnitInTitle && Bounds.Width > 260 ? $"{Title} ({Unit})" : Title, Large ? 15 : 13, Large ? Palette.Ink : Palette.Muted, FontWeight.Medium);
        g.DrawText(title, new Point(pad, Large ? 13 : 12));
        DrawReadout(g, focus ?? (samples.Count > 0 ? samples[^1] : null), Bounds.Width - pad, pad + title.Width + 12, (Large ? 13 : 12) + title.Baseline);

        var (min, max) = Range(samples);
        var step = NiceStep((max - min) / Math.Clamp(height / 28, 1, Large ? 5 : 2.5));
        min = Math.Floor(min / step) * step;
        max = Math.Ceiling(max / step) * step;
        var digits = step >= 1 ? "0" : step >= 0.1 ? "0.0" : "0.00";
        var gutter = Math.Max(Palette.Text(min.ToString(digits), small, Palette.Muted).Width, Palette.Text(max.ToString(digits), small, Palette.Muted).Width);
        // Eşik adları eğrinin üstüne binmesin diye sağda kendi yerlerinde durur.
        var labels = References.Select(r => (r.Value, Text: Palette.Text(r.Label, small, Palette.Muted))).ToArray();
        var margin = labels.Length > 0 && Bounds.Width > 480 ? labels.Max(l => l.Text.Width) + 10 : 6;
        _plot = new Rect(pad + gutter + 8, top, Math.Max(0, Bounds.Width - 2 * pad - gutter - 8 - margin), height);
        if (_plot.Width < 20 || _plot.Height < 20) return;

        _start = samples.Count > 0 ? samples[0].Seconds : 0;
        _end = Math.Max(_start + 60, samples.Count > 0 ? samples[^1].Seconds : 0);
        double X(double t) => _plot.Left + (t - _start) / (_end - _start) * _plot.Width;
        double Y(double v) => _plot.Bottom - (v - min) / (max - min) * _plot.Height;

        if (Large) DrawPhases(g, samples, X, small);
        for (var i = 0; min + i * step <= max + step / 2; i++)
        {
            var value = min + i * step;
            var y = Math.Round(Y(value)) + 0.5;
            g.DrawLine(GridPen, new Point(_plot.Left, y), new Point(_plot.Right, y));
            var label = Palette.Text(value.ToString(digits), small, Palette.Muted);
            g.DrawText(label, new Point(_plot.Left - 8 - label.Width, y - label.Height / 2));
        }

        var timeStep = TimeStep((_end - _start) / Math.Max(2, _plot.Width / 90));
        for (var t = 0.0; t <= _end - _start + 0.01; t += timeStep)
        {
            var label = Palette.Text(Clock(t), small, Palette.Muted);
            var x = X(_start + t);
            var underCursor = focus is not null && Math.Abs(x - X(focus.Seconds)) < label.Width + 14;
            if (!underCursor && x + label.Width / 2 <= Bounds.Width - 4) g.DrawText(label, new Point(Math.Max(_plot.Left, x - label.Width / 2), _plot.Bottom + 7));
        }

        var free = double.NegativeInfinity;
        foreach (var (value, text) in labels.OrderByDescending(l => l.Value))
        {
            if (value < min || value > max) continue;
            var y = Math.Round(Y(value)) + 0.5;
            g.DrawLine(LimitPen, new Point(_plot.Left, y), new Point(_plot.Right, y));
            if (margin <= 6) continue;
            // Alçak grafikte iki eşik yaklaşınca adları üst üste binmez.
            var at = Math.Max(free, y - text.Height / 2);
            g.DrawText(text, new Point(_plot.Right + 10, at));
            free = at + text.Height;
        }

        if (samples.Count > 0) DrawData(g, samples, focus, X, Y, small);
    }

    /// <summary>Uçuş aşamalarını arka planda gösterir; eğrideki kırılmaların nedeni okunur.</summary>
    void DrawPhases(DrawingContext g, IReadOnlyList<Sample> samples, Func<double, double> X, double small)
    {
        var shaded = false;
        for (var first = 0; first < samples.Count; shaded = !shaded)
        {
            var phase = samples[first].Packet.Phase;
            var next = first + 1;
            while (next < samples.Count && samples[next].Packet.Phase == phase) next++;
            var left = X(samples[first].Seconds);
            var right = X(samples[Math.Min(next, samples.Count - 1)].Seconds);
            if (shaded) g.FillRectangle(PhaseShade, new Rect(left, _plot.Top - 24, Math.Max(0, right - left), _plot.Height + 24));
            if (phase is { } known)
            {
                var name = Palette.Text(known.Name(), small, Palette.Muted);
                if (name.Width + 12 < right - left) g.DrawText(name, new Point(left + 6, _plot.Top - 21));
            }
            first = next;
        }
    }

    void DrawData(DrawingContext g, IReadOnlyList<Sample> samples, Sample? focus, Func<double, double> X, Func<double, double> Y, double small)
    {
        using (g.PushClip(_plot.Inflate(new Thickness(2, 6))))
            // Birinci seri (görev yükü) en üstte kalsın.
            foreach (var series in Series.Reverse())
            {
                var color = ((ISolidColorBrush)series.Brush).Color;
                var fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, _plot.Top, RelativeUnit.Absolute), EndPoint = new RelativePoint(0, _plot.Bottom, RelativeUnit.Absolute),
                    GradientStops = [new(new Color(Series.Count > 1 ? (byte)56 : (byte)72, color.R, color.G, color.B), 0), new(new Color(0, color.R, color.G, color.B), 1)],
                };
                var width = Large ? 2.5 : 2;
                foreach (var run in Runs(samples, series, X, Y))
                {
                    g.DrawGeometry(fill, null, Curve(run, _plot.Bottom));
                    var line = Curve(run, null);
                    g.DrawGeometry(null, new Pen(new SolidColorBrush(color, 0.13), width + 6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
                    g.DrawGeometry(null, new Pen(series.Brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
                }
            }

        var marked = focus ?? samples[^1];
        if (focus is not null)
        {
            var x = Math.Round(X(focus.Seconds)) + 0.5;
            g.DrawLine(new Pen(new SolidColorBrush(Palette.InkColor, 0.55), 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            var time = Palette.Text(Clock(focus.Seconds - _start), small, Palette.Ground, FontWeight.SemiBold);
            var tx = Math.Clamp(x - time.Width / 2, _plot.Left, Math.Max(_plot.Left, _plot.Right - time.Width));
            g.DrawRectangle(Palette.Ink, null, new Rect(tx - 7, _plot.Bottom + 5, time.Width + 14, time.Height + 4), 6, 6);
            g.DrawText(time, new Point(tx, _plot.Bottom + 7));
        }
        foreach (var series in Series.Reverse())
        {
            var v = series.Value(marked.Packet);
            if (double.IsNaN(v)) continue;
            var at = new Point(X(marked.Seconds), Y(v));
            g.DrawEllipse(new SolidColorBrush(((ISolidColorBrush)series.Brush).Color, 0.22), null, at, Large ? 11 : 9, Large ? 11 : 9);
            g.DrawEllipse(series.Brush, new Pen(Palette.Panel, 2), at, 5, 5);
        }
    }

    /// <summary>Okunamayan değerlerin böldüğü kesintisiz çizgi parçaları.</summary>
    List<List<Point>> Runs(IReadOnlyList<Sample> samples, ChartSeries series, Func<double, double> X, Func<double, double> Y)
    {
        List<List<Point>> runs = [];
        List<Point>? run = null;
        foreach (var (seconds, v) in Reduce(samples, series.Value, (int)_plot.Width))
        {
            if (double.IsNaN(v)) { run = null; continue; }
            if (run is null) runs.Add(run = []);
            run.Add(new Point(X(seconds), Y(v)));
        }
        return runs;
    }

    /// <summary>
    /// Ölçümlerin hepsinden geçen yumuşak eğri. Eğimler tekdüze tutulur; iki ölçüm arasında olmayan bir tepe çizilmez.
    /// </summary>
    static StreamGeometry Curve(List<Point> points, double? closeAt)
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        var filled = closeAt is not null;
        path.BeginFigure(filled ? new Point(points[0].X, closeAt!.Value) : points[0], filled);
        if (filled) path.LineTo(points[0]);

        double Slope(int i) => points[i + 1].X - points[i].X is var dx and > 1e-6 ? (points[i + 1].Y - points[i].Y) / dx : 0;
        double Tangent(int i)
        {
            if (i == 0) return Slope(0);
            if (i == points.Count - 1) return Slope(i - 1);
            var (before, after) = (Slope(i - 1), Slope(i));
            return before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }
        if (points.Count == 1) path.LineTo(points[0]);
        var tangent = points.Count > 1 ? Tangent(0) : 0;
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var (a, b, next) = (points[i], points[i + 1], Tangent(i + 1));
            var third = (b.X - a.X) / 3;
            path.CubicBezierTo(new Point(a.X + third, a.Y + tangent * third), new Point(b.X - third, b.Y - next * third), b);
            tangent = next;
        }
        if (filled) path.LineTo(new Point(points[^1].X, closeAt!.Value));
        path.EndFigure(filled);
        return geometry;
    }

    void DrawReadout(DrawingContext g, Sample? sample, double right, double limit, double baseline)
    {
        if (Large) baseline += 5;
        // Dar grafikte iki değer birden sığmıyorsa ikisi de küçülür; biri gizlenmez.
        var tight = UnitInTitle && right - limit < 180;
        foreach (var series in Series.Reverse())
        {
            var v = sample is null ? double.NaN : series.Value(sample.Packet);
            var value = Palette.Text(double.IsNaN(v) ? "—" : v.ToString(tight ? "0" : Format), Large ? 26 : tight ? 14 : 18, Palette.Ink, FontWeight.Medium);
            var unit = Palette.Text(UnitInTitle ? "" : Unit, Large ? 14 : 12, Palette.Muted);
            var width = value.Width + (UnitInTitle ? 0 : unit.Width + 4);
            right -= width;
            if (right < limit) return;
            g.DrawText(value, new Point(right, baseline - value.Baseline));
            if (!UnitInTitle) g.DrawText(unit, new Point(right + value.Width + 4, baseline - unit.Baseline));
            if (Series.Count > 1)
            {
                if (Large)
                {
                    var name = Palette.Text(series.Name, 13, Palette.Muted);
                    right -= name.Width + 10;
                    g.DrawText(name, new Point(right, baseline - name.Baseline));
                }
                right -= 13;
                g.DrawEllipse(series.Brush, null, new Point(right + 4, baseline - (Large ? 5 : 6)), 4, 4);
            }
            right -= Large ? 28 : tight ? 6 : 12;
        }
    }

    /// <summary>Piksel başına en küçük ve en büyük değeri bırakır; ani sıçramalar kaybolmaz.</summary>
    static IEnumerable<(double Seconds, double Value)> Reduce(IReadOnlyList<Sample> samples, Func<TelemetryPacket, double> value, int pixels)
    {
        var bucket = samples.Count / Math.Max(1, pixels);
        if (bucket <= 2)
        {
            foreach (var s in samples) yield return (s.Seconds, value(s.Packet));
            yield break;
        }
        for (var start = 0; start < samples.Count; start += bucket)
        {
            int low = -1, high = -1;
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (var i = start; i < Math.Min(samples.Count, start + bucket); i++)
            {
                var v = value(samples[i].Packet);
                if (v < min) (min, low) = (v, i);
                if (v > max) (max, high) = (v, i);
            }
            if (low < 0) { yield return (samples[start].Seconds, double.NaN); continue; }
            var (first, second) = low <= high ? (low, high) : (high, low);
            yield return (samples[first].Seconds, value(samples[first].Packet));
            if (second != first) yield return (samples[second].Seconds, value(samples[second].Packet));
        }
    }

    (double Min, double Max) Range(IReadOnlyList<Sample> samples)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (var s in samples)
            foreach (var series in Series)
            {
                var v = series.Value(s.Packet);
                if (double.IsNaN(v)) continue;
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
        if (min > max) (min, max) = (0, MinimumRange);
        if (FromZero) min = Math.Min(0, min);
        if (max - min < MinimumRange)
        {
            if (FromZero) max = min + MinimumRange;
            else (min, max) = ((min + max - MinimumRange) / 2, (min + max + MinimumRange) / 2);
        }
        return (min, max);
    }

    static Sample? Nearest(IReadOnlyList<Sample> samples, double seconds) =>
        double.IsNaN(seconds) || samples.Count == 0 ? null : samples.MinBy(s => Math.Abs(s.Seconds - seconds));

    static double NiceStep(double raw)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var unit = raw / power;
        return power * (unit <= 1 ? 1 : unit <= 2 ? 2 : unit <= 5 ? 5 : 10);
    }

    static double TimeStep(double raw)
    {
        foreach (var s in (ReadOnlySpan<double>)[10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600]) if (raw <= s) return s;
        return Math.Ceiling(raw / 3600) * 3600;
    }

    static string Clock(double seconds) => seconds >= 3600
        ? TimeSpan.FromSeconds(seconds).ToString(@"h\:mm\:ss")
        : TimeSpan.FromSeconds(seconds).ToString(@"m\:ss");
}
