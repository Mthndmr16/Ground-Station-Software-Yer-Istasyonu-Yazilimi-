using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Huginn.Core.Logging;
using Huginn.Core.Simulation;
using Huginn.Core.Sources;
using Huginn.Core.Telemetry;

namespace Huginn.App.ViewModels;

public enum SourceKind { Simulation, Serial, Replay }

/// <summary>Ekranın tüm durumu: seçili kaynak, bağlantı, son paket ve komutlar.</summary>
public sealed partial class MissionViewModel : ObservableObject, IDisposable
{
    const double SignalTimeoutSeconds = 3;
    // Port açılınca yeniden başlayan alıcıya ve ilk pakete zaman tanır.
    const double FirstPacketTimeoutSeconds = 5;
    const int MaxEvents = 1000;

    readonly Action<Action> _post;
    readonly Stopwatch _sincePacket = new();
    ITelemetrySource? _source;
    FlightLog? _log;
    string? _logNotice;
    TelemetrySession _session = new();
    IReadOnlyList<string> _replayLines = [];

    public MissionViewModel() : this(a => Dispatcher.UIThread.Post(a),
        Path.Combine(DocumentsFolder(), "Huginn"))
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => CheckSignal();
        timer.Start();
    }

    public MissionViewModel(Action<Action> post, string logDirectory)
    {
        _post = post;
        LogDirectory = logDirectory;
        RefreshPorts();
    }

    static string DocumentsFolder()
    {
        // Belgeler klasörü tanımlı değilse boş döner; o zaman kayıtlar çalışma klasörüne dağılırdı.
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return documents.Length > 0 ? documents : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public string LogDirectory { get; }
    public string[] SourceNames { get; } = ["Simülasyon", "Seri port", "Kayıt"];
    public double[] Speeds { get; } = [1, 2, 5, 10];
    public int[] BaudRates { get; } = [9600, 19200, 38400, 57600, 115200, 230400];
    public ObservableCollection<string> Ports { get; } = [];
    public ObservableCollection<TelemetryPacket> Rows { get; } = [];
    public ObservableCollection<MissionEvent> Events { get; } = [];
    public PhaseStep[] Steps { get; } =
    [
        new(FlightPhase.Ready), new(FlightPhase.Ascent), new(FlightPhase.Descent), new(FlightPhase.Separation),
        new(FlightPhase.PayloadDescent), new(FlightPhase.Hover), new(FlightPhase.Recovery),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimulation), nameof(IsSerial), nameof(IsReplay), nameof(PrimaryLabel))]
    public partial int SourceIndex { get; set; }

    [ObservableProperty] public partial string? SelectedPort { get; set; }
    [ObservableProperty] public partial int BaudRate { get; set; } = 115200;
    [ObservableProperty] public partial string ReplayName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryLabel), nameof(CanControlTime), nameof(CanChooseSource))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(TogglePauseCommand))]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseLabel))]
    public partial bool Paused { get; set; }
    [ObservableProperty] public partial double Speed { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MissionTime), nameof(PayloadAltitude), nameof(PitchText), nameof(RollText), nameof(YawText),
        nameof(TurnsText), nameof(Received), nameof(Lost), nameof(Corrupt), nameof(VideoText), nameof(PacketText), nameof(Attached), nameof(MotorRunning))]
    [NotifyPropertyChangedFor(nameof(HasData))]
    public partial Sample? Latest { get; set; }

    [ObservableProperty] public partial IReadOnlyList<Sample> Samples { get; set; } = [];
    /// <summary>Grafiklerin ortak imleci; fare bir grafikteyken hepsi aynı anı gösterir.</summary>
    [ObservableProperty] public partial double HoverSeconds { get; set; } = double.NaN;
    [ObservableProperty] public partial string LinkText { get; set; } = "Bağlı değil";
    [ObservableProperty] public partial bool LinkProblem { get; set; }
    [ObservableProperty] public partial string? Notice { get; set; }
    [ObservableProperty] public partial string LastCommand { get; set; } = "Henüz komut gönderilmedi";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LossText))]
    public partial double PacketLossPercent { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CorruptionText))]
    public partial double CorruptionPercent { get; set; }
    [ObservableProperty] public partial bool GpsFailure { get; set; }
    [ObservableProperty] public partial bool PressureFailure { get; set; }

    public SourceKind Kind => (SourceKind)Math.Max(0, SourceIndex);
    public bool IsSimulation => Kind == SourceKind.Simulation;
    public bool IsSerial => Kind == SourceKind.Serial;
    public bool IsReplay => Kind == SourceKind.Replay;
    public bool CanControlTime => IsConnected && _source is IPlaybackControl;
    public bool CanChooseSource => !IsConnected;
    public string PrimaryLabel => (IsConnected, Kind) switch
    {
        (true, SourceKind.Serial) => "Bağlantıyı kes",
        (true, _) => "Bitir",
        (_, SourceKind.Serial) => "Bağlan",
        (_, SourceKind.Replay) => "Kaydı oynat",
        _ => "Uçuşu başlat",
    };
    public string PauseLabel => Paused ? "Sürdür" : "Duraklat";

    public bool HasData => Latest is not null;
    public int Received => _session.Received;
    public int Lost => _session.Lost;
    public int Corrupt => _session.Corrupt;
    public string PacketText => Latest?.Packet.PacketNo.ToString() ?? "0";
    public string MissionTime => TimeSpan.FromSeconds(Latest?.Seconds ?? 0).ToString(@"hh\:mm\:ss");
    public double PayloadAltitude => Latest?.Packet.Altitude1 ?? 0;
    public string PitchText => Angle(Latest?.Packet.Pitch);
    public string RollText => Angle(Latest?.Packet.Roll);
    public string YawText => Angle(Latest?.Packet.Yaw);
    public string TurnsText => Latest is { Packet.RotationCount: var n } && !double.IsNaN(n) ? n.ToString("0.#") : "—";
    public string VideoText => Latest?.Packet.VideoStatus switch
    {
        null => "Video henüz gönderilmedi",
        var v when v.Equals("Evet", StringComparison.OrdinalIgnoreCase) => "Video uyduya ulaştı",
        var v when v.Equals("Hayir", StringComparison.OrdinalIgnoreCase) => "Video henüz uyduda değil",
        var v => $"Video bilgisi: {v}",
    };
    public string LossText => $"%{PacketLossPercent:0}";
    public string CorruptionText => $"%{CorruptionPercent:0}";
    /// <summary>Ayrılma aşamasına hiç girilmediyse taşıyıcı ve görev yükü birliktedir.</summary>
    public bool Attached => !(_session.HasSeen(FlightPhase.Separation) || _session.HasSeen(FlightPhase.PayloadDescent) || _session.HasSeen(FlightPhase.Hover));
    /// <summary>Pakette motor bilgisi yoktur; son komut, yoksa uçuş aşaması esas alınır.</summary>
    public bool MotorRunning => Latest?.Packet.Phase is not (null or FlightPhase.Ready or FlightPhase.Recovery) && (_motorCommand ?? !Attached);
    bool? _motorCommand;

    static string Angle(double? value) => value is { } v && !double.IsNaN(v) ? $"{v:0.0}°" : "—";

    [RelayCommand]
    public void RefreshPorts()
    {
        var selected = SelectedPort;
        Ports.Clear();
        foreach (var port in SerialSource.PortNames()) Ports.Add(port);
        SelectedPort = selected is not null && Ports.Contains(selected) ? selected : Ports.FirstOrDefault();
    }

    [RelayCommand]
    public void ToggleConnection()
    {
        if (IsConnected) Disconnect("Bağlantı kapatıldı");
        else Connect();
    }

    void Connect()
    {
        Notice = null;
        ITelemetrySource source;
        switch (Kind)
        {
            case SourceKind.Serial when string.IsNullOrEmpty(SelectedPort):
                Notice = "Seri port bulunamadı. Alıcıyı takıp portları yenileyin.";
                return;
            case SourceKind.Serial:
                source = new SerialSource(SelectedPort, BaudRate);
                break;
            case SourceKind.Replay when _replayLines.Count == 0:
                Notice = "Önce bir kayıt dosyası seçin.";
                return;
            case SourceKind.Replay:
                source = new ReplaySource(_replayLines) { Speed = Speed };
                break;
            default:
                var simulator = new FlightSimulator(DateTime.Now, Random.Shared.Next());
                _conditions = simulator.Conditions;
                ApplyConditions();
                source = new SimulationSource(simulator, launchDelay: 5) { Speed = Speed };
                break;
        }

        source.LineReceived += line => _post(() => { if (_source == source) Receive(line); });
        source.Ended += error => _post(() => { if (_source == source) Disconnect(error ?? "Kayıt bitti", error is not null); });
        _source = source;
        try
        {
            source.Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _source = null;
            source.Dispose();
            Notice = $"{SelectedPort} açılamadı. Port başka bir programda açık olabilir. ({e.Message})";
            _session.Raise(EventLevel.Error, Notice);
            return;
        }

        // Önceki uçuş ancak yenisi gerçekten başlayınca silinir. Gelen satırlar arayüz sırasına girdiği için kaybolmaz.
        ResetData();
        // Tekrar oynatılan uçuş zaten kayıtlıdır.
        if (Kind != SourceKind.Replay) OpenLog();
        Paused = false;
        IsConnected = true;
        LinkText = "Paket bekleniyor";
        LinkProblem = false;
        _sincePacket.Restart();
        _session.Raise(EventLevel.Info, Kind switch
        {
            SourceKind.Serial => $"{SelectedPort} portuna {BaudRate} baud ile bağlanıldı",
            SourceKind.Replay => $"{ReplayName} oynatılıyor",
            _ => "Simüle uçuş başladı, fırlatmaya 5 saniye",
        });
    }

    void Disconnect(string reason, bool failed = false)
    {
        var source = _source;
        _source = null;
        source?.Dispose();
        var unsaved = CloseLog();
        IsConnected = false;
        Paused = false;
        LinkText = failed ? "Bağlantı koptu" : "Bağlı değil";
        LinkProblem = failed;
        if (failed) Notice = unsaved is null ? reason : $"{reason} {unsaved}";
        _session.Raise(failed ? EventLevel.Error : EventLevel.Info, reason);
    }

    void ResetData()
    {
        _session = new TelemetrySession();
        _session.EventRaised += e =>
        {
            Events.Insert(0, e);
            if (Events.Count > MaxEvents) Events.RemoveAt(MaxEvents);
        };
        _motorCommand = null;
        LastCommand = "Henüz komut gönderilmedi";
        Rows.Clear();
        Events.Clear();
        Samples = [];
        Latest = null;
        UpdatePhase(null);
    }

    void Receive(string line)
    {
        var shown = _session.Samples.Count;
        var result = _session.Ingest(line);
        OnPropertyChanged(nameof(Corrupt));
        if (result is IngestResult.Corrupt or IngestResult.Held)
        {
            _log?.Reject(line);
            ReportLog();
        }
        if (result is not (IngestResult.Accepted or IngestResult.Restarted)) return;

        if (result == IngestResult.Restarted)
        {
            Rows.Clear();
            shown = 0;
        }
        _sincePacket.Restart();
        LinkText = "Sinyal var";
        LinkProblem = false;
        // Bekletilen paket, onu doğrulayanla birlikte gelir.
        foreach (var added in _session.Samples.Skip(shown))
        {
            Rows.Insert(0, added.Packet);
            _log?.Append(added.Packet);
            ReportLog();
        }
        var sample = _session.Last!;
        // Yeni dizi, grafiklerin değişikliği görmesini sağlar.
        Samples = _session.Samples.ToArray();
        Latest = sample;
        UpdatePhase(sample.Packet.Phase);
    }

    void UpdatePhase(FlightPhase? phase)
    {
        var active = Array.FindIndex(Steps, s => s.Phase == phase);
        for (var i = 0; i < Steps.Length; i++)
        {
            Steps[i].Active = i == active;
            // Askıda kalma, inişin ortasında olur; sonra yeniden inişe dönülür.
            Steps[i].Done = i != active && _session.HasSeen(Steps[i].Phase);
        }
    }

    public void CheckSignal()
    {
        if (!IsConnected || Paused) return;
        var silence = _sincePacket.Elapsed.TotalSeconds;
        if (silence < (HasData ? SignalTimeoutSeconds : FirstPacketTimeoutSeconds)) return;
        if (!LinkProblem) _session.Raise(EventLevel.Warning, (HasData, Corrupt) switch
        {
            (true, _) => "Uydudan sinyal alınamıyor",
            (_, > 0) => "Veri geliyor ama okunamıyor. Baud hızının gönderici ile aynı olduğunu kontrol edin",
            _ => "Hiç paket gelmedi. Uydunun açık, port ve baud hızının doğru olduğunu kontrol edin",
        });
        LinkProblem = true;
        LinkText = (HasData, Corrupt) switch
        {
            (true, _) => $"{silence:0} saniyedir sinyal yok",
            (_, > 0) => $"{silence:0} saniyedir geçerli paket yok",
            _ => $"{silence:0} saniyedir hiç paket gelmedi",
        };
    }

    // ---- Zaman denetimi

    [RelayCommand(CanExecute = nameof(CanControlTime))]
    void TogglePause() => Paused = !Paused;

    partial void OnPausedChanged(bool value)
    {
        if (_source is IPlaybackControl control) control.Paused = value;
        if (!IsConnected) return;
        _sincePacket.Restart();
        LinkText = value ? "Duraklatıldı" : HasData ? "Sinyal var" : "Paket bekleniyor";
    }

    partial void OnSpeedChanged(double value)
    {
        if (_source is IPlaybackControl control) control.Speed = value;
    }

    // ---- Komutlar

    bool CanSend() => IsConnected && Kind != SourceKind.Replay;

    [RelayCommand(CanExecute = nameof(CanSend))]
    void Send(string command)
    {
        var code = command[0];
        try
        {
            _source!.Send(code);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
        {
            Notice = $"Komut gönderilemedi: {e.Message}";
            _session.Raise(EventLevel.Error, Notice);
            return;
        }
        if (code is Commands.MotorOn or Commands.MotorOff) _motorCommand = code == Commands.MotorOn;
        LastCommand = $"{Commands.Name(code)} komutu {DateTime.Now:HH:mm:ss} saatinde gönderildi";
        _session.Raise(EventLevel.Info, $"Komut gönderildi: {Commands.Name(code)} ({code})");
        OnPropertyChanged(nameof(MotorRunning));
    }

    // ---- Simülasyon koşulları

    SimulationConditions? _conditions;

    void ApplyConditions()
    {
        if (_conditions is null) return;
        _conditions.PacketLoss = PacketLossPercent / 100;
        _conditions.Corruption = CorruptionPercent / 100;
        _conditions.GpsFailure = GpsFailure;
        _conditions.PressureFailure = PressureFailure;
    }

    partial void OnPacketLossPercentChanged(double value) => ApplyConditions();
    partial void OnCorruptionPercentChanged(double value) => ApplyConditions();
    partial void OnGpsFailureChanged(bool value) => ApplyConditions();
    partial void OnPressureFailureChanged(bool value) => ApplyConditions();

    // ---- Dosyalar

    void OpenLog()
    {
        _logNotice = null;
        _log = new FlightLog(LogDirectory, DateTime.Now);
        ReportLog();
    }

    /// <summary>Kaydın bozulduğunu ve düzeldiğini birer kez bildirir; yeniden denemeyi kayıt kendisi yapar.</summary>
    void ReportLog()
    {
        if (_log is null || _log.Failure is null == _logNotice is null) return;
        if (_log.Failure is { } failure)
        {
            Notice = _logNotice = $"Uçuş kaydedilemiyor, yeniden denenecek: {failure.Message}";
            _session.Raise(EventLevel.Error, _logNotice);
            return;
        }
        if (Notice == _logNotice) Notice = null;
        _logNotice = null;
        _session.Raise(EventLevel.Info, "Uçuş yeniden kaydediliyor, bekleyen satırlar da yazıldı");
    }

    /// <returns>Diske hiç yazılamayan satır kaldıysa açıklaması.</returns>
    string? CloseLog()
    {
        if (_log is not { } log) return null;
        log.Dispose();
        ReportLog();
        _log = null;
        if (log.Waiting == 0) return null;
        Notice = $"Uçuşun {log.Waiting} satırı kaydedilemedi. Yeni uçuş başlatmadan önce Excel'e aktararak paketleri kurtarabilirsiniz.";
        _session.Raise(EventLevel.Error, Notice);
        return Notice;
    }

    public void LoadReplay(string path)
    {
        try
        {
            _replayLines = FlightLog.ReadLines(path);
            ReplayName = Path.GetFileName(path);
            Notice = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Notice = $"Kayıt açılamadı: {e.Message}";
        }
    }

    public async Task ExportExcelAsync(string path)
    {
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            // Kaydetme penceresi yalnızca seçilen ad için üzerine yazma onayı alır.
            path += ".xlsx";
            if (File.Exists(path))
            {
                Notice = $"{Path.GetFileName(path)} zaten var. Başka bir ad seçin.";
                return;
            }
        }
        var session = _session;
        var packets = session.AllPackets.ToArray();
        try
        {
            await Task.Run(() => ExcelExporter.Export(path, packets));
            session.Raise(EventLevel.Info, $"Excel dosyası kaydedildi: {path}");
            Notice = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Notice = $"Excel dosyası kaydedilemedi. Dosya Excel'de açık olabilir. ({e.Message})";
        }
    }

    [RelayCommand]
    void DismissNotice() => Notice = null;

    public void Dispose()
    {
        if (IsConnected) Disconnect("Uygulama kapatıldı");
    }
}
