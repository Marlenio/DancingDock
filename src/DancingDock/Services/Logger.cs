using System.IO;
using System.Text;

namespace DancingDock.Services;

public enum LogLevel { Debug = 0, Info = 1, Warning = 2, Error = 3 }

/// <summary>
/// Lightweight file logger with DEBUG/INFO/WARNING/ERROR levels.
/// Thread-safe, one file per day, size-capped.
/// </summary>
public static class Logger
{
    private static readonly object Sync = new();
    private static string _logDirectory = string.Empty;
    private static LogLevel _minLevel = LogLevel.Info;
    private const long MaxFileSizeBytes = 2 * 1024 * 1024;

    public static void Initialize(string logDirectory, LogLevel minLevel = LogLevel.Info)
    {
        lock (Sync)
        {
            _logDirectory = logDirectory;
            _minLevel = minLevel;
            try { Directory.CreateDirectory(logDirectory); } catch { /* ignore */ }
        }
    }

    public static void Debug(string message) => Write(LogLevel.Debug, message);
    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warning, message);
    public static void Error(string message) => Write(LogLevel.Error, message);
    public static void Error(string message, Exception ex) => Write(LogLevel.Error, $"{message} :: {ex}");

    private static void Write(LogLevel level, string message)
    {
        try
        {
            lock (Sync)
            {
                // Initialize changes _minLevel under the same lock.
                if (level < _minLevel) return;
                if (string.IsNullOrEmpty(_logDirectory)) return;
                string file = Path.Combine(_logDirectory, $"dancingdock-{DateTime.Now:yyyyMMdd}.log");

                if (File.Exists(file) && new FileInfo(file).Length > MaxFileSizeBytes)
                {
                    string old = file + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(file, old);
                }

                string line = $"{DateTime.Now:HH:mm:ss.fff} [{LevelName(level)}] {message}{Environment.NewLine}";
                File.AppendAllText(file, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Debug => "DEBUG",
        LogLevel.Info => "INFO",
        LogLevel.Warning => "WARN",
        _ => "ERROR"
    };
}