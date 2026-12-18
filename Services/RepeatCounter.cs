using System.Security.Cryptography;
using System.Text;

namespace MyTaskTray.Services;

internal sealed class RepeatCounter : IDisposable
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _records = [];
    private readonly HashSet<string> _notified = [];
    private DateOnly _day;
    private uint _last;
    private bool _disposed;
    internal int Count => _records.Count;

    internal string? Observe(uint sequence, string value, DateTimeOffset now)
    {
        if (_disposed || sequence == 0 || sequence == _last || value.Length > WorkflowList.MaxLength ||
            string.IsNullOrWhiteSpace(value)) return null;
        _last = sequence;
        Expire(now);
        var hash = Hash(value);
        if (_notified.Contains(hash)) return null;
        if (!_records.TryGetValue(hash, out var times))
        {
            if (_records.Count >= 1000)
            {
                string? oldest = _records.Keys.Where(key => !_notified.Contains(key)).MinBy(key => _records[key].LastOrDefault());
                if (oldest == null) return null;
                _records.Remove(oldest);
            }
            _records[hash] = times = new();
        }
        times.Enqueue(now);
        if (times.Count < 5) return null;
        _notified.Add(hash);
        times.Clear();
        return hash;
    }

    public void Expire(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        if (_day != today) { _notified.Clear(); _day = today; }
        foreach (var (key, times) in _records.ToArray())
        {
            while (times.TryPeek(out var first) && (now < first || now - first > TimeSpan.FromMinutes(30))) times.Dequeue();
            if (times.Count == 0 && !_notified.Contains(key)) _records.Remove(key);
        }
    }

    internal bool Matches(string hash, string value) => !_disposed && value.Length <= WorkflowList.MaxLength &&
        _notified.Contains(hash) && hash == Hash(value);

    private string Hash(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        try { return Convert.ToHexString(HMACSHA256.HashData(_key, bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_key);
        _records.Clear();
        _notified.Clear();
    }
}
