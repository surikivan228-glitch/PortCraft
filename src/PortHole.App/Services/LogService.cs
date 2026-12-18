using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using PortHole.App.Models;

namespace PortHole.App.Services;

public sealed class LogService
{
    private readonly string _logFilePath;
    private readonly object _fileLock = new();

    public ObservableCollection<LogEntry> Entries { get; } = new();

    public LogService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PortHole",
            "logs");
        Directory.CreateDirectory(dir);
        _logFilePath = Path.Combine(dir, $"porthole-{DateTime.Now:yyyyMMdd}.log");
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write("ERR", message);

    public void Clear()
    {
        Application.Current?.Dispatcher.Invoke(() => Entries.Clear());
    }

    private void Write(string level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);

        try
        {
            lock (_fileLock)
            {
                File.AppendAllText(_logFilePath, entry.Formatted + Environment.NewLine);
            }
        }
        catch
        {
            // Ignore file logging errors
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Entries.Insert(0, entry);
            while (Entries.Count > 250)
                Entries.RemoveAt(Entries.Count - 1);
        });
    }
}
