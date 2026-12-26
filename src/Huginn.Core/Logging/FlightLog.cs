using System.Globalization;
using System.Text;
using Huginn.Core.Telemetry;

namespace Huginn.Core.Logging;

/// <summary>
/// Uçuşu paket paket CSV'ye, okunamayan satırları ham haliyle yanındaki metin dosyasına yazar.
/// Her satır hemen dosyaya iner, çökme halinde veri kaybolmaz. Yazma hatası istisna fırlatmaz:
/// <see cref="Failure"/> dolar, yazılamayan satırlar bekletilir ve sonraki her satırda yeniden denenir.
/// </summary>
public sealed class FlightLog : IDisposable
{
    readonly RetryingFile _flight;
    readonly RetryingFile _rejected;

    public string FilePath => _flight.FilePath;
    /// <summary>Bozuk satırların dosyası; ilk bozuk satırla oluşur.</summary>
    public string RejectedPath => _rejected.FilePath;
    /// <summary>Son yazma denemesinin hatası, başarılıysa null.</summary>
    public Exception? Failure { get; private set; }
    /// <summary>Henüz dosyaya yazılamamış satır sayısı.</summary>
    public int Waiting => _flight.Waiting + _rejected.Waiting;

    /// <param name="open">Dosyayı açan işlev; verilmezse diskteki dosya açılır.</param>
    public FlightLog(string directory, DateTime startedAt, Func<string, FileMode, FileStream>? open = null)
    {
        // Arabellek yok: yazma hatası, kapatırken değil ait olduğu satırda ortaya çıkar.
        open ??= (path, mode) => new FileStream(path, mode, FileAccess.Write, FileShare.Read, 0);
        var name = Path.Combine(directory, $"ucus-{startedAt:yyyyMMdd-HHmmss}");
        _flight = new RetryingFile(name, ".csv", string.Join(',', TelemetryParser.FieldNames), open);
        _rejected = new RetryingFile(name, "-bozuk.txt", null, open);
        Flush();
    }

    public void Append(TelemetryPacket packet)
    {
        _flight.Add(string.Join(',', TelemetryParser.ToFields(packet).Select(Quote)));
        Flush();
    }

    /// <summary>Uçuşa alınmayan satırı, geliş saatiyle ve değiştirmeden saklar.</summary>
    public void Reject(string line)
    {
        _rejected.Add($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}\t{line.TrimEnd('\r', '\n')}");
        Flush();
    }

    void Flush()
    {
        try
        {
            _flight.Flush();
            if (_rejected.Waiting > 0) _rejected.Flush();
            Failure = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Failure = e;
        }
    }

    /// <summary>CSV'yi ya da `*` ayraçlı ham kaydı okuyup telemetri satırlarına çevirir.</summary>
    /// <exception cref="InvalidDataException">Dosyada hiç geçerli paket yoksa.</exception>
    public static IReadOnlyList<string> ReadLines(string path)
    {
        var lines = File.ReadLines(path)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Contains(TelemetryParser.Separator) ? l : string.Join(TelemetryParser.Separator, SplitCsv(l)))
            .ToList();
        if (lines.Count > 0 && lines[0].StartsWith(TelemetryParser.FieldNames[0], StringComparison.Ordinal)) lines.RemoveAt(0);
        if (!lines.Any(l => TelemetryParser.TryParse(l, out _, out _)))
            throw new InvalidDataException("Bu dosyada okunabilir telemetri paketi yok.");
        return lines;
    }

    static string Quote(string field) =>
        field.AsSpan().IndexOfAny(",\"\n") < 0 ? field : $"\"{field.Replace("\"", "\"\"")}\"";

    static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted && c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
            else if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        fields.Add(current.ToString());
        return fields;
    }

    /// <summary>Bekleyen satırları son kez dener ve dosyaları kapatır.</summary>
    public void Dispose()
    {
        if (Waiting > 0) Flush();
        _flight.Close();
        _rejected.Close();
    }
}
