using System.Collections.Concurrent;
using Huginn.App.ViewModels;
using Huginn.Core.Logging;
using Huginn.Core.Telemetry;

namespace Huginn.Tests;

public sealed class MissionViewModelTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("huginn").FullName;
    readonly ConcurrentQueue<Action> _ui = new();
    readonly MissionViewModel _mission;

    public MissionViewModelTests() => _mission = new MissionViewModel(_ui.Enqueue, _dir);

    public void Dispose()
    {
        _mission.Dispose();
        Directory.Delete(_dir, true);
    }

    async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Beklenen durum oluşmadı");
            while (_ui.TryDequeue(out var action)) action();
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Simulated_flight_is_shown_and_logged()
    {
        _mission.Speed = 10;
        _mission.ToggleConnection();
        await Until(() => _mission.Received >= 12);
        Assert.Equal("Sinyal var", _mission.LinkText);
        Assert.True(_mission.Steps[1].Active);
        _mission.ToggleConnection();
        Assert.False(_mission.IsConnected);
        Assert.Equal(_mission.Received, FlightLog.ReadLines(Directory.GetFiles(_dir)[0]).Count);

        var shown = _mission.Received;
        await Task.Delay(100);
        while (_ui.TryDequeue(out var late)) late();
        Assert.Equal(shown, _mission.Received);
    }

    [Fact]
    public async Task Pausing_freezes_the_flight_and_a_new_one_starts_running()
    {
        _mission.Speed = 10;
        _mission.ToggleConnection();
        await Until(() => _mission.Received >= 3);
        _mission.TogglePauseCommand.Execute(null);
        Assert.Equal("Duraklatıldı", _mission.LinkText);
        _mission.ToggleConnection();
        _mission.ToggleConnection();
        await Until(() => _mission.Received >= 3);
        Assert.False(_mission.Paused);
    }

    [Fact]
    public void Missing_serial_port_is_explained()
    {
        _mission.SourceIndex = (int)SourceKind.Serial;
        _mission.SelectedPort = null;
        _mission.ToggleConnection();
        Assert.False(_mission.IsConnected);
        Assert.Contains("Seri port bulunamadı", _mission.Notice);

        _mission.SelectedPort = "YOK99";
        _mission.ToggleConnection();
        Assert.False(_mission.IsConnected);
        Assert.Contains("açılamadı", _mission.Notice);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task A_recorded_flight_replays_to_the_end_without_a_second_log()
    {
        var path = Path.Combine(_dir, "kayit.csv");
        File.WriteAllLines(path, [TelemetryTests.Line(1), TelemetryTests.Line(2), TelemetryTests.Line(5)]);
        _mission.SourceIndex = (int)SourceKind.Replay;
        _mission.ToggleConnection();
        Assert.Contains("kayıt dosyası seçin", _mission.Notice);

        _mission.LoadReplay(path);
        _mission.ToggleConnection();
        Assert.False(_mission.SendCommand.CanExecute("!"));
        await Until(() => !_mission.IsConnected);
        Assert.Equal((3, 2), (_mission.Received, _mission.Lost));
        Assert.Single(Directory.GetFiles(_dir));
        Assert.Null(_mission.Notice);
    }

    [Fact]
    public async Task Both_packets_that_confirm_an_outage_reach_the_table()
    {
        var path = Path.Combine(_dir, "kayit.csv");
        File.WriteAllLines(path, new[] { 1, 2, 20, 21 }.Select(no => TelemetryTests.Line(no)));
        _mission.SourceIndex = (int)SourceKind.Replay;
        _mission.LoadReplay(path);
        _mission.ToggleConnection();
        await Until(() => !_mission.IsConnected);
        Assert.Equal([21, 20, 2, 1], _mission.Rows.Select(r => r.PacketNo));
        Assert.Equal(17, _mission.Lost);
    }

    [Fact]
    public void Unreadable_replay_keeps_a_message_instead_of_crashing()
    {
        _mission.LoadReplay(Path.Combine(_dir, "yok.csv"));
        Assert.Contains("Kayıt açılamadı", _mission.Notice);
    }

    [Fact]
    public async Task Commands_are_reported_with_the_original_code()
    {
        _mission.ToggleConnection();
        _mission.SendCommand.Execute(Commands.LockServo.ToString());
        Assert.StartsWith("Servoyu kilitle", _mission.LastCommand);
        Assert.Contains(_mission.Events, e => e.Text.EndsWith("(!)"));
        await Until(() => _mission.HasData);
    }

    [Fact]
    public async Task A_failed_reconnect_keeps_the_previous_flight()
    {
        _mission.Speed = 10;
        _mission.ToggleConnection();
        await Until(() => _mission.Received >= 3);
        _mission.ToggleConnection();
        var shown = _mission.Received;
        _mission.SourceIndex = (int)SourceKind.Serial;
        _mission.SelectedPort = "YOK99";
        _mission.ToggleConnection();
        Assert.Equal(shown, _mission.Received);
        Assert.Equal(shown, _mission.Rows.Count);
    }

    [Fact]
    public async Task Excel_export_always_gets_a_usable_extension_and_never_overwrites_silently()
    {
        _mission.Speed = 10;
        _mission.ToggleConnection();
        await Until(() => _mission.HasData);
        _mission.ToggleConnection();
        await _mission.ExportExcelAsync(Path.Combine(_dir, "ucus.csv"));
        Assert.True(File.Exists(Path.Combine(_dir, "ucus.csv.xlsx")));
        Assert.Null(_mission.Notice);
        await _mission.ExportExcelAsync(Path.Combine(_dir, "ucus.csv"));
        Assert.Contains("zaten var", _mission.Notice);
    }

    [Fact]
    public async Task A_restart_logs_and_lists_both_confirming_packets()
    {
        var path = Path.Combine(_dir, "kayit.csv");
        File.WriteAllLines(path, [TelemetryTests.Line(80), TelemetryTests.Line(1), TelemetryTests.Line(2)]);
        _mission.SourceIndex = (int)SourceKind.Replay;
        _mission.LoadReplay(path);
        _mission.ToggleConnection();
        await Until(() => !_mission.IsConnected);
        Assert.Equal([2, 1], _mission.Rows.Select(p => p.PacketNo));
    }

    [Fact]
    public async Task Logging_recovers_with_every_packet_once_the_disk_is_back()
    {
        // Klasörün yerinde bir dosya durduğu sürece kayıt açılamaz.
        var folder = Path.Combine(_dir, "kayitlar");
        File.WriteAllText(folder, "");
        using var mission = new MissionViewModel(_ui.Enqueue, folder) { Speed = 10 };
        mission.ToggleConnection();
        await Until(() => mission.Received >= 3);
        Assert.Contains("Uçuş kaydedilemiyor", mission.Notice);
        Assert.Single(mission.Events, e => e.Text.Contains("Uçuş kaydedilemiyor"));

        File.Delete(folder);
        var before = mission.Received;
        await Until(() => mission.Received >= before + 2);
        Assert.Null(mission.Notice);
        Assert.Contains(mission.Events, e => e.Text.Contains("yeniden kaydediliyor"));
        mission.ToggleConnection();
        Assert.Equal(mission.Received, FlightLog.ReadLines(Assert.Single(Directory.GetFiles(folder))).Count);
    }

    [Fact]
    public async Task A_flight_that_was_never_saved_says_how_to_rescue_it()
    {
        var folder = Path.Combine(_dir, "kayitlar");
        File.WriteAllText(folder, "");
        using var mission = new MissionViewModel(_ui.Enqueue, folder) { Speed = 10 };
        mission.ToggleConnection();
        await Until(() => mission.Received >= 3);
        mission.DismissNoticeCommand.Execute(null);
        mission.ToggleConnection();
        Assert.Contains($"{mission.Received} satırı kaydedilemedi", mission.Notice);
        Assert.Contains("Excel", mission.Notice);
    }

    [Fact]
    public async Task Corrupt_lines_are_kept_raw_beside_the_flight_log()
    {
        _mission.Speed = 10;
        _mission.ToggleConnection();
        await Until(() => _mission.Received >= 2);
        _mission.CorruptionPercent = 100;
        await Until(() => _mission.Corrupt >= 3);
        _mission.ToggleConnection();

        var raw = File.ReadAllLines(Assert.Single(Directory.GetFiles(_dir, "*-bozuk.txt")));
        Assert.Equal(_mission.Corrupt, raw.Length);
        Assert.All(raw, l => Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3}\t.*\*", l));
        Assert.Equal(_mission.Received, FlightLog.ReadLines(Assert.Single(Directory.GetFiles(_dir, "*.csv"))).Count);
    }

    [Fact]
    public async Task A_link_that_never_delivers_a_packet_raises_one_warning()
    {
        _mission.PacketLossPercent = 100;
        _mission.ToggleConnection();
        _mission.CheckSignal();
        Assert.False(_mission.LinkProblem);
        await Until(() => { _mission.CheckSignal(); return _mission.LinkProblem; });
        _mission.CheckSignal();
        Assert.Contains("hiç paket gelmedi", _mission.LinkText);
        Assert.Single(_mission.Events, e => e.Level == EventLevel.Warning && e.Text.Contains("baud"));

        _mission.PacketLossPercent = 0;
        await Until(() => _mission.HasData);
        Assert.False(_mission.LinkProblem);
        Assert.Equal("Sinyal var", _mission.LinkText);
    }

    [Fact]
    public async Task A_link_with_only_corrupt_lines_is_told_apart_from_silence()
    {
        _mission.CorruptionPercent = 100;
        _mission.ToggleConnection();
        await Until(() => { _mission.CheckSignal(); return _mission.LinkProblem; });
        Assert.Contains("geçerli paket yok", _mission.LinkText);
        Assert.Contains(_mission.Events, e => e.Text.Contains("Veri geliyor ama okunamıyor"));
    }

    [Fact]
    public void Resuming_before_the_first_packet_does_not_claim_a_signal()
    {
        _mission.PacketLossPercent = 100;
        _mission.ToggleConnection();
        _mission.TogglePauseCommand.Execute(null);
        _mission.TogglePauseCommand.Execute(null);
        Assert.Equal("Paket bekleniyor", _mission.LinkText);
    }
}
