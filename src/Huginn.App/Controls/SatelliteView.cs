using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Huginn.App.Controls;

/// <summary>
/// Model uydunun duruşunu üç boyutlu gösterir. Ölçüler 2022 modelinden alınmıştır: silindir gövde,
/// iki uçta koni, üstte dört kanatlı iki rotor. Ayrılana kadar taşıyıcı kabuğun içindedir.
/// </summary>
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

    const int Sides = 20;
    const float Distance = 58;
    readonly record struct Face(Vector3[] Points, Color Color, bool TwoSided = false);
    static readonly Color Light = Color.Parse("#E4E2EE"), Dark = Color.Parse("#4A4762"), Shaft = Color.Parse("#8F8BA6");
    static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(0.55f, 0.75f, 0.8f));
    static readonly Face[] Hull = BuildHull();

    double _pitch, _roll, _yaw, _rotor, _rotorSpeed, _shell = 0;

    protected override bool Animate(double dt)
    {
        var before = (_pitch, _roll, _yaw, _rotor, _shell);
        _pitch = EaseAngle(_pitch, Pitch, dt);
        _roll = EaseAngle(_roll, Roll, dt);
        _yaw = EaseAngle(_yaw, Yaw, dt);
        _rotorSpeed = Ease(_rotorSpeed, MotorRunning ? 620 : 0, dt, 1.5);
        _rotor = (_rotor + _rotorSpeed * dt) % 360;
        _shell = Attached ? 0 : Math.Min(1, _shell + dt / 1.6);
        return Math.Abs(before._pitch - _pitch) + Math.Abs(before._roll - _roll) + Math.Abs(before._yaw - _yaw) +
               Math.Abs(before._rotor - _rotor) + Math.Abs(before._shell - _shell) > 0.01;
    }

    static Face[] BuildHull()
    {
        var faces = new List<Face>();
        // Şeritler dönüşü görünür kılar.
        Color Stripe(int i) => i / (Sides / 4) % 2 == 0 ? Light : Palette.PayloadColor;
        Frustum(faces, 3.5f, 3.5f, -5, 3, Stripe);
        Frustum(faces, 3.5f, 3.0f, 3, 5, _ => Dark);
        Frustum(faces, 2.0f, 3.5f, -10, -5, Stripe);
        Frustum(faces, 0.28f, 0.28f, 5, 9.6f, _ => Shaft);
        faces.Add(Cap(3.0f, 5, Dark, up: true));
        faces.Add(Cap(2.0f, -10, Dark, up: false));
        return [.. faces];
    }

    static Vector3 Ring(float radius, float y, float i)
    {
        var a = i * MathF.Tau / Sides;
        return new Vector3(radius * MathF.Cos(a), y, radius * MathF.Sin(a));
    }

    static void Frustum(List<Face> faces, float bottomRadius, float topRadius, float bottom, float top, Func<int, Color> color)
    {
        for (var i = 0; i < Sides; i++)
            faces.Add(new Face([Ring(bottomRadius, bottom, i), Ring(topRadius, top, i), Ring(topRadius, top, i + 1), Ring(bottomRadius, bottom, i + 1)], color(i)));
    }

    static Face Cap(float radius, float y, Color color, bool up)
    {
        var points = Enumerable.Range(0, Sides).Select(i => Ring(radius, y, up ? -i : i)).ToArray();
        return new Face(points, color);
    }

    static IEnumerable<Face> Blades(float y, double angle)
    {
        for (var i = 0; i < 4; i++)
        {
            var spin = Matrix4x4.CreateRotationY((float)((angle + i * 90) * Math.PI / 180));
            Vector3[] blade = [new(0.3f, y, 0.35f), new(7, y - 0.1f, 0.55f), new(7, y + 0.5f, -0.55f), new(0.3f, y + 0.4f, -0.35f)];
            yield return new Face([.. blade.Select(p => Vector3.Transform(p, spin))], i % 2 == 0 ? Light : Palette.PayloadColor, TwoSided: true);
        }
    }

    public override void Render(DrawingContext g)
    {
        g.FillRectangle(Palette.Panel, new Rect(Bounds.Size));
        var scale = (float)Math.Min(Bounds.Width / 19, Bounds.Height / 27) * Distance;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);

        const float deg = MathF.PI / 180;
        var body = Matrix4x4.CreateRotationY((float)_yaw * deg) * Matrix4x4.CreateRotationX((float)_pitch * deg) * Matrix4x4.CreateRotationZ((float)-_roll * deg);
        var view = Matrix4x4.CreateRotationX(18 * deg);
        var world = body * view;

        Point Project(Vector3 p)
        {
            var k = scale / (Distance - p.Z);
            return new Point(center.X + p.X * k, center.Y - p.Y * k);
        }

        void Axis(Vector3 direction)
        {
            var pen = new ImmutablePen(Palette.Line, 1);
            g.DrawLine(pen, Project(Vector3.Transform(-direction, view)), Project(Vector3.Transform(direction, view)));
        }
        Axis(new Vector3(16, 0, 0));
        Axis(new Vector3(0, 16, 0));
        Axis(new Vector3(0, 0, 16));

        // Kapalıyken kanatlar gövdeye katlı durur; ayrılınca açılır.
        IEnumerable<Face> faces = Hull;
        if (_shell > 0.15) faces = faces.Concat(Blades(9.0f, _rotor)).Concat(Blades(7.0f, -_rotor));
        var offset = Vector3.Zero;
        Draw(g, faces, world, offset, Project, 1);

        if (_shell >= 1) return;
        var shell = new List<Face>();
        Frustum(shell, 4.6f, 4.6f, -11, 11, _ => Palette.CarrierColor);
        shell.Add(Cap(4.6f, 11, Palette.CarrierColor, true));
        var lift = Matrix4x4.CreateTranslation(0, (float)(_shell * _shell * 26), 0) * world;
        Draw(g, shell, lift, offset, Project, 0.34 * (1 - _shell));
    }

    static void Draw(DrawingContext g, IEnumerable<Face> faces, Matrix4x4 world, Vector3 offset, Func<Vector3, Point> project, double opacity)
    {
        var visible = new List<(float Depth, Vector3[] Points, Color Color)>();
        foreach (var face in faces)
        {
            var points = Array.ConvertAll(face.Points, p => Vector3.Transform(p, world) + offset);
            var normal = Vector3.Normalize(Vector3.Cross(points[1] - points[0], points[2] - points[0]));
            var middle = points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Length;
            var toEye = Vector3.Normalize(new Vector3(0, 0, Distance) - middle);
            if (Vector3.Dot(normal, toEye) < 0)
            {
                if (!face.TwoSided) continue;
                normal = -normal;
            }
            var light = 0.42f + 0.58f * Math.Max(0, Vector3.Dot(normal, LightDirection));
            var c = face.Color;
            visible.Add((middle.Z, points, new Color((byte)(255 * opacity), (byte)(c.R * light), (byte)(c.G * light), (byte)(c.B * light))));
        }

        foreach (var (_, points, color) in visible.OrderBy(f => f.Depth))
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(project(points[0]), true);
                foreach (var p in points.AsSpan(1)) path.LineTo(project(p));
                path.EndFigure(true);
            }
            var brush = new ImmutableSolidColorBrush(color);
            // İnce kenar çizgisi yüzeyler arasındaki dikiş boşluklarını kapatır.
            g.DrawGeometry(brush, opacity >= 1 ? new ImmutablePen(brush, 0.7) : null, geometry);
        }
    }
}
