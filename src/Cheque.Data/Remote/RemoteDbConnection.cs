using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Cheque.Data.Remote;

// A database connection that looks exactly like the normal one to the program's services,
// but sends every command to the shared server instead of opening the database file.
// One RemoteDbConnection = one open connection on the server.
public sealed class RemoteDbConnection : DbConnection
{
    private readonly ServerClient _client;
    private string? _cid;
    private ConnectionState _state = ConnectionState.Closed;

    internal RemoteDbTransaction? CurrentTransaction { get; set; }

    public RemoteDbConnection(ServerClient client) => _client = client;

    internal ServerClient Client => _client;
    internal string Cid => _cid ?? throw new InvalidOperationException("The connection is not open.");

    [AllowNull]
    public override string ConnectionString { get => ""; set { } }
    public override string Database => "main";
    public override string DataSource => _client.Link.Host;
    public override string ServerVersion => "Cheque System Server";
    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Open()
    {
        if (_state == ConnectionState.Open) return;
        _cid = _client.DbOpen();
        _state = ConnectionState.Open;
    }

    public override void Close()
    {
        if (_state != ConnectionState.Open) return;
        try { _client.DbClose(_cid!); } catch { /* the server closes forgotten connections by itself */ }
        _cid = null;
        CurrentTransaction = null;
        _state = ConnectionState.Closed;
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        if (CurrentTransaction != null)
            throw new InvalidOperationException("SqliteConnection does not support nested transactions.");
        // Like SQLite's default (BEGIN IMMEDIATE): the transaction takes the right to save at once
        _client.DbBegin(Cid, deferred: false);
        CurrentTransaction = new RemoteDbTransaction(this, isolationLevel);
        return CurrentTransaction;
    }

    protected override DbCommand CreateDbCommand() => new RemoteDbCommand { Connection = this };

    protected override void Dispose(bool disposing)
    {
        if (disposing) Close();
        base.Dispose(disposing);
    }
}

public sealed class RemoteDbTransaction : DbTransaction
{
    private readonly RemoteDbConnection _conn;
    private readonly IsolationLevel _level;
    private bool _done;

    internal RemoteDbTransaction(RemoteDbConnection conn, IsolationLevel level)
    {
        _conn = conn;
        _level = level;
    }

    protected override DbConnection DbConnection => _conn;
    public override IsolationLevel IsolationLevel => _level == IsolationLevel.Unspecified ? IsolationLevel.Serializable : _level;

    public override void Commit()
    {
        Check();
        _conn.Client.DbCommit(_conn.Cid);
        Finish();
    }

    public override void Rollback()
    {
        Check();
        try { _conn.Client.DbRollback(_conn.Cid); }
        finally { Finish(); }
    }

    private void Check()
    {
        if (_done) throw new InvalidOperationException("This SqliteTransaction has completed; it is no longer usable.");
    }

    private void Finish()
    {
        _done = true;
        if (_conn.CurrentTransaction == this) _conn.CurrentTransaction = null;
    }

    // Not committed: cancelled, as with a normal connection
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_done && _conn.State == ConnectionState.Open)
        {
            try { Rollback(); } catch { /* the server cancels it anyway when the connection closes */ }
        }
        base.Dispose(disposing);
    }
}

public sealed class RemoteDbCommand : DbCommand
{
    private readonly RemoteDbParameterCollection _parameters = new();

