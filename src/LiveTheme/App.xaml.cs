using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace LiveTheme;

public partial class App : Application
{
    Mutex? _mutex;
    bool _owned;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "LiveTheme.SingleInstance", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("LiveTheme уже запущена — ищите значок в трее (возле часов).", "LiveTheme");
            Shutdown();
            return;
        }
        _owned = true;
        {
        }

        var settings = AppSettings.Load();
        bool minimized = e.Args.Contains("--minimized");

        var win = new MainWindow(settings);
        MainWindow = win;
        if (!minimized) win.Show();

        win.RestoreWallpaperOnStart();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_owned) _mutex?.ReleaseMutex();
        base.OnExit(e);
    }
}
