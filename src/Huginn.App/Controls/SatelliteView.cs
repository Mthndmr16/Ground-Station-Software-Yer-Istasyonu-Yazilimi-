using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Huginn.App.Rendering;

namespace Huginn.App.Controls;

/// <summary>Model uydunun duruşunu üç boyutlu gösterir. Ayrılana kadar taşıyıcı kabuğun içindedir.</summary>
public sealed class SatelliteView : AnimatedControl
{
    public static readonly StyledProperty<double> PitchProperty = AvaloniaProperty.Register<SatelliteView, double>(nameof(Pitch));
    public static readonly StyledProperty<double> RollProperty = AvaloniaProperty.Register<SatelliteView, double>(nameof(Roll));
    public static readonly StyledProperty<double> YawProperty = AvaloniaProperty.Register<SatelliteView, double>(nameof(Yaw));
    public static readonly StyledProperty<bool> AttachedProperty = AvaloniaProperty.Register<SatelliteView, bool>(nameof(Attached), true);
    public static readonly StyledProperty<bool> MotorRunningProperty = AvaloniaProperty.Register<SatelliteView, bool>(nameof(MotorRunning));

    public double Pitch { get => GetValue(PitchProperty); set => SetValue(PitchProperty, value); }
    public double Roll { get => GetValue(RollProperty); set => SetValue(RollProperty, value); }
    public double Yaw { get => GetValue(YawProperty); set => SetValue(YawProperty, value); }
    public bool Attached { get => GetValue(AttachedProperty); set => SetValue(AttachedProperty, value); }
    public bool MotorRunning { get => GetValue(MotorRunningProperty); set => SetValue(MotorRunningProperty, value); }

    const float Distance = 58, Tilt = 16, FullSpeed = 620;
    const int MaxPixels = 450_000;
    const double RingRadius = 8.6;
    static readonly SatelliteModel Model = new();
    static readonly ImmutablePen RingPen = new(Palette.Line, 1), TickPen = new(Palette.Muted, 1), HeadingPen = new(Palette.Payload, 2.5, lineCap: PenLineCap.Round);
    static readonly IBrush Stage = new RadialGradientBrush
    {
        RadiusX = new RelativeScalar(0.62, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.55, RelativeUnit.Relative),
        GradientStops = [new(Color.Parse("#5038386A"), 0), new(Color.Parse("#242A5A6A"), 0.45), new(Color.Parse("#00161522"), 1)],
    }.ToImmutable();

    readonly SoftRenderer _renderer = new();
    // Bir kare ekrana giderken diğerine yazılır.
    readonly WriteableBitmap?[] _frames = new WriteableBitmap?[2];
    int _frame;
    // Yavaş bilgisayarda akıcılık için çözünürlük düşürülür.
    double _quality = 1, _cost;
    int _measured;
    double _pitch, _roll, _yaw, _rotor, _rotorSpeed, _lift, _open;

    protected override bool Animate(double dt)
    {
        var before = (_pitch, _roll, _yaw, _rotor, _lift, _open);
        _pitch = EaseAngle(_pitch, Pitch, dt);
        _roll = EaseAngle(_roll, Roll, dt);
        _yaw = EaseAngle(_yaw, Yaw, dt);
        _lift = Attached ? 0 : Math.Min(1, _lift + dt / 1.6);
        // Kabuk uzaklaşırken kanatlar açılır; rotor ancak ondan sonra hızlanır.
        _open = Attached ? 0 : _lift < 0.45 ? _open : Ease(_open, 1, dt, 3.5);
        _rotorSpeed = Ease(_rotorSpeed, MotorRunning && _open > 0.8 ? FullSpeed : 0, dt, 1.5);
        _rotor = (_rotor + _rotorSpeed * dt) % 360;
        return Math.Abs(before._pitch - _pitch) + Math.Abs(before._roll - _roll) + Math.Abs(before._yaw - _yaw) +
               Math.Abs(before._rotor - _rotor) + Math.Abs(before._lift - _lift) + Math.Abs(before._open - _open) > 0.002;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        for (var i = 0; i < _frames.Length; i++) { _frames[i]?.Dispose(); _frames[i] = null; }
    }

    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        if (size.Width < 20 || size.Height < 20) return;
        g.FillRectangle(Stage, new Rect(size));