    [AllowNull]
    public override string CommandText { get; set; } = "";
    public override int CommandTimeout { get; set; } = 30;
    public override CommandType CommandType { get; set; } = CommandType.Text;
    public override bool DesignTimeVisible { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection { get; set; }
    protected override DbParameterCollection DbParameterCollection => _parameters;
    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel() { }
    public override void Prepare() { }
    protected override DbParameter CreateDbParameter() => new RemoteDbParameter();

    private RemoteDbConnection OpenConnection()
    {
        var conn = DbConnection as RemoteDbConnection
                   ?? throw new InvalidOperationException("ExecuteReader can only be called when the connection is open.");
        if (conn.State != ConnectionState.Open)
            throw new InvalidOperationException("ExecuteReader can only be called when the connection is open.");
        return conn;
    }

    private ExecReply Run(string mode)
    {
        var conn = OpenConnection();
        return conn.Client.DbExec(new ExecRequest(conn.Cid, CommandText, _parameters.ToWire(), mode));
    }

    public override int ExecuteNonQuery() => Run("nonquery").Affected;

    // No row at all: null. A row whose value is empty: DBNull (exactly like the normal connection)
    public override object? ExecuteScalar()
    {
        var reply = Run("scalar");
        return reply.NoRow ? null : RemoteValue.FromJson(reply.Scalar) ?? DBNull.Value;
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        var reply = Run("reader");
        return new RemoteDataReader(reply, behavior.HasFlag(CommandBehavior.CloseConnection) ? OpenConnection() : null);
    }
}

public sealed class RemoteDbParameter : DbParameter
{
    public override DbType DbType { get; set; } = DbType.String;
    public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;
    public override bool IsNullable { get; set; }
    [AllowNull]
    public override string ParameterName { get; set; } = "";
    public override int Size { get; set; }
    [AllowNull]
    public override string SourceColumn { get; set; } = "";
    public override bool SourceColumnNullMapping { get; set; }
    public override object? Value { get; set; }
    public override void ResetDbType() => DbType = DbType.String;
}

public sealed class RemoteDbParameterCollection : DbParameterCollection
{
    private readonly List<RemoteDbParameter> _items = new();

    public override int Count => _items.Count;
    public override object SyncRoot => ((ICollection)_items).SyncRoot;

    public override int Add(object value)
    {
        _items.Add(Cast(value));
        return _items.Count - 1;
    }

    public override void AddRange(Array values)
    {
        foreach (var v in values) Add(v!);
    }

    public override void Clear() => _items.Clear();
    public override bool Contains(object value) => value is RemoteDbParameter p && _items.Contains(p);
    public override bool Contains(string value) => IndexOf(value) >= 0;
    public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
    public override IEnumerator GetEnumerator() => _items.GetEnumerator();
    protected override DbParameter GetParameter(int index) => _items[index];
    protected override DbParameter GetParameter(string parameterName) => _items[IndexOrThrow(parameterName)];
    public override int IndexOf(object value) => value is RemoteDbParameter p ? _items.IndexOf(p) : -1;
    public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);
    public override void Insert(int index, object value) => _items.Insert(index, Cast(value));
    public override void Remove(object value) => _items.Remove(Cast(value));
    public override void RemoveAt(int index) => _items.RemoveAt(index);
    public override void RemoveAt(string parameterName) => _items.RemoveAt(IndexOrThrow(parameterName));
    protected override void SetParameter(int index, DbParameter value) => _items[index] = Cast(value);
    protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOrThrow(parameterName)] = Cast(value);

    internal List<SqlParam> ToWire()
        => _items.Select(p => new SqlParam(p.ParameterName, RemoteValue.ToJson(SqliteValues.ToStorage(p.Value, p.DbType)))).ToList();

    private int IndexOrThrow(string name)
    {
        var i = IndexOf(name);
        return i >= 0 ? i : throw new IndexOutOfRangeException($"A parameter called '{name}' was not found.");
    }

    private static RemoteDbParameter Cast(object value)
        => value as RemoteDbParameter ?? throw new InvalidCastException("Only parameters made by this command can be added.");
}

// How .NET values are stored in SQLite: the same rules as the normal connection (Microsoft.Data.Sqlite),
// so a value saved from a connected PC is stored exactly as it would be on the main PC.
public static class SqliteValues
{
    public static object? ToStorage(object? value, DbType dbType = DbType.String)
    {
        switch (value)
        {
            case null:
            case DBNull:
                return null;
            case string s:
                return s;
            case byte[] b:
                return b;
            case bool b:
                return b ? 1L : 0L;
            case Enum e:
                return Convert.ToInt64(e, CultureInfo.InvariantCulture);
            case char c:
                return c.ToString();
            case sbyte or byte or short or ushort or int or uint or long:
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            case ulong u:
                return unchecked((long)u);
            case float f:
                return (double)f;
            case double d:
                return d;
            case decimal m:
                return m.ToString("0.0###########################", CultureInfo.InvariantCulture);
            case DateTime dt:
                return dt.ToString(@"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFF", CultureInfo.InvariantCulture);
            case DateTimeOffset dto:
                return dto.ToString(@"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);
            case DateOnly d:
                return d.ToString(@"yyyy\-MM\-dd", CultureInfo.InvariantCulture);
            case TimeOnly t:
                return t.Ticks % 10_000_000 == 0
                    ? t.ToString(@"HH\:mm\:ss", CultureInfo.InvariantCulture)
                    : t.ToString(@"HH\:mm\:ss\.fffffff", CultureInfo.InvariantCulture);
            case TimeSpan ts:
                return ts.ToString(@"d\.hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture);
            case Guid g:
                return g.ToByteArray();
            default:
                throw new InvalidOperationException($"No mapping exists from object type {value.GetType().FullName} to a known managed provider native type.");
        }
    }
}

// The rows the server sent back, read like a normal reader
public sealed class RemoteDataReader : DbDataReader
{
    private readonly List<ResultSet> _sets;
    private readonly int _affected;
    private readonly RemoteDbConnection? _closeWithReader;
    private int _set;
    private int _row = -1;
    private object?[]? _values;
    private bool _closed;

