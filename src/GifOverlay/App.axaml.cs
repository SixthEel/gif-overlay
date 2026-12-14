using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GifOverlay.Diagnostics;
using GifOverlay.Views;

namespace GifOverlay;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.SelfTestRequested)
            {
                // Diagnostic run: report platform capabilities and exit on our own terms.
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                SelfTest.Run(desktop, Program.SelfTestGifPath);
            }
            else
            {
                var mainWindow = new MainWindow();
                desktop.MainWindow = mainWindow;
                mainWindow.LoadState();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
