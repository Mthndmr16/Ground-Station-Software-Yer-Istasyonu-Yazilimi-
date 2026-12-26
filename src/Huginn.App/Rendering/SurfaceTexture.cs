using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Huginn.App.Controls;

namespace Huginn.App.Rendering;

/// <summary>Gövde kaplaması: boya, karbon örgü, panel çizgileri ve "HUGINN" yazısı. Açılışta bir kez üretilir.</summary>
sealed class SurfaceTexture
{
    const int Width = 1024, Height = 704;
    public const float Bottom = -10, Top = 5;
    const float Circumference = 22;

    readonly uint[] _color = new uint[Width * Height];
    // Metal, ışıma, yüzey eğimi (u, v)
    readonly uint[] _detail = new uint[Width * Height];

    public SurfaceTexture()
    {
        var lettering = Lettering();
        var relief = new float[Width * Height];
        var white = new Vector3(0.90f, 0.90f, 0.93f);
        var petrol = new Vector3(0.05f, 0.62f, 0.56f);
        var ink = new Vector3(0.10f, 0.09f, 0.15f);

        Parallel.For(0, Height, row =>
        {
            for (var column = 0; column < Width; column++)
            {
                var i = row * Width + column;
                var y = Bottom + (row + 0.5f) / Height * (Top - Bottom);
                // İki beyaz yüz ve iki petrol bant: dönüş her açıdan okunur.
                var half = (float)column / Width * 2 % 1;
                var fromFace = Math.Abs(half - 0.5f) * Circumference / 2;
                Vector3 color;
                float rough, metal = 0, glow = 0, height = 0;

                if (y < -5 || y > 3)
                {
                    // Karbon örgü: 2/2 dimi dokuma
                    var (cu, cv) = (column / 7, row / 7);
                    var over = ((cu + cv) & 3) < 2;
                    var (fu, fv) = (column % 7 / 7f - 0.5f, row % 7 / 7f - 0.5f);
                    color = new Vector3(0.20f, 0.195f, 0.235f) * (over ? 1.18f : 0.78f);
                    rough = 0.34f;
                    height = 0.35f * (over ? 1 - 4 * fu * fu : 1 - 4 * fv * fv);
                }
                else
                {
                    // Bant alta doğru genişler.
                    var edge = 3.55f - 0.16f * (3 - y) - (y < -2.6f ? 0.9f * Mesh.Smooth(-2.6f, -4.2f, y) : 0);
                    var pinstripe = fromFace > edge - 0.34f && fromFace < edge - 0.2f;
                    color = fromFace > edge ? petrol : pinstripe ? petrol : white;
                    rough = fromFace > edge ? 0.26f : 0.32f;
                    if (Math.Abs(y - 2.15f) < 0.035f || Math.Abs(y + 4.15f) < 0.035f || Math.Abs(fromFace - 5.44f) < 0.035f) (height, color) = (-1, color * 0.35f);
                    // Panel vidaları
                    foreach (var sy in (ReadOnlySpan<float>)[2.55f, -4.55f])
                        foreach (var sx in (ReadOnlySpan<float>)[0.6f, 4.9f])
                        {
                            var d = MathF.Sqrt((fromFace - sx) * (fromFace - sx) + (y - sy) * (y - sy));
                            if (d < 0.13f) (color, metal, rough, height) = (new Vector3(0.62f), 1, 0.3f, d < 0.05f ? -0.6f : 0.4f);
                        }
                    var letter = lettering[i];
                    color = Vector3.Lerp(color, ink, letter);
                }

                // Omuzda durum ışıkları
                if (y is > 3.75f and < 4.02f && fromFace < 1.5f) (color, glow, height) = (petrol, 1, 0);
                relief[i] = height;
                _color[i] = Pack(color.X, color.Y, color.Z, rough);
                _detail[i] = Pack(metal, glow, 0.5f, 0.5f);
            }
        });
        Parallel.For(1, Height - 1, row =>
        {
            for (var column = 0; column < Width; column++)
            {
                var i = row * Width + column;
                var du = relief[row * Width + (column + 1) % Width] - relief[row * Width + (column + Width - 1) % Width];
                var dv = relief[i + Width] - relief[i - Width];
                _detail[i] = (_detail[i] & 0xFFFF) | Pack(0, 0, 0.5f + du * 0.2f, 0.5f + dv * 0.2f);
            }
        });
    }

    static uint Pack(float a, float b, float c, float d)
    {
        static uint Byte(float v) => (uint)Math.Clamp(v * 255 + 0.5f, 0, 255);
        return Byte(a) | Byte(b) << 8 | Byte(c) << 16 | Byte(d) << 24;
    }

    /// <summary>Yazıyı uygulamanın yazı tipiyle çizip örtü değerlerine çevirir; iki yüze de basar.</summary>
    static float[] Lettering()
    {
        using var target = new RenderTargetBitmap(new PixelSize(Width, Height));
        using (var g = target.CreateDrawingContext())
        {
            var text = Palette.Text("HUGINN", 76, Brushes.White, FontWeight.SemiBold);
            // Harfler ana hatlarıyla doldurulur; döndürülen yazının kenarı ancak böyle pürüzsüz kalır.
            var letters = text.BuildGeometry(default)!;
            foreach (var u in (ReadOnlySpan<double>)[0.25, 0.75])
            {
                var center = new Point(u * Width, (-1.0 - Bottom) / (Top - Bottom) * Height);
                using (g.PushTransform(Matrix.CreateTranslation(-text.Width / 2, -text.Height / 2) * Matrix.CreateRotation(Math.PI / 2) * Matrix.CreateTranslation(center.X, center.Y)))
                    g.DrawGeometry(Brushes.White, null, letters);
            }
        }
        var pixels = new int[Width * Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { target.CopyPixels(new PixelRect(0, 0, Width, Height), handle.AddrOfPinnedObject(), pixels.Length * 4, Width * 4); }
        finally { handle.Free(); }
        return Array.ConvertAll(pixels, p => ((uint)p >> 24) / 255f);
    }

    public readonly record struct Texel(Vector3 Color, float Roughness, float Metal, float Glow, float SlopeU, float SlopeV);

    public Texel Sample(Vector2 uv)
    {
        var x = uv.X * Width - 0.5f + Width;
        var y = Math.Clamp((uv.Y - Bottom) / (Top - Bottom) * Height - 0.5f, 0, Height - 1.001f);
        int x0 = (int)x, y0 = (int)y;
        float fx = x - x0, fy = y - y0;
        int left = x0 % Width, right = (x0 + 1) % Width, row = y0 * Width;
        var c = Blend(_color, row + left, row + right, fx, fy);
        var d = Blend(_detail, row + left, row + right, fx, fy);
        // Boya renkleri ekrandaki gibi yazılır; aydınlatma doğrusal uzay ister.
        return new(new Vector3(c.X * c.X, c.Y * c.Y, c.Z * c.Z), c.W, d.X, d.Y, d.Z - 0.5f, d.W - 0.5f);
    }

    static Vector4 Blend(uint[] map, int left, int right, float fx, float fy)
    {
        static Vector4 Unpack(uint v) => new Vector4(v & 255, v >> 8 & 255, v >> 16 & 255, v >> 24) * (1 / 255f);
        var low = Vector4.Lerp(Unpack(map[left]), Unpack(map[right]), fx);
        var high = Vector4.Lerp(Unpack(map[left + Width]), Unpack(map[right + Width]), fx);
        return Vector4.Lerp(low, high, fy);
    }
}
