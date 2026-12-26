using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Huginn.Core.Simulation;
using Huginn.Core.Telemetry;

namespace Huginn.App.Controls;

/// <summary>Görev yükü ve taşıyıcının izini aynı haritada gösterir. Sürüklenir, tekerlekle yakınlaşır.</summary>
public sealed class MapView : Control
{
    public static readonly StyledProperty<IReadOnlyList<Sample>> SamplesProperty =
        AvaloniaProperty.Register<MapView, IReadOnlyList<Sample>>(nameof(Samples), []);
    public static readonly StyledProperty<bool> FollowProperty = AvaloniaProperty.Register<MapView, bool>(nameof(Follow), true);

    public IReadOnlyList<Sample> Samples { get => GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    public bool Follow { get => GetValue(FollowProperty); set => SetValue(FollowProperty, value); }

    const int TileSize = 256, MinZoom = 4, MaxZoom = 19;
    readonly TileStore _tiles = new();
    int _zoom = 17;
    // Dünya konumu 0–1 arası Web Mercator birimindedir, yakınlaştırmadan bağımsızdır.
    Point _center = Project(FlightSimulator.LaunchLatitude, FlightSimulator.LaunchLongitude);
    Point? _drag;

    static MapView() => AffectsRender<MapView>(SamplesProperty, FollowProperty);

    public MapView()
    {
        ClipToBounds = true;
        _tiles.TileReady += () => Dispatcher.UIThread.Post(InvalidateVisual);
    }

    double WorldSize => TileSize * Math.Pow(2, _zoom);

    static Point Project(double latitude, double longitude)
    {
        var sin = Math.Sin(Math.Clamp(latitude, -85, 85) * Math.PI / 180);
        return new Point(longitude / 360 + 0.5, 0.5 - Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI));
    }

