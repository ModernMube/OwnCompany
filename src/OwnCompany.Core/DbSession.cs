using System.Globalization;
using Microsoft.Data.Sqlite;

namespace OwnCompany.Core;

/// <summary>What you can do inside one transaction.</summary>
public class DbSession
{
    private const string _dateFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    private readonly SqliteConnection _con;
    private readonly SqliteTransaction _tx;

    internal DbSession(SqliteConnection con, SqliteTransaction tx)
    {
        _con = con;
        _tx = tx;
    }

    public int Exec(string sql, params (string name, object? value)[] args)
    {
        using (SqliteCommand _cmd = _command(sql, args)) return _cmd.ExecuteNonQuery();
    }

    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string name, object? value)[] args)
    {
        List<T> _rows = new List<T>();
        using (SqliteCommand _cmd = _command(sql, args))
        using (SqliteDataReader _reader = _cmd.ExecuteReader())
        {
            while (_reader.Read()) _rows.Add(map(_reader));
        }
        return _rows;
    }

    public long Count(string sql, params (string name, object? value)[] args)
        => Query(sql, r => r.IsDBNull(0) ? 0 : r.GetInt64(0), args).FirstOrDefault();

    private SqliteCommand _command(string sql, (string name, object? value)[] args)
    {
        SqliteCommand _cmd = _con.CreateCommand();
        _cmd.Transaction = _tx;
        _cmd.CommandText = sql;
        foreach ((string name, object? value) in args)
        {
            object? _value = value switch
            {
                DateTime d => d.ToUniversalTime().ToString(_dateFormat, CultureInfo.InvariantCulture),
                Enum e => e.ToString(),
                _ => value
            };
            _cmd.Parameters.AddWithValue(name, _value ?? DBNull.Value);
        }
        return _cmd;
    }
}
