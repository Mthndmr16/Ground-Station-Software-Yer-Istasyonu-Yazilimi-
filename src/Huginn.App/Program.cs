using Avalonia;

namespace Huginn.App;

static class Program
{
    /// <summary>
    /// <c>--smoke-test dosya.png [saniye]</c>: simüle uçuşu hızlı oynatır, pencerenin görüntüsünü kaydedip çıkar.
    /// </summary>
    [STAThread]
    public static int Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
