using Huginn.Core.Simulation;
using Huginn.Core.Telemetry;

namespace Huginn.Tests;

public class SimulatorTests
{
    static FlightSimulator Create() => new(new DateTime(2022, 8, 30, 10, 0, 0));

    static List<TelemetryPacket> Fly(FlightSimulator sim, Action<FlightSimulator>? each = null, int seconds = 240)
    {
        var packets = new List<TelemetryPacket>();
        sim.Launch(3);
        for (var i = 0; i < seconds; i++)
        {
            sim.Step(1);
            each?.Invoke(sim);
            if (sim.NextLine() is { } line && TelemetryParser.TryParse(line, out var p, out _)) packets.Add(p);
        }
        return packets;
    }

    [Fact]
    public void Full_flight_visits_every_phase_in_order()
    {
        var packets = Fly(Create());
        var phases = new List<FlightPhase>();
        foreach (var p in packets) if (phases.Count == 0 || phases[^1] != p.Phase) phases.Add(p.Phase);
        Assert.Equal(
            [FlightPhase.Ready, FlightPhase.Ascent, FlightPhase.Descent, FlightPhase.Separation,
             FlightPhase.PayloadDescent, FlightPhase.Hover, FlightPhase.PayloadDescent, FlightPhase.Recovery], phases);
        Assert.InRange(packets.Max(p => p.Altitude1), 650, 800);
        Assert.Equal(0, packets[^1].Altitude1);
        Assert.Equal(0, packets[^1].Altitude2);
    }

    [Fact]
    public void Separates_at_400_and_hovers_at_200_for_10_seconds()
    {
        var packets = Fly(Create());
        Assert.InRange(packets.First(p => p.Phase == FlightPhase.Separation).Altitude1, 385, 402);
        var hover = packets.Where(p => p.Phase == FlightPhase.Hover).ToList();
        Assert.InRange(hover.Count, 9, 11);
        Assert.All(hover.Skip(3), p => Assert.InRange(p.Altitude1, 197, 203));
        Assert.All(packets.Where(p => p.Phase == FlightPhase.PayloadDescent).Skip(5).Take(10), p => Assert.InRange(p.DescentSpeed, 6, 8));
    }

    [Fact]
    public void Locked_servo_prevents_separation_until_released()
    {
        var sim = Create();
        sim.Send(Commands.LockServo);
        Fly(sim, s => { if (s.Phase == FlightPhase.Descent && s.PayloadAltitude < 250) s.Send(Commands.ReleaseServo); });
        Assert.False(sim.Attached);

        var locked = Create();
        locked.Send(Commands.LockServo);
        var packets = Fly(locked);
        Assert.True(locked.Attached);
        Assert.Equal(FlightPhase.Recovery, locked.Phase);
        Assert.DoesNotContain(packets, p => p.Phase == FlightPhase.Separation);
    }

    [Fact]
    public void Releasing_the_servo_early_separates_early()
    {
        var packets = Fly(Create(), s => { if (s.Phase == FlightPhase.Descent && s.PayloadAltitude < 600) s.Send(Commands.ReleaseServo); });
        Assert.InRange(packets.First(p => p.Phase == FlightPhase.Separation).Altitude1, 550, 610);
    }

    [Fact]
    public void Stopping_the_motor_makes_the_payload_fall_faster()
    {
        var sim = Create();
        sim.Send(Commands.MotorOff);
        var packets = Fly(sim);
        Assert.True(packets.Max(p => p.Phase == FlightPhase.PayloadDescent ? p.DescentSpeed : 0) > 18);
        Assert.DoesNotContain(packets, p => p.Phase == FlightPhase.Hover);
    }

    [Fact]
    public void Faults_reach_the_ground_station_as_they_would_from_hardware()
    {
        var sim = Create();
        sim.Conditions.GpsFailure = sim.Conditions.PressureFailure = true;
        var p = Fly(sim, seconds: 20)[^1];
        Assert.False(p.Payload.HasFix);
        Assert.True(double.IsNaN(p.Altitude1));
        Assert.False(double.IsNaN(p.Altitude2));

        var lossy = Create();
        lossy.Conditions.PacketLoss = 0.3;
        lossy.Conditions.Corruption = 0.1;
        var session = new TelemetrySession();
        for (var i = 0; i < 400; i++) { lossy.Step(1); if (lossy.NextLine() is { } l) session.Ingest(l); }
        Assert.InRange(session.Lost, 80, 160);
        Assert.InRange(session.Corrupt, 10, 50);
    }

    [Fact]
    public void Video_is_reported_after_the_command()
    {
        var sim = Create();
        var packets = Fly(sim, s => { if (s.Time > 30) s.Send(Commands.SendVideo); }, 60);
        Assert.Equal("Hayir", packets[40].VideoStatus);
        Assert.Equal("Evet", packets[^1].VideoStatus);
    }
}
