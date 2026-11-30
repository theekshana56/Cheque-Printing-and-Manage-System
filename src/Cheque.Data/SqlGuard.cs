using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Cheque.Data;

// The gatekeeper of the shared server. Client PCs send database commands; before SQLite runs any of them,
// it asks this class "may this happen?". Normal work (reading, adding, changing records) is allowed.
// Anything that could change the database's structure, its key, its protections or reach other files is refused,
// whatever the PC sends. Rules written inside the database itself (its triggers) still run as usual.
public static class SqlGuard
{
    // SQLite's action codes (sqlite3.h, "Authorizer Action Codes")
    private const int CreateIndex = 1, CreateTable = 2, CreateTempIndex = 3, CreateTempTable = 4,
        CreateTempTrigger = 5, CreateTempView = 6, CreateTrigger = 7, CreateView = 8, Delete = 9,
        DropIndex = 10, DropTable = 11, DropTempIndex = 12, DropTempTable = 13, DropTempTrigger = 14,
        DropTempView = 15, DropTrigger = 16, DropView = 17, Insert = 18, Pragma = 19, Update = 23,
        AttachDb = 24, DetachDb = 25, AlterTable = 26, Reindex = 27, Analyze = 28, CreateVtable = 29,
        DropVtable = 30, Function = 31;

    private const int Ok = 0, Deny = 1;

    // Kept here so the garbage collector never removes the callback while SQLite still uses it
    private static readonly delegate_authorizer Callback = Check;

    // Tables only the program itself may write: the list of applied database changes, and the change history
    // (written only by the database's own triggers, so a PC cannot add false entries to it)
    private static readonly HashSet<string> SystemTables = new(StringComparer.OrdinalIgnoreCase) { "schema_version", "change_log" };

    // Functions that could read or write files or export the database
    private static readonly HashSet<string> BlockedFunctions = new(StringComparer.OrdinalIgnoreCase)
        { "load_extension", "sqlcipher_export", "readfile", "writefile", "fts3_tokenizer", "edit" };

    public static void Attach(SqliteConnection conn)
    {
        var rc = raw.sqlite3_set_authorizer(conn.Handle, Callback, null);
        if (rc != raw.SQLITE_OK) throw new InvalidOperationException("Could not protect the database connection.");
    }

    // Also used by the tests: the decision for one action, without SQLite
    public static bool Allows(int action, string? first, string? second, bool insideTrigger)
    {
        // What the database's own triggers do is the database's own rule
        if (insideTrigger) return true;

        switch (action)
        {
            case CreateIndex: case CreateTable: case CreateTempIndex: case CreateTempTable:
            case CreateTempTrigger: case CreateTempView: case CreateTrigger: case CreateView:
            case DropIndex: case DropTable: case DropTempIndex: case DropTempTable: case DropTempTrigger:
            case DropTempView: case DropTrigger: case DropView:
            case AlterTable: case Reindex: case Analyze: case CreateVtable: case DropVtable:
            case AttachDb: case DetachDb:
            case Pragma:              // includes PRAGMA key / rekey / writable_schema
                return false;

            case Insert: case Update: case Delete:
                return first == null || !SystemTables.Contains(first);

            case Function:
                return second == null || !BlockedFunctions.Contains(second);

            default:
                return true;          // reading, selecting, transactions, savepoints
        }
    }

    private static int Check(object userData, int action, utf8z first, utf8z second, utf8z database, utf8z trigger)
        => Allows(action, first.utf8_to_string(), second.utf8_to_string(), trigger.utf8_to_string() != null) ? Ok : Deny;
}
