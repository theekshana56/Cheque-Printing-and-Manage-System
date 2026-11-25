using Microsoft.Data.Sqlite;


public class DbConnectionFactory
{
    private readonly string _path;
    public DbConnectionFactory(string path) => _path = path;

    public SqliteConnection Open(string keyHex)   // 64 hex characters
    {
        SQLitePCL.Batteries_V2.Init();
        var conn = new SqliteConnection($"Data Source={_path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA key = \"x'{keyHex}'\";";
        using (var fk = conn.CreateCommand())
        {
            fk.CommandText = "PRAGMA foreign_keys = ON;";
            fk.ExecuteNonQuery();
        }
        cmd.ExecuteNonQuery();
        return conn;
    }
}