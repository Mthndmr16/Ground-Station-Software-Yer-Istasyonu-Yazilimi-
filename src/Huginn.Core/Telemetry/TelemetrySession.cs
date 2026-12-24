namespace Huginn.Core.Telemetry;

public enum EventLevel { Info, Warning, Error }
public sealed record MissionEvent(DateTime Time, EventLevel Level, string Text);
/// <summary>Paket ve oturumun ilk paketinden beri geçen saniye.</summary>
public sealed record Sample(double Seconds, TelemetryPacket Packet);
public enum IngestResult { Accepted, Restarted, Duplicate, Corrupt, Empty }

/// <summary>Bir bağlantının ham satırlarını alır; paketleri biriktirir, kayıpları sayar, olayları bildirir.</summary>
public sealed class TelemetrySession
{
    // Bu kadar büyük bir sıçrama kayıp değil, sayacın değişmesi demektir.
    const int MaxCreditableGap = 600;
    const int ReorderWindow = 5;

    readonly List<Sample> _samples = [];
    int _corruptSinceLast;

    public IReadOnlyList<Sample> Samples => _samples;
    public Sample? Last => _samples.Count > 0 ? _samples[^1] : null;
    public int Received { get; private set; }
    public int Lost { get; private set; }
    public int Corrupt { get; private set; }

    public event Action<MissionEvent>? EventRaised;

    public IngestResult Ingest(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return IngestResult.Empty;

        if (!TelemetryParser.TryParse(line, out var packet, out var error))
        {
            Corrupt++;
            _corruptSinceLast++;
            Raise(EventLevel.Warning, $"Bozuk paket: {error}");
            return IngestResult.Corrupt;
        }

        var result = IngestResult.Accepted;
        if (Last is { } last)
        {
            var step = packet.PacketNo - last.Packet.PacketNo;
            if (step == 0 || (step < 0 && step >= -ReorderWindow && packet.PacketNo > 1)) return IngestResult.Duplicate;
            if (step < 0 || step > MaxCreditableGap)
            {
                Raise(EventLevel.Warning, $"Paket sayacı {last.Packet.PacketNo} değerinden {packet.PacketNo} değerine geçti, uydu yeniden başlamış olabilir");
                _samples.Clear();
                result = IngestResult.Restarted;
            }
            else
            {
                // Bozuk gelen paketler zaten sayıldı, bir de kayıp sayılmasın.
                var missing = Math.Max(0, step - 1 - _corruptSinceLast);
                if (missing > 0)
                {
                    Lost += missing;
                    Raise(EventLevel.Warning, missing == 1 ? $"{packet.PacketNo - 1} numaralı paket kayıp" : $"{missing} paket kayıp");
                }
            }
        }

        var previous = Last;
        _corruptSinceLast = 0;
        Received++;
        _samples.Add(new Sample(NextTime(previous, packet), packet));
        if (previous is null || previous.Packet.Status != packet.Status)
            Raise(EventLevel.Info, $"Aşama: {packet.PhaseText}");
        if (previous is { } p && p.Packet.VideoStatus != packet.VideoStatus)
            Raise(EventLevel.Info, $"Video aktarımı: {packet.VideoStatus}");
        return result;
    }

    public void Raise(EventLevel level, string text) => EventRaised?.Invoke(new MissionEvent(DateTime.Now, level, text));

    static double NextTime(Sample? previous, TelemetryPacket packet)
    {
        if (previous is null) return 0;
        var delta = (packet.SentAt - previous.Packet.SentAt)?.TotalSeconds;
        // Saat yoksa ya da geri giderse yarışmanın 1 Hz gönderim hızı varsayılır.
        return previous.Seconds + (delta is >= 0 and <= 3600 ? delta.Value : 1);
    }
}
