using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Huginn.Core.Telemetry;

namespace Huginn.App.Controls;

/// <summary>
/// Görev yükünün altındaki kameranın göreceği araziyi yükseklik, konum ve yaw değerinden canlandırır.
/// Gerçek video değildir; bunu görüntünün üstünde de yazar.
/// </summary>
public sealed class CameraView : AnimatedControl
{
    public static readonly StyledProperty<double> AltitudeProperty = AvaloniaProperty.Register<CameraView, double>(nameof(Altitude));
    public static readonly StyledProperty<double> YawProperty = AvaloniaProperty.Register<CameraView, double>(nameof(Yaw));
    public static readonly StyledProperty<bool> ActiveProperty = AvaloniaProperty.Register<CameraView, bool>(nameof(Active));
    public static readonly StyledProperty<double> LatitudeProperty = AvaloniaProperty.Register<CameraView, double>(nameof(Latitude));
    public static readonly StyledProperty<double> LongitudeProperty = AvaloniaProperty.Register<CameraView, double>(nameof(Longitude));

    public double Altitude { get => GetValue(AltitudeProperty); set => SetValue(AltitudeProperty, value); }
    public double Yaw { get => GetValue(YawProperty); set => SetValue(YawProperty, value); }
    public bool Active { get => GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }
    public double Latitude { get => GetValue(LatitudeProperty); set => SetValue(LatitudeProperty, value); }
    public double Longitude { get => GetValue(LongitudeProperty); set => SetValue(LongitudeProperty, value); }

    const double Cell = 60, MaxAltitude = 1200;
    static readonly ImmutableSolidColorBrush[] Fields =
        [.. new[] { "#4C5A38", "#5E6B3F", "#77743F", "#8A7F4B", "#3F5135", "#6B5E3C", "#56643A", "#947F55" }.Select(c => new ImmutableSolidColorBrush(Color.Parse(c)))];
    static readonly ImmutablePen Hedge = new(new ImmutableSolidColorBrush(Color.Parse("#39452C")), 2), Road = new(new ImmutableSolidColorBrush(Color.Parse("#A9A392")), 7);
    static readonly ImmutablePen Sight = new(new ImmutableSolidColorBrush(Color.Parse("#EDEBF5"), 0.85), 1.5);

    double _altitude, _yaw, _east, _north;

    protected override bool Animate(double dt)
    {
        if (!Active) return false;
        // Çizilen alan yükseklikle büyür; arızalı bir sensörün 44 km'si ekranı kilitlemesin.
        _altitude = Ease(_altitude, Math.Clamp(Altitude, 0, MaxAltitude), dt);
        _yaw = EaseAngle(_yaw, Yaw, dt);
        // Konum kilidi yokken son bilinen yerde kalınır.
        if (new GeoPoint(Latitude, Longitude, 0).HasFix)
        {
            var east = Longitude * 111_320 * Math.Cos(Latitude * Math.PI / 180);
            var north = Latitude * 111_320;
            var jump = Math.Abs(east - _east) + Math.Abs(north - _north) > 2000;
            _east = jump ? east : Ease(_east, east, dt);
            _north = jump ? north : Ease(_north, north, dt);
        }
        return true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActiveProperty) InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        g.FillRectangle(Active ? Palette.Ground : Palette.Panel, new Rect(size));
        if (!Active)
        {
            var text = Palette.Text("Görüntü uçuşla birlikte başlar", 13, Palette.Muted);
            g.DrawText(text, new Point((size.Width - text.Width) / 2, (size.Height - text.Height) / 2));
            DrawTitle(g);
            return;
        }

        // Kamera 60° görüş açılı; yerdeyken ölçek sınırlanır.
        var scale = size.Height / (2 * Math.Max(12, _altitude) * Math.Tan(Math.PI / 6));
        var reach = Math.Sqrt(size.Width * size.Width + size.Height * size.Height) / 2 / scale;
        var transform = Matrix.CreateTranslation(-_east, _north) * Matrix.CreateScale(scale, scale) *
                        Matrix.CreateRotation(-_yaw * Math.PI / 180) * Matrix.CreateTranslation(size.Width / 2, size.Height / 2);
        using (g.PushTransform(transform))
        {
            for (var x = Math.Floor((_east - reach) / Cell); x <= (_east + reach) / Cell; x++)
                for (var y = Math.Floor((_north - reach) / Cell); y <= (_north + reach) / Cell; y++)
                {
                    // Komşu hücreler ikişerli birleşince arazi satranç tahtasına benzemez.
                    var row = (long)y;
                    var column = (long)Math.Floor((x + (row & 1)) / 2);
                    var hash = (uint)((column * 73856093) ^ (row * 19349663));
                    var cell = new Rect(x * Cell, -(y + 1) * Cell, Cell + 0.5, Cell + 0.5);
                    g.FillRectangle(Fields[hash / 7 % Fields.Length], cell);
                    g.DrawLine(Hedge, cell.BottomLeft, cell.BottomRight);
                    if ((((long)x + (row & 1)) & 1) == 0) g.DrawLine(Hedge, cell.TopLeft, cell.BottomLeft);
                }
            for (var x = Math.Floor((_east - reach) / (Cell * 7)); x <= (_east + reach) / (Cell * 7) + 1; x++)
                g.DrawLine(Road, new Point(x * Cell * 7, -_north - reach), new Point(x * Cell * 7, -_north + reach));
            for (var y = Math.Floor((_north - reach) / (Cell * 10)); y <= (_north + reach) / (Cell * 10) + 1; y++)
                g.DrawLine(Road, new Point(_east - reach, -y * Cell * 10), new Point(_east + reach, -y * Cell * 10));
        }

        var c = new Point(size.Width / 2, size.Height / 2);
        g.DrawLine(Sight, c + new Point(-22, 0), c + new Point(-7, 0));
        g.DrawLine(Sight, c + new Point(7, 0), c + new Point(22, 0));
        g.DrawLine(Sight, c + new Point(0, -22), c + new Point(0, -7));
        g.DrawLine(Sight, c + new Point(0, 7), c + new Point(0, 22));

        var note = Palette.Text("Telemetriden canlandırma, gerçek görüntü değil", 11, Palette.Ink);
        g.FillRectangle(new ImmutableSolidColorBrush(Palette.GroundColor, 0.75), new Rect(0, size.Height - 24, size.Width, 24));
        g.DrawText(note, new Point(12, size.Height - 12 - note.Height / 2));
        DrawTitle(g);
    }

    static void DrawTitle(DrawingContext g)
    {
        var title = Palette.Text("Kamera", 13, Palette.Ink, FontWeight.Medium);
        g.DrawRectangle(new ImmutableSolidColorBrush(Palette.GroundColor, 0.75), null, new Rect(8, 8, title.Width + 16, title.Height + 6), 6, 6);
        g.DrawText(title, new Point(16, 11));
    }
}