        const float deg = MathF.PI / 180;
        var view = Matrix4x4.CreateRotationX(Tilt * deg);
        var body = Matrix4x4.CreateRotationY((float)_yaw * deg) * Matrix4x4.CreateRotationX((float)_pitch * deg) * Matrix4x4.CreateRotationZ((float)-_roll * deg);
        var scale = Math.Min(size.Width / 18.6, size.Height / 24.2) * Distance;

        // Yaw halkası yere paraleldir ve dönmez; gövdenin arkasında ve önünde kalan yarıları ayrı çizilir.
        DrawRing(g, view, scale, front: false);
        DrawModel(g, body * view, scale);
        DrawRing(g, view, scale, front: true);
    }

    void DrawModel(DrawingContext g, Matrix4x4 world, double scale)
    {
        var size = Bounds.Size;
        // Düşük çözünürlüklü ekranda da kenarlar keskin olsun diye en az 1,5 kat çizilir.
        var density = Math.Max(1.5, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        density = Math.Min(density, Math.Sqrt(MaxPixels / (size.Width * size.Height)));
        density = Math.Max(1, density * _quality);
        var pixels = new PixelSize((int)(size.Width * density), (int)(size.Height * density));

        _frame ^= 1;
        if (_frames[_frame] is not { } frame || frame.PixelSize != pixels)
        {
            _frames[_frame]?.Dispose();
            _frames[_frame] = frame = new WriteableBitmap(pixels, new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        var clock = Stopwatch.StartNew();
        _renderer.Begin(pixels.Width, pixels.Height, (float)(scale * density), Distance);
        Model.Draw(_renderer, world, (float)_rotor, (float)(_rotorSpeed / FullSpeed), (float)_open, (float)_lift);
        _renderer.Render();
        _renderer.CopyTo(frame);
        AdjustQuality(clock.Elapsed.TotalMilliseconds);
        using (g.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            g.DrawImage(frame, new Rect(size));
    }

    void AdjustQuality(double milliseconds)
    {
        // İlk kareler kod derlenirken yavaştır; ölçüme girmez.
        if (++_measured < 30) return;
        _cost = _cost == 0 ? milliseconds : _cost + (milliseconds - _cost) * 0.1;
        var next = _cost > 22 ? Math.Max(0.5, _quality * 0.85) : _cost < 10 ? Math.Min(1, _quality / 0.85) : _quality;
        if (next == _quality) return;
        (_quality, _cost, _measured) = (next, 0, 10);
    }

    void DrawRing(DrawingContext g, Matrix4x4 view, double scale, bool front)
    {
        const double level = -6.2;
        Point At(double degrees, double radius)
        {
            var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
            var p = Vector3.Transform(new Vector3((float)(sin * radius), (float)level, (float)(cos * radius)), view);
            var k = scale / (Distance - p.Z);
            return new Point(Bounds.Width / 2 + p.X * k, Bounds.Height / 2 - p.Y * k);
        }
        // Ön yarı -90° ile 90° arasıdır.
        static bool IsFront(double a) => Math.Cos(a * Math.PI / 180) >= 0;
        var start = front ? -90 : 90;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(At(start, RingRadius), false);
            for (var a = 3; a <= 180; a += 3) path.LineTo(At(start + a, RingRadius));
            path.EndFigure(false);
        }
        g.DrawGeometry(null, RingPen, geometry);
        for (var a = 0; a < 360; a += 15)
            if (IsFront(a) == front) g.DrawLine(a % 90 == 0 ? TickPen : RingPen, At(a, RingRadius), At(a, RingRadius - (a % 90 == 0 ? 0.9 : 0.45)));
        for (var a = _yaw - 9; a < _yaw + 9; a += 3)
            if (IsFront(a + 1.5) == front) g.DrawLine(HeadingPen, At(a, RingRadius), At(a + 3, RingRadius));
    }
}
