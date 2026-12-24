namespace Huginn.Core.Telemetry;

public enum FlightPhase { Unknown = -1, Ready, Ascent, Descent, Separation, PayloadDescent, Hover, Recovery }

public static class FlightPhases
{
    static readonly (FlightPhase Phase, string Code, string Name)[] Table =
    [
        (FlightPhase.Ready, "BEKLEMEDE", "Beklemede"),
        (FlightPhase.Ascent, "YUKSELME", "Yükselme"),
        (FlightPhase.Descent, "UYDU_INIS", "Uydu inişi"),
        (FlightPhase.Separation, "AYRILMA", "Ayrılma"),
        (FlightPhase.PayloadDescent, "YUK_INIS", "Görev yükü inişi"),
        (FlightPhase.Hover, "ASKIDA", "Askıda"),
        (FlightPhase.Recovery, "KURTARMA", "Kurtarma"),
    ];

    /// <summary>Hatta gönderilen ad. Seri hat ASCII olduğu için Türkçe karakter içermez.</summary>
    public static string Code(this FlightPhase phase) => Table.First(r => r.Phase == phase).Code;

    public static string Name(this FlightPhase phase) =>
        phase == FlightPhase.Unknown ? "Bilinmiyor" : Table.First(r => r.Phase == phase).Name;

    /// <summary>Tanınmayan statüler (eski yazılımın sayısal kodları gibi) Unknown olur; ham metin pakette kalır.</summary>
    public static FlightPhase Parse(string raw)
    {
        foreach (var row in Table)
            if (row.Code.Equals(raw.Trim(), StringComparison.OrdinalIgnoreCase)) return row.Phase;
        return FlightPhase.Unknown;
    }
}
