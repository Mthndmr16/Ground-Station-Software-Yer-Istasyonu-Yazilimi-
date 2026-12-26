using System.Diagnostics;
using Huginn.Core.Simulation;

namespace Huginn.Core.Sources;

public sealed class SimulationSource(FlightSimulator simulator, double launchDelay) : ITelemetrySource, IPlaybackControl
{
    readonly Lock _gate = new();
    readonly Stopwatch _clock = new();
    Timer? _timer;
    double _nextPacket = 1;

    public event Action<string>? LineReceived;
    public event Action<string?>? Ended { add { } remove { } }

    public bool Paused { get; set; }
    public double Speed { get; set; } = 1;

    public void Start()
    {
        simulator.Launch(launchDelay);
        _clock.Start();
        _timer = new Timer(_ => Tick(), null, 50, 50);
    }

    void Tick()
    {
        // Önceki adım sürüyorsa atla, biriken süre sonrakine kalır.
        if (!_gate.TryEnter()) return;
        try
        {
            if (_timer is null) return;
            var elapsed = Math.Min(_clock.Elapsed.TotalSeconds, 0.5);
            _clock.Restart();
            if (Paused) return;

            var remaining = elapsed * Speed;
            while (remaining > 0)
            {
                var step = Math.Min(remaining, Math.Max(0.001, _nextPacket - simulator.Time));
                simulator.Step(step);
                remaining -= step;
                if (simulator.Time + 1e-6 < _nextPacket) continue;
                _nextPacket += 1;
                if (simulator.NextLine() is { } line) LineReceived?.Invoke(line);
            }
        }
        finally { _gate.Exit(); }
    }

    public void Send(char command)
    {
        lock (_gate) simulator.Send(command);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