    public void ZoomBy(int steps, Point? anchor = null)
    {
        var next = Math.Clamp(_zoom + steps, MinZoom, MaxZoom);
        if (next == _zoom) return;
        var a = Follow ? default : (anchor ?? new Point(Bounds.Width / 2, Bounds.Height / 2)) - new Point(Bounds.Width / 2, Bounds.Height / 2);
        var under = _center + a / WorldSize;
        _zoom = next;
        _center = under - a / WorldSize;
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SamplesProperty && change.Property != FollowProperty || !Follow) return;
        if (LastFix(p => p.Payload) is { } fix) _center = Project(fix.Latitude, fix.Longitude);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ZoomBy(Math.Sign(e.Delta.Y), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _drag = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not { } from) return;
        var to = e.GetPosition(this);
        if (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) < 2) return;
        SetCurrentValue(FollowProperty, false);
        _center -= (to - from) / WorldSize;
        _drag = to;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = null;
    }

    GeoPoint? LastFix(Func<TelemetryPacket, GeoPoint> pick)
    {
        for (var i = Samples.Count - 1; i >= 0; i--)
            if (pick(Samples[i].Packet) is { HasFix: true } fix) return fix;
        return null;
    }

    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        g.FillRectangle(Palette.Ground, new Rect(size));
        var world = WorldSize;
        var origin = new Point(_center.X * world - size.Width / 2, _center.Y * world - size.Height / 2);
        var count = 1 << _zoom;

        for (var x = (int)Math.Floor(origin.X / TileSize); x * TileSize < origin.X + size.Width; x++)
            for (var y = (int)Math.Floor(origin.Y / TileSize); y * TileSize < origin.Y + size.Height; y++)
            {
                if (y < 0 || y >= count) continue;
                var target = new Rect(Math.Floor(x * TileSize - origin.X), Math.Floor(y * TileSize - origin.Y), TileSize, TileSize);
                var wrapped = ((x % count) + count) % count;
                if (_tiles.Get(_zoom, wrapped, y) is { } tile) { g.DrawImage(tile, target); continue; }
                // Karo gelene kadar bir üst seviyenin ilgili çeyreği gösterilir.
                if (_tiles.Peek(_zoom - 1, wrapped / 2, y / 2) is { } parent)
                    g.DrawImage(parent, new Rect(wrapped % 2 * 128, y % 2 * 128, 128, 128), target);
                else g.DrawRectangle(new ImmutablePen(Palette.Line, 0.5), target);
            }

        Point Screen(GeoPoint p)
        {
            var w = Project(p.Latitude, p.Longitude);
            return new Point(w.X * world - origin.X, w.Y * world - origin.Y);
        }

        Track(g, p => p.Carrier, Palette.Carrier, Screen);
        Track(g, p => p.Payload, Palette.Payload, Screen);
        // Ayrılmadan önce iki konum üst üstedir; tek etiket yeter.
        var payload = LastFix(p => p.Payload);
        var carrier = LastFix(p => p.Carrier);
        var apart = payload is { } a && carrier is { } b && Distance(Screen(a), Screen(b)) > 26;
        if (carrier is { } c) Marker(g, Screen(c), Palette.Carrier, apart || payload is null ? "Taşıyıcı" : "");
        if (payload is { } f) Marker(g, Screen(f), Palette.Payload, "Görev yükü");

        var credit = Palette.Text("© OpenStreetMap katkıcıları", 10.5, Palette.Ink);
        g.FillRectangle(new ImmutableSolidColorBrush(Palette.GroundColor, 0.75), new Rect(size.Width - credit.Width - 12, size.Height - 19, credit.Width + 12, 19));
        g.DrawText(credit, new Point(size.Width - credit.Width - 6, size.Height - 9.5 - credit.Height / 2));
        ScaleBar(g, size);
    }

    static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    void Track(DrawingContext g, Func<TelemetryPacket, GeoPoint> pick, IBrush brush, Func<GeoPoint, Point> screen)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            var started = false;
            // Uzun kayıtlarda her noktayı çizmek gereksizdir.
            var stride = Math.Max(1, Samples.Count / 3000);
            for (var i = 0; i < Samples.Count; i += stride)
            {
                var fix = pick(Samples[i].Packet);
                if (!fix.HasFix) continue;
                if (started) path.LineTo(screen(fix));
                else path.BeginFigure(screen(fix), false);
                started = true;
            }
            if (started) path.EndFigure(false);
        }
        g.DrawGeometry(null, new Pen(new SolidColorBrush(((ISolidColorBrush)brush).Color, 0.18), 9, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        g.DrawGeometry(null, new Pen(brush, 2.5, lineJoin: PenLineJoin.Round), geometry);
    }

    static void Marker(DrawingContext g, Point at, IBrush brush, string label)
    {
        g.DrawEllipse(new SolidColorBrush(((ISolidColorBrush)brush).Color, 0.25), null, at, 15, 15);
        g.DrawEllipse(brush, new Pen(Palette.Ink, 2), at, 6.5, 6.5);
        if (label.Length == 0) return;
        var text = Palette.Text(label, 12, Palette.Ink, FontWeight.Medium);
        var box = new Rect(at.X + 18, at.Y - text.Height / 2 - 2, text.Width + 12, text.Height + 4);
        g.DrawRectangle(new ImmutableSolidColorBrush(Palette.GroundColor, 0.85), null, box, 6, 6);
        g.DrawText(text, new Point(box.X + 6, box.Y + 2));
    }

    void ScaleBar(DrawingContext g, Size size)
    {
        var latitude = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * _center.Y)));
        var metersPerPixel = 40_075_016 * Math.Cos(latitude) / WorldSize;
        var meters = 1.0;
        foreach (var m in (ReadOnlySpan<double>)[10, 20, 50, 100, 200, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4, 1e5, 2e5, 5e5])
            if (m / metersPerPixel <= 90) meters = m;
        var width = meters / metersPerPixel;
        var y = size.Height - 10;
        var pen = new ImmutablePen(Palette.Ink, 1.5);
        g.DrawRectangle(new ImmutableSolidColorBrush(Palette.GroundColor, 0.75), null, new Rect(4, y - 20, width + 12, 25), 6, 6);
        g.DrawLine(pen, new Point(10, y), new Point(10 + width, y));
        g.DrawLine(pen, new Point(10, y - 4), new Point(10, y));
        g.DrawLine(pen, new Point(10 + width, y - 4), new Point(10 + width, y));
        var text = Palette.Text(meters >= 1000 ? $"{meters / 1000:0} km" : $"{meters:0} m", 11, Palette.Ink);
        g.DrawText(text, new Point(14, y - text.Height - 2));
    }
}
