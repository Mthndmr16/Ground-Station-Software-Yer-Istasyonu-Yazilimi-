namespace Huginn.Core.Telemetry;

/// <summary>GPS konumu. Alıcı kilitlenmeden 0,0 gönderir; bu durumda <see cref="HasFix"/> yanlıştır.</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude, double Altitude)
{
    public bool HasFix =>
        Math.Abs(Latitude) <= 90 && Math.Abs(Longitude) <= 180 &&
        !(Math.Abs(Latitude) < 0.001 && Math.Abs(Longitude) < 0.001);
}

/// <summary>
/// Model uydunun gönderdiği 28 alanlık paket. 1 numaralı ölçümler görev yüküne, 2 numaralılar taşıyıcıya aittir.
/// Okunamayan sensör değerleri <see cref="double.NaN"/> olarak tutulur.
/// </summary>
public sealed record TelemetryPacket
{
    public required string TeamNo { get; init; }
    public required int PacketNo { get; init; }
    /// <summary>Uydunun saati ayarlı değilse null.</summary>
    public DateTime? SentAt { get; init; }
    public double Pressure1 { get; init; }
    public double Pressure2 { get; init; }
    public double Altitude1 { get; init; }
    public double Altitude2 { get; init; }
    public double AltitudeDifference { get; init; }
    public double DescentSpeed { get; init; }
    public double Temperature { get; init; }
    public double BatteryVoltage { get; init; }
    public GeoPoint Payload { get; init; }
    public GeoPoint Carrier { get; init; }
    public string Status { get; init; } = "";
    public double Pitch { get; init; }
    public double Roll { get; init; }
    public double Yaw { get; init; }
    public double RotationCount { get; init; }
    public string VideoStatus { get; init; } = "";

    public FlightPhase Phase => FlightPhases.Parse(Status);
    public string PhaseText => Phase == FlightPhase.Unknown ? $"Statü {Status}" : Phase.Name();
}
