using System.IO;
using System.Text;

namespace EQTray;

/// <summary>
/// Small rotating log file so a bug report can show what the app did.
/// Written to %LOCALAPPDATA%\EQTray\logs\EQTray.log and never throws.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;

    private static readonly object Gate = new();
    private static string? _filePath;
    private static bool _failed;

    public static string FilePath
    {
        get
        {
            lock (Gate)
            {
                return _filePath ??= BuildPath();
            }
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message) => Write("ERROR", message);

    public static void Error(Exception exception) =>
        Write("ERROR", exception?.ToString() ?? "Unknown error");

    private static void Write(string level, string message)
    {
        if (_failed)
        {
            return;
        }

        lock (Gate)
        {
            try
            {
                var path = _filePath ??= BuildPath();
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                Rotate(path);
                File.AppendAllText(path,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
            catch
            {
                // Logging must never break the app.
                _failed = true;
            }
        }
    }

    private static void Rotate(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < MaxBytes)
        {
            return;
        }

        var old = path + ".old";
        try
        {
            if (File.Exists(old))
            {
                File.Delete(old);
            }

            File.Move(path, old);
        }
        catch
        {
            // A locked old file must not stop the new entries.
        }
    }

    private static string BuildPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = System.IO.Path.GetTempPath();
        }

        return System.IO.Path.Combine(root, "EQTray", "logs", "EQTray.log");
    }
}
