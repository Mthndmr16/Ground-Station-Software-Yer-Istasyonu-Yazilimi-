using System.Text;
using Huginn.Core.Telemetry;

namespace Huginn.Core.Logging;

/// <summary>Uçuşu paket paket CSV'ye yazar. Her satır hemen diske iner, çökme halinde veri kaybolmaz.</summary>
public sealed class FlightLog : IDisposable
{
    readonly StreamWriter _writer;

    public string FilePath { get; }

    public FlightLog(string directory, DateTime startedAt)
    {
        Directory.CreateDirectory(directory);
        var name = $"ucus-{startedAt:yyyyMMdd-HHmmss}";
        FilePath = Path.Combine(directory, name + ".csv");
        for (var i = 2; File.Exists(FilePath); i++) FilePath = Path.Combine(directory, $"{name}-{i}.csv");
        _writer = new StreamWriter(new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true)) { AutoFlush = true };
        _writer.WriteLine(string.Join(',', TelemetryParser.FieldNames));
    }

    public void Append(TelemetryPacket packet) =>
        _writer.WriteLine(string.Join(',', TelemetryParser.ToFields(packet).Select(Quote)));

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

    public void Dispose() => _writer.Dispose();
}
