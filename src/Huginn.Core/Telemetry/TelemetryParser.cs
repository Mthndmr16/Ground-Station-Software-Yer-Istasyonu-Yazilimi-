using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Huginn.Core.Telemetry;

/// <summary>`*` ile ayrılmış 28 alanlık satırı pakete, paketi satıra çevirir.</summary>
public static class TelemetryParser
{
    public const char Separator = '*';

    public static readonly IReadOnlyList<string> FieldNames =
    [
        "Takım no", "Paket no", "Gün", "Ay", "Yıl", "Saat", "Dakika", "Saniye",
        "Basınç 1 (hPa)", "Basınç 2 (hPa)", "Yükseklik 1 (m)", "Yükseklik 2 (m)", "İrtifa farkı (m)",
        "İniş hızı (m/s)", "Sıcaklık (°C)", "Pil gerilimi (V)",
        "GPS1 enlem", "GPS1 boylam", "GPS1 irtifa (m)", "GPS2 enlem", "GPS2 boylam", "GPS2 irtifa (m)",
        "Uydu statüsü", "Pitch (°)", "Roll (°)", "Yaw (°)", "Dönüş sayısı", "Video aktarımı",
    ];

    public static bool TryParse(string line, [NotNullWhen(true)] out TelemetryPacket? packet, out string error)
    {
        packet = null;
        var f = line.Trim().Split(Separator);
        // Bazı gönderici kodları satırı ayraçla bitirir.
        if (f.Length == FieldNames.Count + 1 && f[^1].Length == 0) f = f[..^1];
        if (f.Length != FieldNames.Count)
        {
            error = $"{FieldNames.Count} alan bekleniyordu, {f.Length} geldi";
            return false;
        }

        if (!int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var no) || no < 0)
        {
            error = $"paket no okunamadı: \"{f[1]}\"";
            return false;
        }

        var n = new double[f.Length];
        for (var i = 8; i < 27; i++)
        {
            if (i == 22) continue;
            if (TryNumber(f[i], out n[i])) continue;
            error = $"{FieldNames[i]} okunamadı: \"{f[i]}\"";
            return false;
        }

        packet = new TelemetryPacket
        {
            TeamNo = f[0].Trim(),
            PacketNo = no,
            SentAt = ParseClock(f),
            Pressure1 = n[8], Pressure2 = n[9],
            Altitude1 = n[10], Altitude2 = n[11], AltitudeDifference = n[12],
            DescentSpeed = n[13], Temperature = n[14], BatteryVoltage = n[15],
            Payload = new GeoPoint(n[16], n[17], n[18]),
            Carrier = new GeoPoint(n[19], n[20], n[21]),
            Status = f[22].Trim(),
            Pitch = n[23], Roll = n[24], Yaw = n[25],
            RotationCount = n[26],
            VideoStatus = f[27].Trim(),
        };
        error = "";
        return true;
    }

    public static string[] ToFields(TelemetryPacket p)
    {
        var c = p.SentAt;
        return
        [
            p.TeamNo, p.PacketNo.ToString(CultureInfo.InvariantCulture),
            N(c?.Day), N(c?.Month), N(c?.Year), N(c?.Hour), N(c?.Minute), N(c?.Second),
            D(p.Pressure1, "0.00"), D(p.Pressure2, "0.00"), D(p.Altitude1, "0.0"), D(p.Altitude2, "0.0"),
            D(p.AltitudeDifference, "0.0"), D(p.DescentSpeed, "0.0"), D(p.Temperature, "0.0"), D(p.BatteryVoltage, "0.00"),
            D(p.Payload.Latitude, "0.000000"), D(p.Payload.Longitude, "0.000000"), D(p.Payload.Altitude, "0.0"),
            D(p.Carrier.Latitude, "0.000000"), D(p.Carrier.Longitude, "0.000000"), D(p.Carrier.Altitude, "0.0"),
            p.Status, D(p.Pitch, "0.0"), D(p.Roll, "0.0"), D(p.Yaw, "0.0"), D(p.RotationCount, "0.##"), p.VideoStatus,
        ];

        static string N(int? v) => (v ?? 0).ToString(CultureInfo.InvariantCulture);
        static string D(double v, string format) => double.IsNaN(v) ? "nan" : v.ToString(format, CultureInfo.InvariantCulture);
    }

    public static string ToLine(TelemetryPacket packet) => string.Join(Separator, ToFields(packet));

    static bool TryNumber(string text, out double value)
    {
        text = text.Trim();
        // Arduino arızalı sensör için "nan", "inf" ya da "ovf" yazar.
        if (text.Length == 0 || text.ToLowerInvariant() is "nan" or "-nan" or "inf" or "-inf" or "ovf")
        {
            value = double.NaN;
            return true;
        }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    static DateTime? ParseClock(string[] f)
    {
        var v = new int[6];
        for (var i = 0; i < 6; i++)
            if (!int.TryParse(f[i + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
        var (day, month, year) = (v[0], v[1], v[2] is > 0 and < 100 ? v[2] + 2000 : v[2]);
        if (year is < 2000 or > 2199 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        if (v[3] is < 0 or > 23 || v[4] is < 0 or > 59 || v[5] is < 0 or > 59) return null;
        return new DateTime(year, month, day, v[3], v[4], v[5]);
    }
}
