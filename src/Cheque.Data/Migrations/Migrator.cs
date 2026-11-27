using System.Data;
using Dapper;

namespace Cheque.Data;

public static class Migrator
{
    // The newest database change this program knows. The shared server and the PCs must agree on it.
    public static string LatestScript()
        => typeof(Migrator).Assembly.GetManifestResourceNames()
               .Where(n => n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
               .OrderBy(n => n, StringComparer.Ordinal)
               .Last();

    public static void Run(IDbConnection conn)
    {
        conn.Execute(@"CREATE TABLE IF NOT EXISTS schema_version
                       (script TEXT PRIMARY KEY, applied_at TEXT NOT NULL);");

        var asm = typeof(Migrator).Assembly;
        var scripts = asm.GetManifestResourceNames()
            .Where(n => n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal);

        var applied = conn.Query<string>("SELECT script FROM schema_version").ToHashSet();

        foreach (var name in scripts)
        {
            if (applied.Contains(name)) continue;

            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd();

            using var tx = conn.BeginTransaction();
            conn.Execute(sql, transaction: tx);
            conn.Execute(
                "INSERT INTO schema_version (script, applied_at) VALUES (@name, @at)",
                new { name, at = DateTime.UtcNow.ToString("o") }, tx);
            tx.Commit();

            Console.WriteLine("Applied: " + name);
        }
    }
}