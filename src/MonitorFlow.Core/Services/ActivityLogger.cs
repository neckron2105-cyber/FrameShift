using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class ActivityLogger : IActivityLogger
{
    private const int MaxEntries = 300;
    private readonly Lock _lock = new();
    private readonly List<ActivityLogEntry> _entries = [];

    public event EventHandler<ActivityLogEntry>? EntryAdded;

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
}