    internal RemoteDataReader(ExecReply reply, RemoteDbConnection? closeWithReader)
    {
        _sets = reply.Sets ?? new List<ResultSet>();
        _affected = reply.Affected;
        _closeWithReader = closeWithReader;
    }

    private ResultSet? Current => _set < _sets.Count ? _sets[_set] : null;

    public override int FieldCount => Current?.Columns.Count ?? 0;
    public override bool HasRows => Current is { Rows.Count: > 0 };
    public override bool IsClosed => _closed;
    public override int RecordsAffected => _affected;
    public override int Depth => 0;
    public override object this[int ordinal] => GetValue(ordinal);
    public override object this[string name] => GetValue(GetOrdinal(name));

    public override bool Read()
    {
        var set = Current;
        if (set == null || _row + 1 >= set.Rows.Count)
        {
            if (set != null) _row = set.Rows.Count;
            _values = null;
            return false;
        }
        _row++;
        _values = set.Rows[_row].Select(RemoteValue.FromJson).ToArray();
        return true;
    }

    public override bool NextResult()
    {
        _set++;
        _row = -1;
        _values = null;
        return Current != null;
    }

    public override void Close()
    {
        if (_closed) return;
        _closed = true;
        _closeWithReader?.Close();
    }

    private object? Raw(int ordinal)
    {
        if (_values == null) throw new InvalidOperationException("No data exists for the row/column.");
        if (ordinal < 0 || ordinal >= _values.Length) throw new IndexOutOfRangeException($"Column {ordinal} does not exist.");
        return _values[ordinal];
    }

    // Before the first row: the first row's value (as SQLite does), or the column's declared type when empty
    private object? Peek(int ordinal)
    {
        if (_values != null) return Raw(ordinal);
        var set = Current;
        return set is { Rows.Count: > 0 } ? RemoteValue.FromJson(set.Rows[0][ordinal]) : null;
    }

    public override string GetName(int ordinal) => Current!.Columns[ordinal];

    public override int GetOrdinal(string name)
    {
        var columns = Current?.Columns ?? new List<string>();
        var i = columns.IndexOf(name);
        if (i < 0) i = columns.FindIndex(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : throw new ArgumentOutOfRangeException(nameof(name), name, "No column with that name.");
    }

    public override string GetDataTypeName(int ordinal)
    {
        var declared = Current?.Types[ordinal];
        if (!string.IsNullOrEmpty(declared)) return declared;
        return Peek(ordinal) switch { long => "INTEGER", double => "REAL", byte[] => "BLOB", null => "BLOB", _ => "TEXT" };
    }

    public override Type GetFieldType(int ordinal)
    {
        var value = Peek(ordinal);
        if (value != null) return value.GetType();

        var declared = (Current?.Types[ordinal] ?? "").ToUpperInvariant();
        if (declared.Contains("INT")) return typeof(long);
        if (declared.Contains("CHAR") || declared.Contains("CLOB") || declared.Contains("TEXT")) return typeof(string);
        if (declared.Contains("BLOB")) return typeof(byte[]);
        if (declared.Contains("REAL") || declared.Contains("FLOA") || declared.Contains("DOUB")) return typeof(double);
        return declared.Length == 0 ? typeof(byte[]) : typeof(double);
    }

    public override object GetValue(int ordinal) => Raw(ordinal) ?? DBNull.Value;

    public override int GetValues(object[] values)
    {
        var n = Math.Min(values.Length, FieldCount);
        for (var i = 0; i < n; i++) values[i] = GetValue(i);
        return n;
    }

    public override bool IsDBNull(int ordinal) => Raw(ordinal) == null;

    public override bool GetBoolean(int ordinal) => GetInt64(ordinal) != 0;
    public override byte GetByte(int ordinal) => checked((byte)GetInt64(ordinal));
    public override short GetInt16(int ordinal) => checked((short)GetInt64(ordinal));
    public override int GetInt32(int ordinal) => checked((int)GetInt64(ordinal));

    public override long GetInt64(int ordinal) => NotNull(ordinal) switch
    {
        long l => l,
        double d => (long)d,
        string s => long.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture),
        var v => Convert.ToInt64(v, CultureInfo.InvariantCulture)
    };

