using System.Globalization;
using Huginn.Core.Telemetry;

namespace Huginn.Tests;

public class TelemetryTests
{
    public const string Valid =
        "2022*7*14*8*2022*13*5*9*965.31*966.02*405.2*398.7*6.5*12.9*24.3*7.91*41.258181*36.554787*410.1*41.258185*36.554761*401*YUK_INIS*-3.5*2.25*181*14*Hayir";

    public static string Line(int no, string status = "YUKSELME") => Valid.Replace("*7*14*", $"*{no}*14*").Replace("YUK_INIS", status);

    [Fact]
    public void Parses_every_field_from_its_original_position()
    {
        Assert.True(TelemetryParser.TryParse(Valid + "\r", out var p, out _));
        Assert.Equal("2022", p.TeamNo);
        Assert.Equal(7, p.PacketNo);
        Assert.Equal(new DateTime(2022, 8, 14, 13, 5, 9), p.SentAt);
        Assert.Equal((965.31, 966.02, 405.2, 398.7, 6.5), (p.Pressure1, p.Pressure2, p.Altitude1, p.Altitude2, p.AltitudeDifference));
        Assert.Equal((12.9, 24.3, 7.91), (p.DescentSpeed, p.Temperature, p.BatteryVoltage));
        Assert.Equal(new GeoPoint(41.258181, 36.554787, 410.1), p.Payload);
        Assert.Equal(new GeoPoint(41.258185, 36.554761, 401), p.Carrier);
        Assert.Equal(FlightPhase.PayloadDescent, p.Phase);
        Assert.Equal((-3.5, 2.25, 181.0, 14.0, "Hayir"), (p.Pitch, p.Roll, p.Yaw, p.RotationCount, p.VideoStatus));
    }

