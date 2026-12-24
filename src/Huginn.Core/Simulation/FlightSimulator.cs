using Huginn.Core.Telemetry;

namespace Huginn.Core.Simulation;

/// <summary>Simülasyon sırasında değiştirilebilen koşullar.</summary>
public sealed class SimulationConditions
{
    /// <summary>0–1 arası, paketin hiç ulaşmama olasılığı.</summary>
    public double PacketLoss { get; set; }
    /// <summary>0–1 arası, paketin bozuk ulaşma olasılığı.</summary>
    public double Corruption { get; set; }
    public bool GpsFailure { get; set; }
    public bool PressureFailure { get; set; }
}

/// <summary>
/// Model uydunun uçuşunu canlandırır: roketle yükselme, paraşütle iniş, 400 m'de ayrılma,
/// rotorla aktif iniş, 200 m'de 10 saniye askıda kalma ve yere inme.
/// Zaman yalnızca <see cref="Step"/> ile ilerler; aynı tohum aynı uçuşu verir.
/// </summary>
public sealed class FlightSimulator(DateTime startTime, int seed = 2022)
{
    public const double SeparationAltitude = 400;
    public const double HoverAltitude = 200;
    public const double HoverSeconds = 10;
    public const double LaunchLatitude = 41.258181;
    public const double LaunchLongitude = 36.554787;
    public const string TeamNo = "2022";

    const double Gravity = 9.81, BoostAcceleration = 64, BoostSeconds = 2.1, Drag = 0.0009;
    const double ParachuteSpeed = 13, RotorSpeed = 7, FreeRotorSpeed = 20;
    const double MetersPerDegree = 111_320;

    readonly Random _random = new(seed);
    readonly Body _payload = new(), _carrier = new();
    double _time, _launchAt = double.PositiveInfinity, _phaseStart, _videoAt = double.PositiveInfinity;
    double _pitch, _roll, _yaw, _turns, _battery = 8.35;
    int _packetNo;
    bool _manualLock, _hoverDone;
    bool? _motorCommand;

    sealed class Body
    {
        public double Altitude, Velocity, East, North;

        public void Approach(double targetVelocity, double tau, double dt)
        {
            Velocity += (targetVelocity - Velocity) * Math.Min(1, dt / tau);
            Altitude = Math.Max(0, Altitude + Velocity * dt);
            if (Altitude == 0) Velocity = 0;
        }

        public void Drift(double east, double north, double dt)
        {
            if (Altitude <= 0) return;
            East += east * dt;
            North += north * dt;
        }
    }

    public SimulationConditions Conditions { get; } = new();
    public FlightPhase Phase { get; private set; } = FlightPhase.Ready;
    public bool Attached { get; private set; } = true;
    public bool MotorRunning { get; private set; }
    public double Time => _time;
    public double PayloadAltitude => _payload.Altitude;
    public double CarrierAltitude => _carrier.Altitude;
    public double PayloadVelocity => _payload.Velocity;

    public void Launch(double delaySeconds = 0)
    {
        if (Phase == FlightPhase.Ready && double.IsInfinity(_launchAt)) _launchAt = _time + delaySeconds;
    }

    public void Send(char command)
    {
        switch (command)
        {
            case Commands.LockServo:
                _manualLock = true;
                break;
            case Commands.ReleaseServo:
                _manualLock = false;
                if (Phase == FlightPhase.Descent) Separate();
                break;
            case Commands.MotorOn:
                _motorCommand = true;
                break;
            case Commands.MotorOff:
                _motorCommand = false;
                break;
            case Commands.SendVideo:
                if (double.IsInfinity(_videoAt)) _videoAt = _time + 15;
                break;
        }
    }

    public void Step(double seconds)
    {
        while (seconds > 1e-9)
        {
            var dt = Math.Min(seconds, 0.02);
            seconds -= dt;
            Advance(dt);
        }
    }

    void Advance(double dt)
    {
        _time += dt;
        var inPhase = _time - _phaseStart;
        switch (Phase)
        {
            case FlightPhase.Ready when _time >= _launchAt:
                Enter(FlightPhase.Ascent);
                break;

            case FlightPhase.Ascent:
                var v = _payload.Velocity;
                v += (inPhase < BoostSeconds ? BoostAcceleration : -Gravity - Drag * v * v) * dt;
                _payload.Velocity = v;
                _payload.Altitude += v * dt;
                if (v <= 0) Enter(FlightPhase.Descent);
                break;

            case FlightPhase.Descent:
                _payload.Approach(-ParachuteSpeed, 1.2, dt);
                if (_payload.Altitude <= 0) Enter(FlightPhase.Recovery);
                else if (_payload.Altitude <= SeparationAltitude && !_manualLock) Separate();
                break;

            case FlightPhase.Separation:
                DescendOnRotor(dt);
                if (Phase == FlightPhase.Separation && inPhase >= 3) Enter(FlightPhase.PayloadDescent);
                break;

            case FlightPhase.PayloadDescent:
                DescendOnRotor(dt);
                // Yavaşlama mesafesi hesaba katılır, böylece araç 200 m'de durur.
                if (Phase == FlightPhase.PayloadDescent && !_hoverDone && MotorRunning &&
                    _payload.Altitude <= HoverAltitude - _payload.Velocity * 0.8)
                {
                    _hoverDone = true;
                    if (_payload.Altitude > HoverAltitude / 2) Enter(FlightPhase.Hover);
                }
                break;

            case FlightPhase.Hover:
                _payload.Approach(MotorRunning ? 0 : -FreeRotorSpeed, 0.8, dt);
                if (inPhase >= HoverSeconds || !MotorRunning) Enter(FlightPhase.PayloadDescent);
                break;
        }

        if (Attached)
        {
            (_carrier.Altitude, _carrier.Velocity) = (_payload.Altitude, _payload.Velocity);
        }
        else
        {
            _carrier.Approach(-ParachuteSpeed, 0.8, dt);
        }

        var gust = 0.8 * Math.Sin(_time * 0.21);
        _payload.Drift((Attached ? 3.2 : 1.6) + gust, (Attached ? 1.4 : 2.2) - gust, dt);
        _carrier.Drift(3.2 + gust, 1.4 - gust * 0.5, dt);
        MotorRunning = Phase is FlightPhase.Recovery ? false : _motorCommand ?? !Attached;
        UpdateAttitude(dt);
        _battery = Math.Max(6.4, _battery - dt * (MotorRunning ? 0.0055 : 0.0006));
    }

