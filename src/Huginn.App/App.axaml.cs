using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Huginn.App.ViewModels;
using Huginn.App.Views;

namespace Huginn.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mission = new MissionViewModel();
            var window = new MainWindow { DataContext = mission };
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => mission.Dispose();
            if (desktop.Args is ["--smoke-test", var path, .. var rest])
                SmokeTest.Attach(window, mission, path, rest is [var s, ..] ? int.Parse(s) : 12, desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
