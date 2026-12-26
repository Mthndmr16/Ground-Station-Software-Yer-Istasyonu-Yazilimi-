using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace Huginn.App.Rendering;

/// <summary>
/// Ekran kartı gerektirmeyen küçük üç boyutlu çizici: piksel başına aydınlatma, stüdyo yansımaları ve
/// dört örnekli kenar yumuşatma. Satır bantlarını işlemci çekirdeklerine dağıtır.
/// </summary>
sealed class SoftRenderer
{
    const int Samples = 4, Band = 32;
    static readonly float[] SampleX = [0.375f, 0.875f, 0.125f, 0.625f], SampleY = [0.125f, 0.375f, 0.625f, 0.875f];

    /// <summary>Saydam yüzeylerin çizim biçimi.</summary>
    public enum Pass { Opaque, Glass, Blur }

    record struct Corner(float X, float Y, float InverseDepth, Vector3 Normal, Vector2 Uv);
    record struct Triangle(int A, int B, int C, float InverseArea, float Top, float Bottom, Material Material, Pass Pass, float Opacity);

    readonly List<Corner> _corners = [];
    readonly List<Triangle> _triangles = [];
    float[] _depth = [];
    uint[] _color = [];
    int[] _resolved = [];
    int _width, _height;
    float _scale, _distance;

    public void Begin(int width, int height, float scale, float distance)
    {
        (_width, _height, _scale, _distance) = (width, height, scale, distance);
        _corners.Clear();
        _triangles.Clear();
        if (_resolved.Length == width * height) return;
        _depth = new float[width * height * Samples];
        _color = new uint[width * height * Samples];
        _resolved = new int[width * height];
    }

