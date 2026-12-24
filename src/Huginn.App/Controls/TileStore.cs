using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Huginn.App.Controls;

/// <summary>OpenStreetMap karolarını indirir, diskte saklar ve koyu temaya çevirir. İnternet yoksa sessizce boş kalır.</summary>
sealed class TileStore
{
    static readonly HttpClient Http = CreateClient();
    static readonly TimeSpan CacheAge = TimeSpan.FromDays(30), RetryAfter = TimeSpan.FromSeconds(30);

    readonly string _directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Huginn", "harita");
    readonly ConcurrentDictionary<(int Z, int X, int Y), Bitmap> _tiles = new();
    readonly ConcurrentDictionary<(int Z, int X, int Y), DateTime> _requested = new();
    readonly SemaphoreSlim _slots = new(2);

    public event Action? TileReady;

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HuginnGroundStation/2.0");
        return client;
    }

    public Bitmap? Peek(int z, int x, int y) => _tiles.GetValueOrDefault((z, x, y));

    public Bitmap? Get(int z, int x, int y)
    {
        var key = (z, x, y);
        if (_tiles.TryGetValue(key, out var tile)) return tile;
        var now = DateTime.UtcNow;
        if (_requested.TryGetValue(key, out var asked) && now - asked < RetryAfter) return null;
        _requested[key] = now;
        _ = Task.Run(() => LoadAsync(key));
        return null;
    }

    async Task LoadAsync((int Z, int X, int Y) key)
    {
        await _slots.WaitAsync();
        try
        {
            var file = Path.Combine(_directory, $"{key.Z}-{key.X}-{key.Y}.png");
            byte[] data;
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < CacheAge) data = await File.ReadAllBytesAsync(file);
            else
            {
                data = await Http.GetByteArrayAsync($"https://tile.openstreetmap.org/{key.Z}/{key.X}/{key.Y}.png");
                Directory.CreateDirectory(_directory);
                await File.WriteAllBytesAsync(file, data);
            }
            if (Darken(data) is not { } bitmap) { File.Delete(file); return; }
            if (_tiles.Count > 600) _tiles.Clear();
            _tiles[key] = bitmap;
            TileReady?.Invoke();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            // Çevrimdışı çalışma beklenen bir durumdur; iz ve konumlar haritasız da çizilir.
        }
        finally { _slots.Release(); }
    }

    static Bitmap? Darken(byte[] data)
    {
        using var source = SKBitmap.Decode(data);
        if (source is null) return null;
        using var surface = SKSurface.Create(new SKImageInfo(source.Width, source.Height));
        // Parlaklığı ters çevirip panelin mor-lacivert tonuna çeker.
        const float r = -0.2126f * 0.62f, g = -0.7152f * 0.62f, b = -0.0722f * 0.62f;
        using var filter = SKColorFilter.CreateColorMatrix(
        [
            r, g, b, 0, 0.700f,
            r, g, b, 0, 0.695f,
            r, g, b, 0, 0.755f,
            0, 0, 0, 1, 0,
        ]);
        using var paint = new SKPaint { ColorFilter = filter };
        surface.Canvas.DrawBitmap(source, 0, 0, paint);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(png.ToArray());
        return new Bitmap(stream);
    }
}
