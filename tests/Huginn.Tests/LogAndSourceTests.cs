using System.Collections.Concurrent;
using System.Globalization;
using ClosedXML.Excel;
using Huginn.Core.Logging;
using Huginn.Core.Simulation;
using Huginn.Core.Sources;
using Huginn.Core.Telemetry;

namespace Huginn.Tests;

public sealed class LogAndSourceTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("huginn").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Log_can_be_read_back_as_the_same_packets()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            TelemetryParser.TryParse(TelemetryTests.Valid.Replace("405.2", "nan"), out var p, out _);
            p = p! with { TeamNo = "A,\"B\"" };
            string path;
            using (var log = new FlightLog(_dir, DateTime.Now)) { log.Append(p); path = log.FilePath; }
            Assert.Equal(TelemetryParser.ToLine(p), Assert.Single(FlightLog.ReadLines(path)));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Two_flights_in_the_same_second_do_not_overwrite_each_other()
    {
        var now = DateTime.Now;
        using var a = new FlightLog(_dir, now);
        using var b = new FlightLog(_dir, now);
        Assert.NotEqual(a.FilePath, b.FilePath);
    }

    /// <summary>Dolu diski canlandırır: yazma yarıda kesilir, satırın bir kısmı dosyaya iner.</summary>
    sealed class FullDisk(string path, FileMode mode, Func<bool> full) : FileStream(path, mode, FileAccess.Write, FileShare.Read, 0)
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!full()) { base.Write(buffer); return; }
            base.Write(buffer[..(buffer.Length / 2)]);
            throw new IOException("Disk dolu");
        }
    }

    [Fact]
    public void A_write_failure_mid_flight_loses_and_garbles_nothing()
    {
        var full = false;
        var packets = Enumerable.Range(1, 4).Select(i =>
        {
            TelemetryParser.TryParse(TelemetryTests.Line(i), out var p, out _);
            return p!;
        }).ToArray();
        using var log = new FlightLog(_dir, DateTime.Now, (path, mode) => new FullDisk(path, mode, () => full));
        log.Append(packets[0]);
        Assert.Null(log.Failure);

        full = true;
        log.Append(packets[1]);
        log.Append(packets[2]);
        log.Reject("bozuk*satır");
        Assert.Equal("Disk dolu", log.Failure?.Message);
        Assert.Equal(3, log.Waiting);

        full = false;
        log.Append(packets[3]);
        Assert.Null(log.Failure);
        Assert.Equal(0, log.Waiting);
        log.Dispose();
        Assert.Equal(packets.Select(TelemetryParser.ToLine), FlightLog.ReadLines(log.FilePath));
        Assert.EndsWith("\tbozuk*satır", Assert.Single(File.ReadAllLines(log.RejectedPath)));
    }

    [Fact]
    public void Reading_an_unrelated_file_explains_itself()
    {
        var path = Path.Combine(_dir, "liste.csv");
        File.WriteAllText(path, "süt,ekmek\n1,2\n");
        Assert.Throws<InvalidDataException>(() => FlightLog.ReadLines(path));
    }

    [Fact]
    public void Excel_cells_are_numbers_and_failed_sensors_are_empty()
    {
        TelemetryParser.TryParse(TelemetryTests.Valid.Replace("405.2", "nan"), out var p, out _);
        var path = Path.Combine(_dir, "u.xlsx");
        ExcelExporter.Export(path, [p!]);
        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        Assert.Equal("Yükseklik 1 (m)", sheet.Cell(1, 6).GetString());
        Assert.True(sheet.Cell(2, 6).IsEmpty());
        Assert.Equal(398.7, sheet.Cell(2, 7).GetDouble());
        Assert.Equal(new DateTime(2022, 8, 14, 13, 5, 9), sheet.Cell(2, 3).GetDateTime());
    }

    [Fact]
    public async Task Simulation_streams_pauses_and_speeds_up()
    {
        var lines = new ConcurrentQueue<string>();
        using var source = new SimulationSource(new FlightSimulator(DateTime.Now), 0) { Speed = 20 };
        source.LineReceived += lines.Enqueue;
        source.Start();
        await Task.Delay(1500);
        source.Paused = true;
        await Task.Delay(150);
        var count = lines.Count;
        Assert.InRange(count, 10, 40);
        await Task.Delay(400);
        Assert.Equal(count, lines.Count);
    }

    [Fact]
    public async Task Replay_delivers_every_line_then_ends()
    {
        var lines = new ConcurrentQueue<string>();
        var ended = new TaskCompletionSource<string?>();
        using var source = new ReplaySource([TelemetryTests.Line(1), TelemetryTests.Line(2), TelemetryTests.Line(3)]);
        source.LineReceived += lines.Enqueue;
        source.Ended += ended.SetResult;
        source.Start();
        Assert.Null(await ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public async Task Replay_speed_follows_the_clock_rather_than_the_timer()
    {
        var ended = new TaskCompletionSource<string?>();
        // 100 saniyelik kayıt 500× hızda 0,2 saniye sürmeli.
        using var source = new ReplaySource([.. Enumerable.Range(0, 101).Select(i =>
            TelemetryTests.Line(i).Replace("*13*5*9*", $"*13*{i / 60}*{i % 60}*"))]) { Speed = 500 };
        source.Ended += ended.SetResult;
        source.Start();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(1.2));
    }
}
