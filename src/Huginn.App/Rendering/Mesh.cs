using System.Numerics;

namespace Huginn.App.Rendering;

readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector2 Uv);

/// <summary>Yüzeyin ışığa tepkisi. Renkler doğrusal uzaydadır.</summary>
sealed class Material
{
    public Vector3 Albedo { get; init; }
    public float Roughness { get; init; } = 0.4f;
    public float Metal { get; init; }
    public Vector3 Emission { get; init; }
    /// <summary>Verilirse renk, pürüz, metal ve ışıma dokudan okunur.</summary>
    public SurfaceTexture? Texture { get; init; }
    public bool TwoSided { get; init; }

    public static Vector3 Linear(uint rgb)
    {
        static float Channel(uint v) => MathF.Pow((v & 255) / 255f, 2.2f);
        return new Vector3(Channel(rgb >> 16), Channel(rgb >> 8), Channel(rgb));
    }
}

sealed class Mesh(Vertex[] vertices, int[] indices, Material material)
{
    public Vertex[] Vertices => vertices;
    public int[] Indices => indices;
    public Material Material => material;

    /// <summary>Kesiti dikey eksen etrafında döndürür. Kesit aşağıdan yukarı verilir; köşeler keskin kalır.</summary>
    public static Mesh Lathe(Material material, int sides, params ReadOnlySpan<Vector2> profile)
    {
        var vertices = new List<Vertex>();
        var indices = new List<int>();
        for (var s = 0; s + 1 < profile.Length; s++)
        {
            var (a, b) = (profile[s], profile[s + 1]);
            var slope = Vector2.Normalize(new Vector2(b.Y - a.Y, a.X - b.X));
            var first = vertices.Count;
            for (var i = 0; i <= sides; i++)
            {
                var u = (float)i / sides;
                var (sin, cos) = MathF.SinCos(u * MathF.Tau);
                var normal = new Vector3(slope.X * cos, slope.Y, slope.X * sin);
                vertices.Add(new(new(a.X * cos, a.Y, a.X * sin), normal, new(u, a.Y)));
                vertices.Add(new(new(b.X * cos, b.Y, b.X * sin), normal, new(u, b.Y)));
            }
            for (var i = 0; i < sides; i++)
            {
                var k = first + i * 2;
                indices.AddRange([k, k + 1, k + 3, k, k + 3, k + 2]);
            }
        }
        return new Mesh([.. vertices], [.. indices], material);
    }

    /// <summary>Kökten uca daralan ve burulan rotor kanadı. X ekseni boyunca uzanır.</summary>
    public static Mesh Blade(Material material, float from, float to, float root, float length, int direction)
    {
        const int along = 14, around = 12;
        var points = new Vector3[(along + 1) * around];
        for (var i = 0; i <= along; i++)
        {
            var s = from + (to - from) * i / along;
            var chord = 0.45f + 0.85f * Smooth(0, 0.22f, s) - 0.55f * Smooth(0.3f, 1, s);
            if (s > 0.94f) chord *= MathF.Sqrt(Math.Max(0.05f, 1 - MathF.Pow((s - 0.94f) / 0.063f, 2)));
            var twist = (30 - 21 * s) * MathF.PI / 180 * direction;
            for (var j = 0; j < around; j++)
            {
                var (sin, cos) = MathF.SinCos(j * MathF.Tau / around);
                // Kalın ön kenar, ince arka kenar.
                var z = cos * chord * 0.5f;
                var y = sin * 0.085f * (1 + 0.6f * cos * direction) * (1.25f - 0.6f * s);
                var (ts, tc) = MathF.SinCos(twist);
                points[i * around + j] = new(root + s * length, y * tc + z * ts, z * tc - y * ts);
            }
        }
        var indices = new List<int>();
        for (var i = 0; i < along; i++)
            for (var j = 0; j < around; j++)
            {
                int a = i * around + j, b = i * around + (j + 1) % around, c = a + around, d = b + around;
                indices.AddRange([a, b, d, a, d, c]);
            }
        var normals = new Vector3[points.Length];
        for (var i = 0; i < indices.Count; i += 3)
        {
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            var n = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            normals[a] += n; normals[b] += n; normals[c] += n;
        }
        return new Mesh([.. points.Select((p, i) => new Vertex(p, Vector3.Normalize(normals[i] + new Vector3(0, 1e-6f, 0)), default))], [.. indices], material);
    }

    /// <summary>Dönen rotorun bıraktığı iz için düz halka.</summary>
    public static Mesh Disc(Material material, float inner, float outer, int sides) =>
        Lathe(material, sides, new Vector2(outer, 0), new Vector2(inner, 0));

    public static float Smooth(float from, float to, float x)
    {
        x = Math.Clamp((x - from) / (to - from), 0, 1);
        return x * x * (3 - 2 * x);
    }
}
