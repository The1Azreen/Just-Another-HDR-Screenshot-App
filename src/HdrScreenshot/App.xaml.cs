using System.Threading;
using System.Windows;
using System.Windows.Threading;
using HdrScreenshot.UI;

namespace HdrScreenshot;

public partial class App : Application
{
    // Per-session names: one instance per signed-in user
    private const string MutexName = @"Local\HDRScreenshot.Instance";
    private const string ShowEventName = @"Local\HDRScreenshot.Show";

    private Mutex? _instance;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandled;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobservedTask;
        base.OnStartup(e);

        bool startInTray = e.Args.Any(a => a.Equals(Autostart.TrayArg, StringComparison.OrdinalIgnoreCase));

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _instance = new Mutex(true, MutexName, out bool firstInstance);
        if (!firstInstance)
        {
            // Already running: let it take focus, ask it to show its window, and quit.
            // A Start-with-Windows launch stays quiet so it doesn't pop the window up.
            if (!startInTray)
            {
                Native.Win32.AllowSetForegroundWindow(Native.Win32.ASFW_ANY);
                _showEvent.Set();
            }
            _instance.Dispose();
            _instance = null;
            Shutdown();
            return;
        }

        Autostart.Repair();

        var window = new MainWindow();
        if (startInTray) window.StartHidden();
        else window.Show();

        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.BeginInvoke(window.BringToFront), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _showEvent?.Dispose();
        if (_instance != null)
        {
            _instance.ReleaseMutex();
            _instance.Dispose();
        }
        base.OnExit(e);
    }

    private static void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLog.Write(e.Exception, "UI thread");
        MessageBox.Show($"{e.Exception.Message}\n\nDetails were saved to:\n{CrashLog.FilePath}",
            "HDR Screenshot", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnDomainUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        // The process is going down; all we can do is leave a trace and tell the user where it is
        if (e.ExceptionObject is not Exception ex) return;
        CrashLog.Write(ex, "background thread (fatal)");
        try
        {
            MessageBox.Show($"HDR Screenshot has to close because of an unexpected error:\n{ex.Message}\n\nDetails were saved to:\n{CrashLog.FilePath}",
                "HDR Screenshot", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }

    private static void OnUnobservedTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        CrashLog.Write(e.Exception, "unobserved task");
        e.SetObserved();
    }
}
