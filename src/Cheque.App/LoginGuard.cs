using System.Globalization;
using System.Linq;
using System.IO;


namespace Cheque.App;

public record FailedAttempt(DateTime AtUtc, string User);

public static class LoginGuard
{
    private static string FilePath => AppPaths.NoteFile("failed_logins.txt");      // per company

    public static void RecordFailure(string user)
        => File.AppendAllText(FilePath, $"{DateTime.UtcNow:o}|{user}{Environment.NewLine}");

    public static List<FailedAttempt> Pending()
    {
        var list = new List<FailedAttempt>();
        if (!File.Exists(FilePath)) return list;

        foreach (var line in File.ReadAllLines(FilePath))
        {
            var parts = line.Split('|');
            if (parts.Length == 2 &&
                DateTime.TryParse(parts[0], CultureInfo.InvariantCulture,
                                  DateTimeStyles.RoundtripKind, out var at))
                list.Add(new FailedAttempt(at.ToUniversalTime(), parts[1]));
        }
        return list;
    }

    public static void Clear()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }

    public static int RecentFailures()
    => Pending().Count(f => f.AtUtc > DateTime.UtcNow.AddMinutes(-15));

    // 0 = allowed. After 3 wrong attempts in 15 minutes the wait is 15 s, 30 s, 60 s ... up to 15 min
    public static int SecondsLocked()
    {
        var recent = Pending()
            .Where(f => f.AtUtc > DateTime.UtcNow.AddMinutes(-15))
            .OrderBy(f => f.AtUtc).ToList();
        if (recent.Count < 3) return 0;

        var wait = Math.Min(15 * Math.Pow(2, recent.Count - 3), 900);
        var left = recent.Last().AtUtc.AddSeconds(wait) - DateTime.UtcNow;
        return left.TotalSeconds > 0 ? (int)Math.Ceiling(left.TotalSeconds) : 0;
    }
}