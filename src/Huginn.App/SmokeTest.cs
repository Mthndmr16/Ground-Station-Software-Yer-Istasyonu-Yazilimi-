using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Huginn.App.ViewModels;

namespace Huginn.App;

/// <summary>Paketlenmiş uygulamanın gerçekten açılıp uçuş oynatabildiğini doğrular.</summary>
static class SmokeTest
{
    public static void Attach(Window window, MissionViewModel mission, string path, int seconds, IClassicDesktopStyleApplicationLifetime desktop) =>
        window.Opened += async (_, _) =>
        {
            mission.ToggleConnectionCommand.Execute(null);
            mission.Speed = 5;
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            var size = new PixelSize((int)window.Bounds.Width * 2, (int)window.Bounds.Height * 2);
            using (var image = new RenderTargetBitmap(size, new Vector(192, 192)))
            {
                image.Render(window);
                image.Save(path, PngBitmapEncoderOptions.Default);
            }
            var ok = mission.Received > seconds && File.Exists(path);
            mission.Dispose();
            desktop.Shutdown(ok ? 0 : 1);
        };
}
