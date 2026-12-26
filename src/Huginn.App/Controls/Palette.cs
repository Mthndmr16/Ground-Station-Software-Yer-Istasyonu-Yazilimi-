using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Huginn.App.Controls;

/// <summary>Elle çizen denetimlerin renkleri. App.axaml'daki kaynaklarla aynıdır.</summary>
static class Palette
{
    public static readonly Color GroundColor = Color.Parse("#0D0C14"), PanelColor = Color.Parse("#161522"), LineColor = Color.Parse("#2B2940"),
        InkColor = Color.Parse("#F1EFF9"), PayloadColor = Color.Parse("#1FA99B"), CarrierColor = Color.Parse("#A384F0");
    public static readonly IImmutableBrush Ground = new ImmutableSolidColorBrush(GroundColor), Panel = new ImmutableSolidColorBrush(PanelColor),
        Line = new ImmutableSolidColorBrush(LineColor), Ink = new ImmutableSolidColorBrush(InkColor), Muted = new ImmutableSolidColorBrush(Color.Parse("#A5A1BA")),
        Payload = new ImmutableSolidColorBrush(PayloadColor), Carrier = new ImmutableSolidColorBrush(CarrierColor);

    static readonly ImmutablePen PanelEdge = new(new ImmutableSolidColorBrush(Color.Parse("#242236")), 1);

    /// <summary>Border.panel ile aynı görünen panel zemini.</summary>
    public static void DrawPanel(DrawingContext g, Size size) => g.DrawRectangle(Panel, PanelEdge, new RoundedRect(new Rect(size).Deflate(0.5), 10));

    static readonly FontFamily Family = new("avares://Huginn/Assets/Fonts#Saira");
    static readonly Typeface Regular = new(Family), SemiBold = new(Family, FontStyle.Normal, FontWeight.SemiBold), Medium = new(Family, FontStyle.Normal, FontWeight.Medium);

    public static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Regular)
    {
        var face = weight switch { FontWeight.SemiBold => SemiBold, FontWeight.Medium => Medium, _ => Regular };
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush);
        formatted.SetFontFeatures([FontFeature.Parse("tnum")]);
        return formatted;
    }
}