    void DescendOnRotor(double dt)
    {
        _payload.Approach(MotorRunning ? -RotorSpeed : -FreeRotorSpeed, 0.8, dt);
        if (_payload.Altitude <= 0) Enter(FlightPhase.Recovery);
    }

    void Separate()
    {
        Attached = false;
        MotorRunning = _motorCommand ?? true;
        Enter(FlightPhase.Separation);
    }

    void Enter(FlightPhase phase)
    {
        Phase = phase;
        _phaseStart = _time;
    }

    void UpdateAttitude(double dt)
    {
        var (swing, spin) = Phase switch
        {
            FlightPhase.Ascent => (3.0, 150.0),
            FlightPhase.Descent => (16.0, 35.0),
            FlightPhase.Separation => (24.0, 80.0),
            FlightPhase.PayloadDescent or FlightPhase.Hover => MotorRunning ? (5.0, 12.0) : (12.0, 200.0),
            _ => (0.0, 0.0),
        };
        var landed = Phase == FlightPhase.Recovery;
        var pitch = landed ? 78 : swing * Math.Sin(_time * 1.3) + swing * 0.3 * Math.Sin(_time * 3.1);
        var roll = landed ? 6 : swing * 0.8 * Math.Cos(_time * 1.1) + swing * 0.2 * Math.Sin(_time * 2.7);
        var blend = Math.Min(1, dt * 2.5);
        _pitch += (pitch - _pitch) * blend;
        _roll += (roll - _roll) * blend;
        _yaw = (_yaw + spin * dt) % 360;
        _turns += spin * dt / 360;
    }

    /// <summary>
    /// Sıradaki paketi hazırlar. Paket yolda kaybolduysa null döner; paket no yine de artar.
    /// </summary>
    public string? NextLine()
    {
        _packetNo++;
        var line = TelemetryParser.ToLine(Measure());
        if (_random.NextDouble() < Conditions.PacketLoss) return null;
        if (_random.NextDouble() < Conditions.Corruption) return line[..(line.Length / 4 + _random.Next(line.Length / 2))];
        return line;
    }

    TelemetryPacket Measure()
    {
        double Noise(double amplitude) => (_random.NextDouble() * 2 - 1) * amplitude;

        var flying = Phase is not (FlightPhase.Ready or FlightPhase.Recovery);
        var altitude1 = Math.Max(0, _payload.Altitude + (flying ? Noise(0.6) : 0));
        var altitude2 = Math.Max(0, _carrier.Altitude + (flying ? Noise(0.6) : 0));
        var baro = Conditions.PressureFailure ? double.NaN : 0;

        GeoPoint Fix(Body body, double altitude) => Conditions.GpsFailure
            ? default
            : new GeoPoint(
                LaunchLatitude + body.North / MetersPerDegree + Noise(0.000004),
                LaunchLongitude + body.East / (MetersPerDegree * Math.Cos(LaunchLatitude * Math.PI / 180)) + Noise(0.000004),
                Math.Max(0, altitude + Noise(1.5)));

        return new TelemetryPacket
        {
            TeamNo = TeamNo,
            PacketNo = _packetNo,
            SentAt = startTime.AddSeconds(_time),
            // Arızalanan sensör görev yükündedir; taşıyıcınınki çalışmaya devam eder.
            Pressure1 = PressureAt(altitude1) + Noise(0.05) + baro,
            Pressure2 = PressureAt(altitude2) + Noise(0.05),
            Altitude1 = altitude1 + baro,
            Altitude2 = altitude2,
            AltitudeDifference = Math.Abs(altitude1 - altitude2) + baro,
            DescentSpeed = Math.Max(0, -_payload.Velocity) + baro,
            Temperature = 27 - altitude1 * 0.0065 + Noise(0.1),
            BatteryVoltage = _battery + Noise(0.01),
            Payload = Fix(_payload, altitude1),
            Carrier = Fix(_carrier, altitude2),
            Status = Phase.Code(),
            Pitch = _pitch,
            Roll = _roll,
            Yaw = _yaw,
            RotationCount = Math.Floor(_turns),
            VideoStatus = _time >= _videoAt ? "Evet" : "Hayir",
        };
    }

    /// <summary>Standart atmosferde verilen yükseklikteki basınç (hPa).</summary>
    public static double PressureAt(double altitude) => 1013.25 * Math.Pow(1 - 2.25577e-5 * altitude, 5.25588);
}
