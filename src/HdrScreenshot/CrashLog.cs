using System.IO;
using System.Reflection;

namespace HdrScreenshot;

/// <summary>Appends unhandled exceptions to %APPDATA%\HDRScreenshot\crash.log so users can send it along with a bug report.</summary>
internal static class CrashLog
{
    private const long MaxBytes = 1 << 20;
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(Settings.DataFolder, "crash.log");

    public static void Write(Exception ex, string source)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Settings.DataFolder);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes) file.Delete();   // keep it small; the newest crash is what matters

                string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
                File.AppendAllText(FilePath,
                    $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {source}  v{version}  {Environment.OSVersion.VersionString}{Environment.NewLine}" +
                    ex + Environment.NewLine + Environment.NewLine);
            }
        }
        catch { /* logging must never throw */ }
    }
}
