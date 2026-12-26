using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Huginn.App.Controls;
using Huginn.App.ViewModels;
using Huginn.Core.Telemetry;

namespace Huginn.App.Views;

public partial class MainWindow : Window
{
    MissionViewModel Mission => (MissionViewModel)DataContext!;

    public MainWindow()
    {
        InitializeComponent();
        SetupCharts();
        SetupTable();
    }

    void SetupCharts()
    {
        Setup(AltitudeChart, "Yükseklik", "m", [new("Görev yükü", Palette.Payload, p => p.Altitude1), new("Taşıyıcı", Palette.Carrier, p => p.Altitude2)], 100, true);
        AltitudeChart.Large = true;
        AltitudeChart.References = [new(400, "Ayrılma 400 m"), new(200, "Askıda kalma 200 m")];
        Setup(PressureChart, "Basınç", "hPa", [new("Yük", Palette.Payload, p => p.Pressure1), new("Taşıyıcı", Palette.Carrier, p => p.Pressure2)], 5, false);
        Setup(DifferenceChart, "İrtifa farkı", "m", [new("", Palette.Ink, p => p.AltitudeDifference)], 20, true);
        Setup(SpeedChart, "İniş hızı", "m/s", [new("", Palette.Payload, p => p.DescentSpeed)], 10, true);
        Setup(TemperatureChart, "Sıcaklık", "°C", [new("", Palette.Payload, p => p.Temperature)], 5, false);
        Setup(BatteryChart, "Pil gerilimi", "V", [new("", Palette.Payload, p => p.BatteryVoltage)], 1, false);
        BatteryChart.Format = "0.00";
        Setup(TurnsChart, "Dönüş sayısı", "tur", [new("", Palette.Payload, p => p.RotationCount)], 10, true);
        TurnsChart.Format = "0";
    }

    static void Setup(TimeChart chart, string title, string unit, ChartSeries[] series, double minimumRange, bool fromZero) =>
        (chart.Title, chart.Unit, chart.Series, chart.MinimumRange, chart.FromZero) = (title, unit, series, minimumRange, fromZero);

    void SetupTable()
    {
        void Add(string header, Func<TelemetryPacket, string> text) => Table.Columns.Add(new DataGridTemplateColumn
        {
            Header = header,
            CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TelemetryPacket>((_, _) =>
            {
                var block = new TextBlock { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new(12, 0) };
                // Satırlar geri dönüştürülür; metin her yeni pakette yeniden hesaplanmalı.
                block.DataContextChanged += (_, _) => block.Text = block.DataContext is TelemetryPacket p ? text(p) : "";
                return block;
            }),
        });
        static string N(double v, string format) => double.IsNaN(v) ? "—" : v.ToString(format);
        static string Geo(double v, GeoPoint p) => p.HasFix ? v.ToString("0.000000") : "—";

        Add("Takım no", p => p.TeamNo);
        Add("Paket no", p => p.PacketNo.ToString());
        Add("Gönderme saati", p => p.SentAt?.ToString("dd.MM.yyyy HH:mm:ss") ?? "—");
        Add("Basınç 1 (hPa)", p => N(p.Pressure1, "0.00"));
        Add("Basınç 2 (hPa)", p => N(p.Pressure2, "0.00"));
        Add("Yükseklik 1 (m)", p => N(p.Altitude1, "0.0"));
        Add("Yükseklik 2 (m)", p => N(p.Altitude2, "0.0"));
        Add("İrtifa farkı (m)", p => N(p.AltitudeDifference, "0.0"));
        Add("İniş hızı (m/s)", p => N(p.DescentSpeed, "0.0"));
        Add("Sıcaklık (°C)", p => N(p.Temperature, "0.0"));
        Add("Pil (V)", p => N(p.BatteryVoltage, "0.00"));
        Add("GPS1 enlem", p => Geo(p.Payload.Latitude, p.Payload));
        Add("GPS1 boylam", p => Geo(p.Payload.Longitude, p.Payload));
        Add("GPS1 irtifa (m)", p => N(p.Payload.Altitude, "0.0"));
        Add("GPS2 enlem", p => Geo(p.Carrier.Latitude, p.Carrier));
        Add("GPS2 boylam", p => Geo(p.Carrier.Longitude, p.Carrier));
        Add("GPS2 irtifa (m)", p => N(p.Carrier.Altitude, "0.0"));
        Add("Uydu statüsü", p => p.PhaseText);
        Add("Pitch (°)", p => N(p.Pitch, "0.0"));
        Add("Roll (°)", p => N(p.Roll, "0.0"));
        Add("Yaw (°)", p => N(p.Yaw, "0.0"));
        Add("Dönüş sayısı", p => N(p.RotationCount, "0.##"));
        Add("Video aktarımı", p => p.VideoStatus == "Hayir" ? "Hayır" : p.VideoStatus);
    }

    void ZoomIn(object? sender, RoutedEventArgs e) => Map.ZoomBy(1);
    void ZoomOut(object? sender, RoutedEventArgs e) => Map.ZoomBy(-1);

    async Task<IStorageFolder?> LogFolder()
    {
        try { Directory.CreateDirectory(Mission.LogDirectory); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return await StorageProvider.TryGetFolderFromPathAsync(Mission.LogDirectory);
    }

    async void OpenReplay(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Uçuş kaydı seç",
            SuggestedStartLocation = await LogFolder(),
            FileTypeFilter = [new FilePickerFileType("Uçuş kaydı") { Patterns = ["*.csv", "*.txt"] }],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path) Mission.LoadReplay(path);
    }

    async void ExportExcel(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Excel'e aktar",
            SuggestedStartLocation = await LogFolder(),
            SuggestedFileName = $"huginn-{DateTime.Now:yyyyMMdd-HHmmss}.xlsx",
            DefaultExtension = "xlsx",
            FileTypeChoices = [new FilePickerFileType("Excel dosyası") { Patterns = ["*.xlsx"] }],
        });
        if (file?.TryGetLocalPath() is { } path) await Mission.ExportExcelAsync(path);
    }

    async void OpenLogs(object? sender, RoutedEventArgs e)
    {
        if (await LogFolder() is { } folder) await Launcher.LaunchFileAsync(folder);
    }
}
