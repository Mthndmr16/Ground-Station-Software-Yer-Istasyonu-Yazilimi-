using System.Numerics;

namespace Huginn.App.Rendering;

/// <summary>
/// Huginn'in üç boyutlu modeli. Ana ölçüler 2022 modelindendir: silindir gövde, iki uçta koni, üstte dört
/// kanatlı iki rotor ve bunları ayrılana kadar saran taşıyıcı kabuk.
/// </summary>
sealed class SatelliteModel
{
    public const float RotorTop = 9.0f, RotorBottom = 7.0f, BladeReach = 7.4f;
    const int Sides = 72;

    static readonly Material
        Petrol = new() { Albedo = Material.Linear(0x25BFB0), Metal = 1, Roughness = 0.24f },
        Steel = new() { Albedo = Material.Linear(0xC9C7D6), Metal = 1, Roughness = 0.2f },
        Graphite = new() { Albedo = Material.Linear(0x4A4660), Metal = 0.6f, Roughness = 0.38f },
        Lens = new() { Albedo = Material.Linear(0x14121F), Roughness = 0.05f },
        Satin = new() { Albedo = Material.Linear(0xD9D7E4), Roughness = 0.34f, TwoSided = true },
        Tip = new() { Albedo = Material.Linear(0x1FA99B), Roughness = 0.3f, TwoSided = true },
        Violet = new() { Albedo = Material.Linear(0xA384F0), Roughness = 0.12f },
        Trail = new() { Albedo = Material.Linear(0xB9E9E3), TwoSided = true };

    readonly Mesh[] _hull, _hub, _shell;
    readonly (Mesh Blade, Mesh Tip)[] _blades =
        [(Mesh.Blade(Satin, 0, 0.8f, 0, 6.3f, 1), Mesh.Blade(Tip, 0.8f, 1, 0, 6.3f, 1)), (Mesh.Blade(Satin, 0, 0.8f, 0, 6.3f, -1), Mesh.Blade(Tip, 0.8f, 1, 0, 6.3f, -1))];
    readonly Mesh _trail = Mesh.Disc(Trail, 1.4f, BladeReach, 160);

    public SatelliteModel()
    {
        var skin = new Material { Texture = new SurfaceTexture() };
        Mesh Lathe(Material m, params ReadOnlySpan<Vector2> profile) => Mesh.Lathe(m, Sides, profile);

        _hull =
        [
            Lathe(skin, new(2.0f, -9.9f), new(3.44f, -5.12f)),
            Lathe(skin, new(3.5f, -4.88f), new(3.5f, 2.88f)),
            Lathe(skin, new(3.44f, 3.12f), new(3.02f, 4.86f)),
            // Bölümleri ayıran eloksal halkalar
            Lathe(Petrol, new(3.42f, -5.16f), new(3.62f, -5.08f), new(3.62f, -4.92f), new(3.48f, -4.84f)),
            Lathe(Petrol, new(3.48f, 2.84f), new(3.62f, 2.92f), new(3.62f, 3.08f), new(3.42f, 3.16f)),
            // Üst kapak ve motor yuvası
            Lathe(Graphite, new(3.02f, 4.84f), new(3.06f, 4.92f), new(2.9f, 5.05f), new(1.75f, 5.05f)),
            Lathe(Graphite, new(1.75f, 5.0f), new(1.75f, 5.45f), new(1.6f, 5.58f), new(0.3f, 5.58f)),
            Lathe(Petrol, new(1.78f, 5.18f), new(1.78f, 5.3f)),
            Lathe(Steel, new(0.3f, 5.5f), new(0.3f, 9.7f)),
            // Alt kamera
            Lathe(Graphite, new(0.98f, -10.1f), new(1.85f, -10.1f), new(2.04f, -9.96f), new(2.04f, -9.84f)),
            Lathe(Steel, new(0.9f, -10.22f), new(1.12f, -10.22f), new(1.12f, -10.05f)),
            Lathe(Lens, new(0, -10.62f), new(0.35f, -10.57f), new(0.65f, -10.42f), new(0.9f, -10.18f)),
        ];
        _hub =
        [
            Lathe(Graphite, new(0.3f, -0.36f), new(0.82f, -0.3f), new(0.9f, -0.2f), new(0.9f, 0.2f), new(0.82f, 0.3f), new(0.3f, 0.36f)),
            Lathe(Petrol, new(0.93f, -0.07f), new(0.93f, 0.07f)),
        ];
        _shell =
        [
            Lathe(Violet, new(4.6f, -11), new(4.6f, 10.5f), new(4.35f, 10.9f), new(3.6f, 11.1f), new(0, 11.1f)),
            Lathe(Violet, new(4.7f, -11.05f), new(4.7f, -10.5f)),
            Lathe(Violet, new(4.7f, 3.1f), new(4.7f, 3.4f)),
            Lathe(Violet, new(4.7f, -5.4f), new(4.7f, -5.1f)),
            Lathe(Violet, new(4.7f, 9.9f), new(4.7f, 10.45f)),
        ];
    }

    /// <param name="open">Kanatların açıklığı: 0 gövdeye katlı, 1 uçuşta.</param>
    /// <param name="speed">Rotorun tam hıza oranı.</param>
    /// <param name="lift">Taşıyıcı kabuğun uzaklaşması: 0 takılı, 1 gitmiş.</param>
    public void Draw(SoftRenderer renderer, Matrix4x4 world, float rotor, float speed, float open, float lift)
    {
        foreach (var part in _hull) renderer.Add(part, world);
        Rotor(renderer, world, RotorTop, rotor, open, _blades[0]);
        Rotor(renderer, world, RotorBottom, -rotor, open, _blades[1]);

        if (speed > 0.05f && open > 0.9f)
        {
            const float deg = MathF.PI / 180;
            foreach (var (y, turn, mirror) in ((float, float, float)[])[(RotorBottom, -rotor, 1f), (RotorTop, rotor, -1f)])
                renderer.Add(_trail, Matrix4x4.CreateScale(1, 1, mirror) * Matrix4x4.CreateRotationY(turn * deg) * Matrix4x4.CreateTranslation(0, y, 0) * world,
                    SoftRenderer.Pass.Blur, 0.24f * speed);
        }
        if (lift >= 1) return;
        var shell = Matrix4x4.CreateTranslation(0, lift * lift * 26, 0) * world;
        foreach (var facing in (ReadOnlySpan<int>)[-1, 1])
            foreach (var part in _shell) renderer.Add(part, shell, SoftRenderer.Pass.Glass, 1 - lift, facing);
    }

    void Rotor(SoftRenderer renderer, Matrix4x4 world, float y, float angle, float open, (Mesh Blade, Mesh Tip) blade)
    {
        const float deg = MathF.PI / 180;
        var spin = Matrix4x4.CreateRotationY(angle * deg) * Matrix4x4.CreateTranslation(0, y, 0) * world;
        foreach (var part in _hub) renderer.Add(part, spin);
        // Alt rotor gövdenin üstüne ancak kısalarak sığar.
        var length = y == RotorTop ? 1 : 0.3f + 0.7f * open;
        for (var i = 0; i < 4; i++)
        {
            var hinge = Matrix4x4.CreateScale(length, 1, 1) * Matrix4x4.CreateRotationZ(-62 * deg * (1 - open)) *
                        Matrix4x4.CreateTranslation(0.85f, 0, 0) * Matrix4x4.CreateRotationY(i * 90 * deg) * spin;
            renderer.Add(blade.Blade, hinge);
            renderer.Add(blade.Tip, hinge);
        }
    }
}
