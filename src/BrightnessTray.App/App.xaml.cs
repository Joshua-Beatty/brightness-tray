using System.Windows;

namespace BrightnessTray.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private TrayController? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\BrightnessTray.SingleInstance", out var first);
        if (!first)
        {
            Shutdown();
            return;
        }

        _tray = new TrayController(showOnStart: e.Args.Contains("--show"));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
