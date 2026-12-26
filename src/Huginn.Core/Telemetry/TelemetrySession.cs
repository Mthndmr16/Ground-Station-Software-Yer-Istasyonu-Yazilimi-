namespace Huginn.Core.Telemetry;

public enum EventLevel { Info, Warning, Error }
public sealed record MissionEvent(DateTime Time, EventLevel Level, string Text);
/// <summary>Paket ve oturumun ilk paketinden beri geçen saniye.</summary>
public sealed record Sample(double Seconds, TelemetryPacket Packet);
public enum IngestResult { Accepted, Restarted, Duplicate, Corrupt, Empty, Held }

/// <summary>Bir bağlantının ham satırlarını alır; paketleri biriktirir, kayıpları sayar, olayları bildirir.</summary>
public sealed class TelemetrySession
{
    // Bu kadar büyük bir sıçrama kayıp değil, sayacın değişmesi demektir.
    const int MaxCreditableGap = 600;
    const int ConfirmWindow = 5;

    readonly List<Sample> _samples = [];
    // Yeniden başlamadan önceki paketler; grafiklerden çıkar ama dışa aktarılır.
    readonly List<TelemetryPacket> _archive = [];
    readonly HashSet<FlightPhase> _seen = [];
    TelemetryPacket? _pending;
    int _corruptSinceLast;

    public IReadOnlyList<Sample> Samples => _samples;
    public Sample? Last => _samples.Count > 0 ? _samples[^1] : null;
    public IEnumerable<TelemetryPacket> AllPackets => _archive.Concat(_samples.Select(s => s.Packet));
    public bool HasSeen(FlightPhase phase) => _seen.Contains(phase);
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

        if (Last is not { } last) return Accept(packet, IngestResult.Accepted);

        var step = packet.PacketNo - last.Packet.PacketNo;
        if (step is > 0 and <= MaxCreditableGap)
        {
            DropPending(last.Packet.PacketNo);
            // Bozuk gelen paketler zaten sayıldı, bir de kayıp sayılmasın.
            var missing = Math.Max(0, step - 1 - _corruptSinceLast);
            if (missing > 0)
            {
                Lost += missing;
                Raise(EventLevel.Warning, missing == 1 ? $"{packet.PacketNo - 1} numaralı paket kayıp" : $"{missing} paket kayıp");
            }
            return Accept(packet, IngestResult.Accepted);
        }

        // Pakette sağlama toplamı yok: tek bir garip numara bozulma olabilir, ardından gelen paket sürdürürse
        // uydu gerçekten yeniden başlamıştır.
        if (_pending is { } first && packet.PacketNo > first.PacketNo && packet.PacketNo - first.PacketNo <= ConfirmWindow)
        {
            Raise(EventLevel.Warning, $"Paket sayacı {last.Packet.PacketNo} değerinden {first.PacketNo} değerine geçti, uydu yeniden başlamış olabilir");
            _archive.AddRange(_samples.Select(x => x.Packet));
            _samples.Clear();
            _seen.Clear();
            _pending = null;
            Accept(first, IngestResult.Accepted);
            return Accept(packet, IngestResult.Restarted);
        }
        if (step == 0) return IngestResult.Duplicate;
        DropPending(last.Packet.PacketNo);
        _pending = packet;
        return IngestResult.Held;
    }

    /// <summary>Doğrulanmayan paketi bırakır. Biraz geriden gelen paket yalnızca gecikmiştir, uzaktaki bozuktur.</summary>
    void DropPending(int lastNo)
    {
        if (_pending is not { } held) return;
        _pending = null;
        if (lastNo - held.PacketNo is >= 0 and <= ConfirmWindow) return;
        Corrupt++;
        _corruptSinceLast++;
        Raise(EventLevel.Warning, $"Bozuk paket: beklenmeyen paket no {held.PacketNo}");
    }

    IngestResult Accept(TelemetryPacket packet, IngestResult result)
    {
        var previous = Last;
        _corruptSinceLast = 0;
        Received++;
        _samples.Add(new Sample(NextTime(previous, packet), packet));
        if (previous is null || previous.Packet.Status != packet.Status)
        {
            _seen.Add(packet.Phase);
            Raise(EventLevel.Info, $"Aşama: {packet.PhaseText}");
        }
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
