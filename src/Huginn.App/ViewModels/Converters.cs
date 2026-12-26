using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Huginn.Core.Telemetry;

namespace Huginn.App.ViewModels;

public static class Converters
{
    public static readonly IValueConverter ReplayLabel = new FuncValueConverter<string?, string>(n => string.IsNullOrEmpty(n) ? "Dosya seç" : n);
    public static readonly IValueConverter LevelName = new FuncValueConverter<EventLevel, string>(l => l switch
    {
        EventLevel.Warning => "Uyarı", EventLevel.Error => "Hata", _ => "Bilgi",
    });
    public static readonly IValueConverter LevelBrush = new FuncValueConverter<EventLevel, IBrush?>(l => Application.Current!.FindResource(l switch
    {
        EventLevel.Warning => "Warning", EventLevel.Error => "Critical", _ => "Muted",
    }) as IBrush);
}