    /// <param name="facing">1 yalnızca ön yüzleri, -1 yalnızca arka yüzleri, 0 ikisini de çizer.</param>
    public void Add(Mesh mesh, Matrix4x4 world, Pass pass = Pass.Opaque, float opacity = 1, int facing = 1)
    {
        var first = _corners.Count;
        foreach (var v in mesh.Vertices)
        {
            var p = Vector3.Transform(v.Position, world);
            var inverse = 1 / (_distance - p.Z);
            _corners.Add(new(_width * 0.5f + p.X * _scale * inverse, _height * 0.5f - p.Y * _scale * inverse, inverse,
                Vector3.Normalize(Vector3.TransformNormal(v.Normal, world)), v.Uv));
        }
        if (mesh.Material.TwoSided) facing = 0;
        var indices = mesh.Indices;
        for (var i = 0; i < indices.Length; i += 3)
        {
            var (ia, ib, ic) = (first + indices[i], first + indices[i + 1], first + indices[i + 2]);
            var (a, b, c) = (_corners[ia], _corners[ib], _corners[ic]);
            var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (Math.Abs(area) < 1e-6f || facing != 0 && area * facing > 0) continue;
            _triangles.Add(new(ia, ib, ic, 1 / area, Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), mesh.Material, pass, opacity));
        }
    }

    public void Render() => Parallel.For(0, (_height + Band - 1) / Band, band =>
    {
        var top = band * Band;
        var bottom = Math.Min(_height, top + Band);
        Array.Clear(_depth, top * _width * Samples, (bottom - top) * _width * Samples);
        Array.Clear(_color, top * _width * Samples, (bottom - top) * _width * Samples);
        foreach (ref readonly var t in CollectionsMarshal.AsSpan(_triangles))
            if (t.Bottom >= top && t.Top < bottom) Fill(t, top, bottom);
        Resolve(top, bottom);
    });

    void Fill(in Triangle t, int top, int bottom)
    {
        var corners = CollectionsMarshal.AsSpan(_corners);
        ref readonly var a = ref corners[t.A];
        ref readonly var b = ref corners[t.B];
        ref readonly var c = ref corners[t.C];
        var left = Math.Max(0, (int)Math.Min(a.X, Math.Min(b.X, c.X)));
        var right = Math.Min(_width - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X)));
        top = Math.Max(top, (int)t.Top);
        bottom = Math.Min(bottom - 1, (int)t.Bottom);
        // Ağırlıklar ekranda doğrusaldır: w = x·dx + y·dy + sabit
        float bx = (c.Y - a.Y) * t.InverseArea, by = -(c.X - a.X) * t.InverseArea;
        float cx = -(b.Y - a.Y) * t.InverseArea, cy = (b.X - a.X) * t.InverseArea;

        for (var y = top; y <= bottom; y++)
        {
            // İnce uzun üçgenlerde boş pikselleri gezmemek için satırın dolu aralığı önceden bulunur.
            float from = left, to = right;
            var middle = y + 0.5f - a.Y;
            Narrow(bx, by, 0, middle, a.X, ref from, ref to);
            Narrow(cx, cy, 0, middle, a.X, ref from, ref to);
            Narrow(-bx - cx, -by - cy, 1, middle, a.X, ref from, ref to);
            for (var x = (int)from; x <= to; x++)
            {
                var index = (y * _width + x) * Samples;
                var covered = 0;
                for (var s = 0; s < Samples; s++)
                {
                    float px = x + SampleX[s] - a.X, py = y + SampleY[s] - a.Y;
                    float wb = px * bx + py * by, wc = px * cx + py * cy, wa = 1 - wb - wc;
                    if (wa < 0 || wb < 0 || wc < 0) continue;
                    var inverse = wa * a.InverseDepth + wb * b.InverseDepth + wc * c.InverseDepth;
                    if (inverse <= _depth[index + s]) continue;
                    covered |= 1 << s;
                    if (t.Pass == Pass.Opaque) _depth[index + s] = inverse;
                }
                if (covered == 0) continue;

                float mx = x + 0.5f - a.X, my = y + 0.5f - a.Y;
                float gb = mx * bx + my * by, gc = mx * cx + my * cy, ga = 1 - gb - gc;
                // Piksel ortası üçgenin biraz dışına düşebilir. Kenardan görünen kıymık üçgenlerde taşma sınırlanır.
                if (Math.Min(ga, Math.Min(gb, gc)) < -1) (gb, gc) = (Math.Clamp(gb, 0, 1), Math.Clamp(gc, 0, 1 - Math.Clamp(gb, 0, 1)));
                ga = 1 - gb - gc;
                var depth = 1 / (ga * a.InverseDepth + gb * b.InverseDepth + gc * c.InverseDepth);
                float pa = ga * a.InverseDepth * depth, pb = gb * b.InverseDepth * depth, pc = gc * c.InverseDepth * depth;
                var normal = Vector3.Normalize(a.Normal * pa + b.Normal * pb + c.Normal * pc);
                var toEye = Vector3.Normalize(new Vector3((_width * 0.5f - x - 0.5f) / _scale, (y + 0.5f - _height * 0.5f) / _scale, 1));
                if (Vector3.Dot(normal, toEye) < 0) normal = -normal;
                var uv = a.Uv * pa + b.Uv * pb + c.Uv * pc;
                var color = t.Pass switch
                {
                    Pass.Glass => Glass(t.Material, normal, toEye, t.Opacity),
                    Pass.Blur => Blur(t.Material, uv.X, t.Opacity),
                    _ => new Vector4(Surface(t.Material, normal, toEye, uv), 1),
                };
                var packed = Pack(color);
                for (var s = 0; s < Samples; s++)
                    if ((covered & 1 << s) != 0) _color[index + s] = t.Pass == Pass.Opaque ? packed : Over(packed, _color[index + s]);
            }
        }
    }

    /// <summary>Bir köşe ağırlığının sıfırın altına düştüğü pikselleri satır aralığından çıkarır.</summary>
    static void Narrow(float dx, float dy, float constant, float y, float originX, ref float from, ref float to)
    {
        // Satırın yarım piksel üstü ve altı da hesaba katılır.
        var best = constant + y * dy + Math.Abs(dy) * 0.5f;
        if (Math.Abs(dx) < 1e-9f)
        {
            if (best < 0) to = -1;
            return;
        }
        var edge = Math.Clamp(originX - best / dx, -1e6f, 1e6f);
        if (dx > 0) from = Math.Max(from, edge - 1.5f);
        else to = Math.Min(to, edge + 1.5f);
    }

    // ---- Işık

    static readonly Vector3 KeyDirection = Vector3.Normalize(new(-0.55f, 0.62f, 0.75f)), RimDirection = Vector3.Normalize(new(0.95f, 0.15f, -0.25f));
    static readonly Vector3 Rim = Material.Linear(0x5FE3D3);

    /// <summary>Stüdyo: solda uzun beyaz ışık kutusu, sağ arkada petrol kenar ışığı, tepede yumuşak kutu.</summary>
    static Vector3 StudioLight(Vector3 d, float roughness)
    {
        var sky = Mesh.Smooth(-0.5f, 1, d.Y);
        var light = Vector3.Lerp(new(0.028f, 0.026f, 0.042f), new(0.30f, 0.29f, 0.36f), sky);
        var flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z) + 1e-5f;
        float x = d.X / flat, z = d.Z / flat, spread = 0.02f + roughness * 0.28f;
        var band = Mesh.Smooth(-0.75f - spread, -0.45f, d.Y) * (1 - Mesh.Smooth(0.75f, 0.9f + spread, d.Y));
        var key = Mesh.Smooth(0.955f - spread, 0.965f + spread * 0.12f, x * -0.67f + z * 0.742f);
        var second = Mesh.Smooth(0.985f - spread, 0.99f + spread * 0.03f, x * 0.42f + z * 0.907f);
        var rim = Mesh.Smooth(0.86f - spread, 0.90f + spread * 0.3f, x * 0.96f + z * -0.28f);
        var back = Mesh.Smooth(0.90f - spread, 0.93f + spread * 0.2f, x * -0.95f + z * -0.31f);
        var dim = 1 / (1 + roughness * 2.2f);
        light += new Vector3(3.4f, 3.4f, 3.55f) * (key * band * dim);
        light += new Vector3(0.75f, 0.75f, 0.85f) * (second * band * dim);
        light += Rim * (4.2f * rim * band * dim) + new Vector3(1.1f, 1.05f, 1.35f) * (back * band * dim);
        light += new Vector3(1.6f, 1.6f, 1.75f) * (Mesh.Smooth(0.80f - spread, 0.93f, d.Y) * dim);
        return light;
    }

    // Işık her pikselde yeniden hesaplanmasın diye yönler sekizyüzlü açılımla, pürüz düzeyi başına bir tabloya yazılır.
    const int MapSize = 160, Levels = 9;
    const float MaxRoughness = 0.4f;
    static readonly Vector4[][] StudioMaps = [.. Enumerable.Range(0, Levels).Select(level =>
    {
        var map = new Vector4[MapSize * MapSize];
        for (var i = 0; i < map.Length; i++)
        {
            float x = i % MapSize * 2f / (MapSize - 1) - 1, z = i / MapSize * 2f / (MapSize - 1) - 1;
            var y = 1 - Math.Abs(x) - Math.Abs(z);
            if (y < 0) (x, z) = ((1 - Math.Abs(z)) * MathF.CopySign(1, x), (1 - Math.Abs(x)) * MathF.CopySign(1, z));
            map[i] = new Vector4(StudioLight(Vector3.Normalize(new Vector3(x, y, z)), level * MaxRoughness / (Levels - 1)), 0);
        }
        return map;
    })];

    static Vector3 Studio(Vector3 d, float roughness)
    {
        var map = StudioMaps[Math.Clamp((int)(roughness / MaxRoughness * (Levels - 1) + 0.5f), 0, Levels - 1)];
        var sum = 1 / (Math.Abs(d.X) + Math.Abs(d.Y) + Math.Abs(d.Z));
        float x = d.X * sum, z = d.Z * sum;
        if (d.Y < 0) (x, z) = ((1 - Math.Abs(z)) * MathF.CopySign(1, x), (1 - Math.Abs(x)) * MathF.CopySign(1, z));
        float u = Math.Clamp((x + 1) * 0.5f * (MapSize - 1), 0, MapSize - 1.001f), v = Math.Clamp((z + 1) * 0.5f * (MapSize - 1), 0, MapSize - 1.001f);
        int column = (int)u, i = (int)v * MapSize + column;
        float fu = u - column, fv = v - (int)v;
        var light = Vector4.Lerp(Vector4.Lerp(map[i], map[i + 1], fu), Vector4.Lerp(map[i + MapSize], map[i + MapSize + 1], fu), fv);
        return new Vector3(light.X, light.Y, light.Z);
    }

    static Vector3 Surface(Material material, Vector3 normal, Vector3 toEye, Vector2 uv)
    {
        var (albedo, roughness, metal, emission) = (material.Albedo, material.Roughness, material.Metal, material.Emission);
        if (material.Texture is { } texture)
        {
            var texel = texture.Sample(uv);
            (albedo, roughness, metal) = (texel.Color, texel.Roughness, texel.Metal);
            emission = albedo * (texel.Glow * 5);
            var tangent = Vector3.Normalize(Vector3.Cross(normal, new Vector3(0.001f, 1, 0.001f)));
            normal = Vector3.Normalize(normal + tangent * (texel.SlopeU * 0.9f) - Vector3.Cross(tangent, normal) * (texel.SlopeV * 0.9f));
        }
        var facing = Math.Max(0.02f, Vector3.Dot(normal, toEye));
        var grazing = 1 - facing;
        var fresnel = grazing * grazing * grazing * grazing * grazing * (1 - roughness * 0.7f);
        var f0 = Vector3.Lerp(new Vector3(0.045f), albedo, metal);
        var reflectance = f0 + (Vector3.One - f0) * fresnel;

        var key = Math.Max(0, Vector3.Dot(normal, KeyDirection));
        var rim = Math.Max(0, Vector3.Dot(normal, RimDirection));
        var ambient = Vector3.Lerp(new(0.10f, 0.095f, 0.13f), new(0.34f, 0.34f, 0.40f), normal.Y * 0.5f + 0.5f);
        var diffuse = albedo * (ambient + new Vector3(0.82f, 0.81f, 0.80f) * key + Rim * (0.30f * rim)) * (1 - metal);
        var mirror = 2 * Vector3.Dot(normal, toEye) * normal - toEye;
        return diffuse + Studio(mirror, roughness) * reflectance + emission;
    }

    static Vector4 Glass(Material material, Vector3 normal, Vector3 toEye, float opacity)
    {
        var grazing = 1 - Math.Abs(Vector3.Dot(normal, toEye));
        var shine = Studio(2 * Vector3.Dot(normal, toEye) * normal - toEye, material.Roughness);
        var alpha = Math.Clamp(0.10f + 0.72f * grazing * grazing * grazing + 0.10f * shine.X, 0, 0.9f) * opacity;
        return new Vector4(material.Albedo * (0.55f + 0.5f * grazing) + shine * 0.16f, alpha);
    }

    /// <summary>Kanadın arkasında sönen iz; uv.X turun kaçta kaçında olunduğudur.</summary>
    static Vector4 Blur(Material material, float turn, float opacity) => new(material.Albedo, MathF.Exp(-(turn * 4 % 1) * 2.6f) * opacity);

    /// <summary>Parlak bölgeleri yumuşakça sıkıştırır ve ön çarpımlı BGRA'ya çevirir.</summary>
    static uint Pack(Vector4 c)
    {
        static float Tone(float v) => MathF.Sqrt(Math.Clamp(v * (2.51f * v + 0.03f) / (v * (2.43f * v + 0.59f) + 0.14f), 0, 1));
        var alpha = c.W * 255;
        return (uint)(Tone(c.Z) * alpha + 0.5f) | (uint)(Tone(c.Y) * alpha + 0.5f) << 8 | (uint)(Tone(c.X) * alpha + 0.5f) << 16 | (uint)(alpha + 0.5f) << 24;
    }

    static uint Over(uint top, uint under)
    {
        var keep = 255 - (top >> 24);
        uint Channel(int shift) => Math.Min(255, (top >> shift & 255) + ((under >> shift & 255) * keep + 127) / 255) << shift;
        return Channel(0) | Channel(8) | Channel(16) | Channel(24);
    }

    void Resolve(int top, int bottom)
    {
        for (var i = top * _width; i < bottom * _width; i++)
        {
            uint even = 0x00020002, odd = 0x00020002;
            for (var s = i * Samples; s < i * Samples + Samples; s++)
            {
                even += _color[s] & 0x00FF00FF;
                odd += _color[s] >> 8 & 0x00FF00FF;
            }
            _resolved[i] = (int)(even >> 2 & 0x00FF00FF | (odd >> 2 & 0x00FF00FF) << 8);
        }
    }

    public void CopyTo(WriteableBitmap bitmap)
    {
        using var target = bitmap.Lock();
        for (var y = 0; y < _height; y++) Marshal.Copy(_resolved, y * _width, target.Address + y * target.RowBytes, _width);
    }
}
