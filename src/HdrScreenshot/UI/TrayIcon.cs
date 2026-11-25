using System.Windows;
using Forms = System.Windows.Forms;

namespace HdrScreenshot.UI;

/// <summary>Notification-area icon so the app (and its hotkeys) keeps running when the window is closed.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _autostart;

    public event Action? OpenRequested;
    public event Action? CaptureRegionRequested;
    public event Action? CaptureScreenRequested;
    public event Action? ExitRequested;

    public TrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        var open = new Forms.ToolStripMenuItem("Open HDR Screenshot") { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        open.Click += (_, _) => OpenRequested?.Invoke();
        var region = new Forms.ToolStripMenuItem("Capture region") { ShortcutKeyDisplayString = "Ctrl+Alt+S" };
        region.Click += (_, _) => CaptureRegionRequested?.Invoke();
        var screen = new Forms.ToolStripMenuItem("Capture screen") { ShortcutKeyDisplayString = "Ctrl+Alt+F" };
        screen.Click += (_, _) => CaptureScreenRequested?.Invoke();
        _autostart = new Forms.ToolStripMenuItem("Start with Windows") { CheckOnClick = false };
        _autostart.Click += (_, _) => ToggleAutostart();
        var exit = new Forms.ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.AddRange(new Forms.ToolStripItem[]
        {
            open, new Forms.ToolStripSeparator(), region, screen, new Forms.ToolStripSeparator(), _autostart, exit,
        });
        menu.Opening += (_, _) => _autostart.Checked = Autostart.IsEnabled;

        _icon = new Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "HDR Screenshot",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) OpenRequested?.Invoke(); };
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke();
    }

    public event Action<bool>? AutostartChanged;

    private void ToggleAutostart()
    {
        try
        {
            Autostart.Set(!Autostart.IsEnabled);
            AutostartChanged?.Invoke(Autostart.IsEnabled);
        }
        catch (Exception ex)
        {
            ShowBalloon("Couldn't change Start with Windows", ex.Message);
        }
    }

    public void ShowBalloon(string title, string text) =>
        _icon.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.None);

    private static System.Drawing.Icon LoadIcon()
    {
        var info = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico"));
        using var stream = info.Stream;
        return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