    public override double GetDouble(int ordinal) => NotNull(ordinal) switch
    {
        double d => d,
        long l => l,
        string s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture),
        var v => Convert.ToDouble(v, CultureInfo.InvariantCulture)
    };

    public override float GetFloat(int ordinal) => (float)GetDouble(ordinal);

    public override decimal GetDecimal(int ordinal) => NotNull(ordinal) switch
    {
        string s => decimal.Parse(s, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture),
        long l => l,
        double d => (decimal)d,
        var v => Convert.ToDecimal(v, CultureInfo.InvariantCulture)
    };

    public override string GetString(int ordinal) => NotNull(ordinal) switch
    {
        string s => s,
        byte[] b => Encoding.UTF8.GetString(b),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        var v => Convert.ToString(v, CultureInfo.InvariantCulture)!
    };

    public override char GetChar(int ordinal) => NotNull(ordinal) switch
    {
        string { Length: > 0 } s => s[0],
        long l => (char)l,
        var v => throw new InvalidCastException($"Cannot read a character from {v.GetType().Name}.")
    };

    public override DateTime GetDateTime(int ordinal) => NotNull(ordinal) switch
    {
        string s => DateTime.Parse(s, CultureInfo.InvariantCulture),
        double julian => DateTime.FromOADate(julian - 2415018.5),
        long unix => DateTime.UnixEpoch.AddSeconds(unix),
        var v => throw new InvalidCastException($"Cannot read a date from {v.GetType().Name}.")
    };

    public override Guid GetGuid(int ordinal) => NotNull(ordinal) switch
    {
        byte[] { Length: 16 } b => new Guid(b),
        string s => Guid.Parse(s),
        var v => throw new InvalidCastException($"Cannot read a Guid from {v.GetType().Name}.")
    };

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
    {
        var bytes = NotNull(ordinal) as byte[] ?? Encoding.UTF8.GetBytes(GetString(ordinal));
        if (buffer == null) return bytes.Length;
        var n = (int)Math.Max(0, Math.Min(length, bytes.Length - dataOffset));
        Array.Copy(bytes, dataOffset, buffer, bufferOffset, n);
        return n;
    }

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
    {
        var text = GetString(ordinal);
        if (buffer == null) return text.Length;
        var n = (int)Math.Max(0, Math.Min(length, text.Length - dataOffset));
        text.CopyTo((int)dataOffset, buffer, bufferOffset, n);
        return n;
    }

    public override T GetFieldValue<T>(int ordinal)
    {
        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        if (IsDBNull(ordinal))
        {
            if (!typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) != null) return default!;
            throw new InvalidCastException("The value is empty (NULL).");
        }

        object value =
            target == typeof(long) ? GetInt64(ordinal) :
            target == typeof(int) ? GetInt32(ordinal) :
            target == typeof(short) ? GetInt16(ordinal) :
            target == typeof(byte) ? GetByte(ordinal) :
            target == typeof(bool) ? GetBoolean(ordinal) :
            target == typeof(double) ? GetDouble(ordinal) :
            target == typeof(float) ? GetFloat(ordinal) :
            target == typeof(decimal) ? GetDecimal(ordinal) :
            target == typeof(string) ? GetString(ordinal) :
            target == typeof(DateTime) ? GetDateTime(ordinal) :
            target == typeof(Guid) ? GetGuid(ordinal) :
            target == typeof(char) ? GetChar(ordinal) :
            GetValue(ordinal);
        return (T)value;
    }

    public override IEnumerator GetEnumerator() => new DbEnumerator(this, closeReader: false);

    private object NotNull(int ordinal)
        => Raw(ordinal) ?? throw new InvalidCastException("The value is empty (NULL).");
}