    [Fact]
    public void Decimal_points_survive_a_turkish_locale()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.True(TelemetryParser.TryParse(Valid, out var p, out _));
            Assert.Equal(405.2, p.Altitude1);
            Assert.True(TelemetryParser.TryParse(TelemetryParser.ToLine(p), out var again, out _));
            Assert.Equal(p with { Roll = again.Roll }, again);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData("")]
    [InlineData("2022*7*14*8")]
    [InlineData(Valid + "*fazla")]
    public void Rejects_wrong_field_counts(string line) => Assert.False(TelemetryParser.TryParse(line, out _, out _));

    [Fact]
    public void Rejects_garbage_numbers_and_names_the_field()
    {
        Assert.False(TelemetryParser.TryParse(Valid.Replace("405.2", "4#5.2"), out _, out var error));
        Assert.Contains("Yükseklik 1", error);
    }

    [Theory]
    [InlineData("nan")]
    [InlineData("")]
    [InlineData("ovf")]
    public void A_failed_sensor_blanks_one_value_and_keeps_the_packet(string reading)
    {
        Assert.True(TelemetryParser.TryParse(Valid.Replace("405.2", reading), out var p, out _));
        Assert.True(double.IsNaN(p.Altitude1));
        Assert.Equal(398.7, p.Altitude2);
    }

    [Fact]
    public void Unset_clock_and_unknown_status_do_not_reject_the_packet()
    {
        Assert.True(TelemetryParser.TryParse(Valid.Replace("14*8*2022", "0*0*0").Replace("YUK_INIS", "3"), out var p, out _));
        Assert.Null(p.SentAt);
        Assert.Equal("Statü 3", p.PhaseText);
    }

    [Fact]
    public void Zero_zero_is_not_a_fix()
    {
        Assert.False(new GeoPoint(0, 0, 0).HasFix);
        Assert.False(new GeoPoint(double.NaN, 36, 0).HasFix);
        Assert.False(new GeoPoint(141, 36, 0).HasFix);
        Assert.True(new GeoPoint(41, 36, 0).HasFix);
    }

    [Fact]
    public void Counts_lost_corrupt_and_duplicate_packets_separately()
    {
        var s = new TelemetrySession();
        Assert.Equal(IngestResult.Accepted, s.Ingest(Line(1)));
        Assert.Equal(IngestResult.Duplicate, s.Ingest(Line(1)));
        Assert.Equal(IngestResult.Corrupt, s.Ingest("2022*2*bozuk"));
        s.Ingest(Line(3));
        Assert.Equal((2, 0, 1), (s.Received, s.Lost, s.Corrupt));
        s.Ingest(Line(6));
        Assert.Equal((3, 2, 1), (s.Received, s.Lost, s.Corrupt));
        Assert.Equal(IngestResult.Held, s.Ingest(Line(4)));
        Assert.Equal(IngestResult.Accepted, s.Ingest(Line(7)));
        Assert.Equal((4, 2, 1), (s.Received, s.Lost, s.Corrupt));
        Assert.Equal(IngestResult.Empty, s.Ingest("\r"));
    }

    [Theory]
    [InlineData(81, 1, 2)]
    [InlineData(6, 2, 3)]
    [InlineData(10, 5000, 5001)]
    public void A_new_counter_is_accepted_once_the_next_packet_confirms_it(int last, int first, int second)
    {
        var s = new TelemetrySession();
        s.Ingest(Line(last));
        Assert.Equal(IngestResult.Held, s.Ingest(Line(first)));
        Assert.Equal(IngestResult.Restarted, s.Ingest(Line(second)));
        Assert.Equal([first, second], s.Samples.Select(x => x.Packet.PacketNo));
        Assert.Equal([last, first, second], s.AllPackets.Select(x => x.PacketNo));
        Assert.Equal(0, s.Lost);
    }

    [Fact]
    public void One_garbled_packet_number_does_not_wipe_the_flight()
    {
        var s = new TelemetrySession();
        s.Ingest(Line(300));
        s.Ingest(Line(301));
        Assert.Equal(IngestResult.Held, s.Ingest(Line(9302)));
        Assert.Equal(IngestResult.Accepted, s.Ingest(Line(303)));
        Assert.Equal([300, 301, 303], s.Samples.Select(x => x.Packet.PacketNo));
        Assert.Equal((1, 0), (s.Corrupt, s.Lost));
    }

    static TelemetrySession Fly(params int[] numbers)
    {
        var s = new TelemetrySession();
        foreach (var no in numbers) s.Ingest(Line(no));
        return s;
    }

    static int[] Shown(TelemetrySession s) => [.. s.Samples.Select(x => x.Packet.PacketNo)];

    [Fact]
    public void A_believable_but_garbled_jump_neither_counts_losses_nor_wipes_the_flight()
    {
        var s = Fly(58, 59, 259, 61, 62);
        Assert.Equal([58, 59, 61, 62], Shown(s));
        Assert.Equal((4, 0, 1), (s.Received, s.Lost, s.Corrupt));
    }

    [Fact]
    public void A_slightly_garbled_number_does_not_look_like_a_restart()
    {
        var s = Fly(58, 59, 63, 61, 62, 63);
        Assert.Equal([58, 59, 63, 61, 62, 63], Shown(s));
        Assert.Equal(0, s.Lost);
    }

    [Theory]
    [InlineData(new[] { 59, 70, 71 }, 10)]
    [InlineData(new[] { 59, 70, 70, 71 }, 10)]
    [InlineData(new[] { 59, 70, 80, 90, 91 }, 28)]
    [InlineData(new[] { 59, 259, 66, 67 }, 5)]
    public void A_real_outage_is_counted_once_the_next_packet_confirms_it(int[] numbers, int lost)
    {
        var s = Fly(numbers);
        Assert.Equal(numbers.Distinct().Where(n => n != 259), Shown(s));
        Assert.Equal(lost, s.Lost);
    }

    [Fact]
    public void Announces_phase_changes_once()
    {
        var s = new TelemetrySession();
        var events = new List<string>();
        s.EventRaised += e => events.Add(e.Text);
        s.Ingest(Line(1, "BEKLEMEDE"));
        s.Ingest(Line(2));
        s.Ingest(Line(3));
        Assert.Equal(["Aşama: Beklemede", "Aşama: Yükselme"], events);
    }
}
