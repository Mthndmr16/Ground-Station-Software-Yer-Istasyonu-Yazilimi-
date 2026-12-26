using System.Diagnostics;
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
            var clock = Stopwatch.StartNew();
            var wait = 0.0;
            foreach (var line in lines)
            {
                var sentAt = TelemetryParser.TryParse(line, out var packet, out _) ? packet.SentAt : null;
                // Kayıttaki uzun boşluklar en çok 5 saniye bekletir.
                wait += Math.Clamp((sentAt - previous)?.TotalSeconds ?? (previous is null ? 0 : 1), 0, 5);
                previous = sentAt ?? previous;
                while (wait > 0 || Paused)
                {
                    await Task.Delay(20, _stop.Token);
                    // Windows zamanlayıcısı 20 ms yerine 31 ms bekletebilir; geçen süre ölçülür, fazlası sonrakine devreder.
                    var elapsed = clock.Elapsed.TotalSeconds;
                    clock.Restart();
                    if (!Paused) wait -= elapsed * Speed;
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
