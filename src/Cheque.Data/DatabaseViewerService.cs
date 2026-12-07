using System.Data;
using Cheque.Core;

namespace Cheque.Data;

// Read-only look inside the database, for the developer or the Admin when something needs checking.
public class DatabaseViewerService
{
    public const int MaxRows = 2000;
    private readonly Func<IDbConnection> _open;

    public DatabaseViewerService(Func<IDbConnection> open) => _open = open;

    public List<(string Name, long Rows)> Tables()
    {
        using var conn = _open();
        var names = new List<string>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) names.Add(r.GetString(0));
        }

        var list = new List<(string, long)>();
        foreach (var n in names)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM \"{n}\"";
            list.Add((n, Convert.ToInt64(cmd.ExecuteScalar())));
        }
        return list;
    }

    // The newest rows first (by rowid), at most MaxRows. The table name must be one that really exists.
    public ExportTable Read(string table, string? filter = null, int limit = MaxRows)
    {
        using var conn = _open();
        // The table name is put straight into the SQL (a table name cannot be a bound value), so it is pinned
        // down twice: it must be a plain identifier, and it must be a table that really exists. Nothing the
        // person types in the filter box reaches the SQL - that is matched in memory below.
        if (!System.Text.RegularExpressions.Regex.IsMatch(table ?? "", "^[A-Za-z0-9_]+$")
            || !Tables().Any(t => t.Name == table))
            throw new InvalidOperationException("There is no such table.");

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM \"{table}\" ORDER BY rowid DESC LIMIT {Math.Clamp(limit, 1, 100000)}";
        using var r = cmd.ExecuteReader();

        var t = new ExportTable { Title = table };
        t.Headers = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToArray();
        var needle = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();

        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < row.Length; i++)
            {
                if (r.IsDBNull(i)) { row[i] = null; continue; }
                var v = r.GetValue(i);
                row[i] = v is byte[] b ? "(" + b.Length + " bytes)" : v;
            }
            if (needle == null || row.Any(c => c != null && (c.ToString() ?? "").Contains(needle, StringComparison.OrdinalIgnoreCase)))
                t.Rows.Add(row);
        }
        return t;
    }
}
