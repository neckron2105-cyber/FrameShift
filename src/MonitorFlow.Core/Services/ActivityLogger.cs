using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class ActivityLogger : IActivityLogger
{
    private const int MaxEntries = 300;
    private const long MaxLogFileBytes = 256 * 1024;
    private readonly Lock _lock = new();
    private readonly List<ActivityLogEntry> _entries = [];
    private readonly string? _persistFilePath;

    public event EventHandler<ActivityLogEntry>? EntryAdded;

    public ActivityLogger(string? persistFilePath = null)
    {
        _persistFilePath = string.IsNullOrWhiteSpace(persistFilePath) ? null : persistFilePath;
    }

    public IReadOnlyList<ActivityLogEntry> GetEntries()
    {
        lock (_lock)
        {
            return _entries.ToList();
        }
    }

    public void Log(ActivityLevel level, string category, string message)
    {
        var entry = new ActivityLogEntry
        {
            Timestamp = DateTimeOffset.Now,
            Level = level,
            Category = category,
            Message = message
        };

        lock (_lock)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            }

            TryAppendToFile(entry);
        }

        EntryAdded?.Invoke(this, entry);
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    private void TryAppendToFile(ActivityLogEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_persistFilePath))
        {
            return;
        }

        try
        {
            string? dir = Path.GetDirectoryName(_persistFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(_persistFilePath) && new FileInfo(_persistFilePath).Length >= MaxLogFileBytes)
            {
                string rotated = _persistFilePath + ".old";
                File.Move(_persistFilePath, rotated, overwrite: true);
            }

            string line = $"{entry.Timestamp:O} [{entry.Level}] [{entry.Category}] {entry.Message}{Environment.NewLine}";
            File.AppendAllText(_persistFilePath, line);
        }
        catch
        {
            // Never disrupt runtime behavior if disk logging fails
        }
    }
}
