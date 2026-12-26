using ClosedXML.Excel;
using Huginn.Core.Telemetry;

namespace Huginn.Core.Logging;

public static class ExcelExporter
{
    static readonly (string Header, Func<TelemetryPacket, object?> Value)[] Columns =
    [
        ("Takım no", p => p.TeamNo), ("Paket no", p => p.PacketNo), ("Gönderme saati", p => p.SentAt),
        ("Basınç 1 (hPa)", p => p.Pressure1), ("Basınç 2 (hPa)", p => p.Pressure2),
        ("Yükseklik 1 (m)", p => p.Altitude1), ("Yükseklik 2 (m)", p => p.Altitude2),
        ("İrtifa farkı (m)", p => p.AltitudeDifference), ("İniş hızı (m/s)", p => p.DescentSpeed),
        ("Sıcaklık (°C)", p => p.Temperature), ("Pil gerilimi (V)", p => p.BatteryVoltage),
        ("GPS1 enlem", p => p.Payload.Latitude), ("GPS1 boylam", p => p.Payload.Longitude), ("GPS1 irtifa (m)", p => p.Payload.Altitude),
        ("GPS2 enlem", p => p.Carrier.Latitude), ("GPS2 boylam", p => p.Carrier.Longitude), ("GPS2 irtifa (m)", p => p.Carrier.Altitude),
        ("Uydu statüsü", p => p.PhaseText), ("Pitch (°)", p => p.Pitch), ("Roll (°)", p => p.Roll), ("Yaw (°)", p => p.Yaw),
        ("Dönüş sayısı", p => p.RotationCount), ("Video aktarımı", p => p.VideoStatus),
    ];

    public static void Export(string path, IEnumerable<TelemetryPacket> packets)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Telemetri");
        for (var c = 0; c < Columns.Length; c++) sheet.Cell(1, c + 1).Value = Columns[c].Header;
        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns(1, Columns.Length).Width = 17;
        sheet.Column(3).Width = 20;
        sheet.Column(3).Style.DateFormat.Format = "dd.mm.yyyy hh:mm:ss";

        var row = 2;
        foreach (var packet in packets)
        {
            for (var c = 0; c < Columns.Length; c++)
            {
                var cell = sheet.Cell(row, c + 1);
                switch (Columns[c].Value(packet))
                {
                    case double d when !double.IsNaN(d): cell.Value = d; break;
                    case int i: cell.Value = i; break;
                    case DateTime t: cell.Value = t; break;
                    case string s: cell.Value = s; break;
                }
            }
            row++;
        }
        book.SaveAs(path);
    }
}
