using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Cheque.Server;

// One signed-in person on one PC. The database key is held here, in the server's memory only.
public sealed class Ticket
{
    public required string Id { get; init; }
    public required Cheque.Data.CompanyInfo Company { get; init; }     // the company this sign-in is for
    public required string User { get; init; }
    public required string Role { get; init; }
    public required string DisplayName { get; set; }
    public required byte[] Master { get; init; }
    public required string Ip { get; init; }
    public required string Pc { get; init; }
    public bool MustChange { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public DateTime StartedUtc { get; } = DateTime.UtcNow;

    // How this sign-in is shown to the main PC itself (see SignInPresence). Not the ticket: that is never written to disk.
    public required Cheque.Data.SignInPresence.Entry Presence { get; init; }
    public DateTime PresenceTouchedUtc { get; set; } = DateTime.UtcNow;

    public bool IsAdmin => Role == Cheque.Security.KeyVault.AdminRole;
    public string KeyHex => Convert.ToHexString(Master);
}

public sealed class Tickets
{
    private readonly ConcurrentDictionary<string, Ticket> _all = new();
    private readonly TimeSpan _idle;

    // A PC that has not been heard from for this long is signed out (the app checks in every minute)
    public Tickets(TimeSpan? idle = null) => _idle = idle ?? TimeSpan.FromMinutes(30);

    public int Count => _all.Count;

    public Ticket Issue(Cheque.Data.CompanyInfo company, string user, string role, string displayName, byte[] master,
                        string ip, string pc, bool mustChange)
    {
        var ticket = new Ticket
        {
            Id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            Company = company, User = user, Role = role, DisplayName = displayName, Master = master,
            Ip = ip, Pc = pc, MustChange = mustChange,
            Presence = new Cheque.Data.SignInPresence.Entry(Cheque.Data.SignInPresence.NewId(), user, displayName, pc,
                                                            Cheque.Data.SignInPresence.OverNetwork, DateTime.UtcNow)
        };
        _all[ticket.Id] = ticket;
        try { Cheque.Data.SignInPresence.Write(company, ticket.Presence); } catch { /* written again at the next request */ }
        return ticket;
    }

    // A ticket only works from the PC (address) it was given to
    public Ticket? Find(string? id, string ip)
    {
        if (string.IsNullOrEmpty(id) || !_all.TryGetValue(id, out var t)) return null;
        if (t.Ip != ip) return null;
        if (DateTime.UtcNow - t.LastSeenUtc > _idle) { End(id); return null; }
        t.LastSeenUtc = DateTime.UtcNow;
        if (t.LastSeenUtc - t.PresenceTouchedUtc > TimeSpan.FromSeconds(60))      // the PC checks in every minute
        {
            t.PresenceTouchedUtc = t.LastSeenUtc;
            try { Cheque.Data.SignInPresence.Touch(t.Company, t.Presence); } catch { }
        }
        return t;
    }

    // Called just before a sign-in ends (signed out, quiet too long, password reset), while its key is still there
    public Action<Ticket>? Ending { get; set; }

    public void End(string id)
    {
        if (!_all.TryRemove(id, out var t)) return;
        Cheque.Data.SignInPresence.Remove(t.Company, t.Presence.Id);
        try { Ending?.Invoke(t); } catch { /* ending must always work */ }
        CryptographicOperations.ZeroMemory(t.Master);
    }

    // Signs out PCs that went quiet. Returns them so their open database connections can be closed too.
    public List<Ticket> Sweep()
    {
        var gone = _all.Values.Where(t => DateTime.UtcNow - t.LastSeenUtc > _idle).ToList();
        foreach (var t in gone) End(t.Id);
        return gone;
    }

    public IEnumerable<Ticket> ForUser(string companyId, string user)
        => _all.Values.Where(t => t.Company.Id == companyId && t.User == user).ToList();
}

// Wrong passwords, counted on the server for all PCs together: by person and by PC address.
// After 3 wrong attempts in 15 minutes the wait is 15 s, 30 s, 60 s ... up to 15 minutes (same rule as on one PC).
public sealed class LoginLimiter
{
    private readonly object _gate = new();
    private readonly List<(DateTime At, string User, string Ip)> _failures = new();

    // Wrong attempts are kept for a day at most, and never more than this many (old ones go first),
    // so a flood of wrong sign-ins cannot make the list grow without end
    public const int MaxKept = 5000;

    public void RecordFailure(string user, string ip)
    {
        lock (_gate)
        {
            _failures.Add((DateTime.UtcNow, user, ip));
            var dayAgo = DateTime.UtcNow.AddDays(-1);
            _failures.RemoveAll(f => f.At < dayAgo);
            if (_failures.Count > MaxKept) _failures.RemoveRange(0, _failures.Count - MaxKept);
        }
    }

    public int Count
    {
        get { lock (_gate) return _failures.Count; }
    }

    public int SecondsLocked(string user, string ip)
    {
        lock (_gate)
        {
            var since = DateTime.UtcNow.AddMinutes(-15);
            var byUser = _failures.Where(f => f.At > since && f.User == user).Select(f => f.At).ToList();
            var byIp = _failures.Where(f => f.At > since && f.Ip == ip).Select(f => f.At).ToList();
            return Math.Max(Wait(byUser), Wait(byIp));
        }
    }

    // After a right password: the wrong attempts for this person, to be written into the activity log
    public List<(string At, string User)> TakeFailures(string user)
    {
        lock (_gate)
        {
            var mine = _failures.Where(f => f.User == user).ToList();
            _failures.RemoveAll(f => f.User == user || f.At < DateTime.UtcNow.AddDays(-1));
            return mine.Select(f => (f.At.ToString("o"), f.User)).ToList();
        }
    }

    private static int Wait(List<DateTime> recent)
    {
        if (recent.Count < 3) return 0;
        var wait = Math.Min(15 * Math.Pow(2, recent.Count - 3), 900);
        var left = recent.Max().AddSeconds(wait) - DateTime.UtcNow;
        return left.TotalSeconds > 0 ? (int)Math.Ceiling(left.TotalSeconds) : 0;
    }
}
