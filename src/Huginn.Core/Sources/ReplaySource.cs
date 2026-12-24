using Huginn.Core.Telemetry;

namespace Huginn.Core.Sources;

/// <summary>Kaydedilmiş bir uçuşu, paketlerin kendi saatine göre yeniden oynatır.</summary>
public sealed class ReplaySource(IReadOnlyList<string> lines) : ITelemetrySource, IPlaybackControl
{
    readonly CancellationTokenSource _stop = new();

    public event Action<string>? LineReceived;
    public event Action<string?>? Ended;

    public bool Paused { get; set; }
    public double Speed { get; set; } = 1;

    public void Start() => Task.Run(PlayAsync);

    async Task PlayAsync()
    {
        try
        {
            DateTime? previous = null;
            foreach (var line in lines)
            {
                var clock = TelemetryParser.TryParse(line, out var packet, out _) ? packet.SentAt : null;
                // Kayıttaki uzun boşluklar en çok 5 saniye bekletir.
                var wait = Math.Clamp((clock - previous)?.TotalSeconds ?? (previous is null ? 0 : 1), 0, 5);
                previous = clock ?? previous;
                while (wait > 0 || Paused)
                {
                    await Task.Delay(20, _stop.Token);
                    if (!Paused) wait -= 0.02 * Speed;
                }
                _stop.Token.ThrowIfCancellationRequested();
                LineReceived?.Invoke(line);
            }
            Ended?.Invoke(null);
        }
        catch (OperationCanceledException) { }
    }

    public void Send(char command) => throw new InvalidOperationException("Kayıt oynatılırken komut gönderilemez.");

    public void Dispose() => _stop.Cancel();
}
