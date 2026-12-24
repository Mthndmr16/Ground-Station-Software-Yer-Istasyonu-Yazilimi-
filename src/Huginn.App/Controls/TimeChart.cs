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

    public override void Render(DrawingContext g)
    {
        g.FillRectangle(Palette.Panel, new Rect(Bounds.Size));
        const double pad = 14;
        var small = Large ? 12.0 : 11.0;
        var top = Large ? 48 : 40;
        var samples = Samples;
        var focus = Nearest(samples, HoverSeconds);

        // Dar grafikte iki değer yan yana sığsın diye birim başlığa taşınır.
        var title = Palette.Text(UnitInTitle && Bounds.Width > 260 ? $"{Title} ({Unit})" : Title, 14, Palette.Ink, FontWeight.SemiBold);
        g.DrawText(title, new Point(pad, 10));
        DrawReadout(g, focus ?? (samples.Count > 0 ? samples[^1] : null), Bounds.Width - pad, pad + title.Width + 12);

        var (min, max) = Range(samples);
        var step = NiceStep((max - min) / (Large ? 6 : 3));
        min = Math.Floor(min / step) * step;
        max = Math.Ceiling(max / step) * step;
        var digits = step >= 1 ? "0" : step >= 0.1 ? "0.0" : "0.00";
        var gutter = Math.Max(Palette.Text(min.ToString(digits), small, Palette.Muted).Width, Palette.Text(max.ToString(digits), small, Palette.Muted).Width);
        _plot = new Rect(pad + gutter + 8, top, Math.Max(0, Bounds.Width - 2 * pad - gutter - 8), Math.Max(0, Bounds.Height - top - 28));
        if (_plot.Width < 20 || _plot.Height < 20) return;

        _start = samples.Count > 0 ? samples[0].Seconds : 0;
        _end = Math.Max(_start + 60, samples.Count > 0 ? samples[^1].Seconds : 0);
        double X(double t) => _plot.Left + (t - _start) / (_end - _start) * _plot.Width;
        double Y(double v) => _plot.Bottom - (v - min) / (max - min) * _plot.Height;

        var grid = new Pen(Palette.Line, 1);
        for (var i = 0; min + i * step <= max + step / 2; i++)
        {
            var value = min + i * step;
            var y = Math.Round(Y(value)) + 0.5;
            g.DrawLine(grid, new Point(_plot.Left, y), new Point(_plot.Right, y));
            var label = Palette.Text(value.ToString(digits), small, Palette.Muted);
            g.DrawText(label, new Point(_plot.Left - 8 - label.Width, y - label.Height / 2));
        }

        var timeStep = TimeStep((_end - _start) / Math.Max(2, _plot.Width / 90));
        for (var t = 0.0; t <= _end - _start + 0.01; t += timeStep)
        {
            var label = Palette.Text(Clock(t), small, Palette.Muted);
            var x = X(_start + t);
            var underCursor = focus is not null && Math.Abs(x - X(focus.Seconds)) < label.Width + 10;
            if (!underCursor && x + label.Width / 2 <= Bounds.Width) g.DrawText(label, new Point(Math.Max(_plot.Left, x - label.Width / 2), _plot.Bottom + 6));
        }

        foreach (var line in References)
        {
            if (line.Value < min || line.Value > max) continue;
            var y = Math.Round(Y(line.Value)) + 0.5;
            g.DrawLine(new Pen(Palette.Muted, 1, new DashStyle([4, 4], 0)), new Point(_plot.Left, y), new Point(_plot.Right, y));
        }

        if (samples.Count > 0) DrawData(g, samples, focus, X, Y, small);

        // Etiketler eğrinin üstünde, zeminli çizilir; böylece çizgi yazıyı kesmez.
        foreach (var line in References)
        {
            if (line.Value < min || line.Value > max) continue;
            var label = Palette.Text(line.Label, small, Palette.Muted);
            var box = new Rect(_plot.Right - label.Width - 8, Y(line.Value) - label.Height - 3, label.Width + 8, label.Height + 1);
            g.FillRectangle(Palette.Panel, box);
            g.DrawText(label, new Point(box.X + 4, box.Y));
        }
    }

    void DrawData(DrawingContext g, IReadOnlyList<Sample> samples, Sample? focus, Func<double, double> X, Func<double, double> Y, double small)
    {
        // Birinci seri (görev yükü) en üstte kalsın.
        foreach (var series in Series.Reverse())
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                var drawing = false;
                foreach (var (seconds, v) in Reduce(samples, series.Value, (int)_plot.Width))
                {
                    if (double.IsNaN(v)) { if (drawing) path.EndFigure(false); drawing = false; continue; }
                    var point = new Point(X(seconds), Y(v));
                    if (drawing) path.LineTo(point);
                    else path.BeginFigure(point, false);
                    drawing = true;
                }
                if (drawing) path.EndFigure(false);
            }
            using (g.PushClip(_plot.Inflate(2)))
                g.DrawGeometry(null, new Pen(series.Brush, Large ? 2.5 : 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        }

        var marked = focus ?? samples[^1];
        if (focus is not null)
        {
            var x = Math.Round(X(focus.Seconds)) + 0.5;
            g.DrawLine(new Pen(Palette.Ink, 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            var time = Palette.Text(Clock(focus.Seconds - _start), small, Palette.Ink, FontWeight.Medium);
            var tx = Math.Clamp(x - time.Width / 2, _plot.Left, _plot.Right - time.Width);
            g.FillRectangle(Palette.Panel, new Rect(tx - 6, _plot.Bottom + 4, time.Width + 12, time.Height + 4));
            g.DrawText(time, new Point(tx, _plot.Bottom + 6));
        }
        foreach (var series in Series.Reverse())
        {
            var v = series.Value(marked.Packet);
            if (!double.IsNaN(v)) g.DrawEllipse(series.Brush, new Pen(Palette.Panel, 2), new Point(X(marked.Seconds), Y(v)), 5, 5);
        }
    }

    void DrawReadout(DrawingContext g, Sample? sample, double right, double limit)
    {
        foreach (var series in Series.Reverse())
        {
            var v = sample is null ? double.NaN : series.Value(sample.Packet);
            var value = Palette.Text(double.IsNaN(v) ? "—" : UnitInTitle ? v.ToString(Format) : $"{v.ToString(Format)} {Unit}", Large ? 20 : 15, Palette.Ink, FontWeight.Medium);
            var baseline = 10 + Palette.Text(Title, 14, Palette.Ink, FontWeight.SemiBold).Baseline;
            right -= value.Width;
            if (right < limit) return;
            g.DrawText(value, new Point(right, baseline - value.Baseline));
            if (Series.Count > 1)
            {
                var name = Palette.Text(series.Name, 12, Palette.Muted);
                if (Large)
                {
                    right -= name.Width + 8;
                    g.DrawText(name, new Point(right, baseline - name.Baseline));
                }
                right -= 16;
                g.DrawRectangle(series.Brush, null, new Rect(right, baseline - 6, 10, 3), 1.5, 1.5);
            }
            right -= Large ? 28 : 12;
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
