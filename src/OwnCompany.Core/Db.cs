using System.Globalization;
using Microsoft.Data.Sqlite;

namespace OwnCompany.Core;

/// <summary>Thin SQLite helper, no ORM. Dates go in and come out as UTC.</summary>
public class Db
{
    private readonly string _connectionString;

    /// <summary>Opens (or creates) the file and runs the schema, which has to be re-runnable.</summary>
    public Db(string path, string schema)
    {
        string _fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_fullPath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = _fullPath, ForeignKeys = true }.ToString();

        using (SqliteConnection _con = _open())
        using (SqliteCommand _cmd = _con.CreateCommand())
        {
            _cmd.CommandText = "PRAGMA journal_mode=WAL;" + schema;
            _cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Runs the whole sql in one transaction, returns the affected row count.</summary>
    public int Exec(string sql, params (string name, object? value)[] args) => InTransaction(s => s.Exec(sql, args));

    /// <summary>Reads rows. Also fine for INSERT/UPDATE ... RETURNING.</summary>
    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string name, object? value)[] args)
        => InTransaction(s => s.Query(sql, map, args));

    /// <summary>Several steps, all or nothing. The write lock is taken right at the start.</summary>
    public T InTransaction<T>(Func<DbSession, T> work)
    {
        using (SqliteConnection _con = _open())
        using (SqliteTransaction _tx = _con.BeginTransaction())
        {
            T _result = work(new DbSession(_con, _tx));
            _tx.Commit();
            return _result;
        }
    }

    public long Count(string sql, params (string name, object? value)[] args)
        => Query(sql, r => r.IsDBNull(0) ? 0 : r.GetInt64(0), args).FirstOrDefault();

    public static DateTime ReadUtc(SqliteDataReader reader, int column)
        => DateTime.Parse(reader.GetString(column), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);

    private SqliteConnection _open()
    {
        SqliteConnection _con = new SqliteConnection(_connectionString);
        _con.Open();
        return _con;
    }
}
