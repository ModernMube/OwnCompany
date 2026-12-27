using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using OwnCompany.Core;

namespace OwnCompany.Worker.Storage;

/// <summary>Not allowed to be remembered or forgotten like that. The message is for the owner.</summary>
public class MemoryRefusedException : Exception
{
    public MemoryRefusedException(string message) : base(message) { }
}

/// <summary>
/// What the company remembers, on three levels. Who asks matters: isOwner is only true where the owner did it with their own hands,
/// in the app or with a command, and an agent can't get past that whatever it was told. Texts never change, a new version
/// takes the place of the old one, and triggers in the database watch over that too.
/// </summary>
public class MemoryStore
{
    public const int KeepAfter = 5;
    private const int _shortDays = 14;
    private const int _archiveDays = 30;
    private const int _longest = 500;
    private const int _longestGuide = 4000;
    private const int _coreRoom = 2000;
    private const int _promptRoom = 2000;
    private const string _uses = "(SELECT COUNT(*) FROM MemoryUses u WHERE u.MemoryId=m.Id AND u.At > $month)";
    private const string _columns = $"m.Id, m.Level, m.Scope, m.Kind, m.Text, m.Author, m.Created, m.ExpiresAt, {_uses}, m.ArchivedAt, m.Replaces";
    private const string _alive = "m.ArchivedAt IS NULL AND (m.ExpiresAt IS NULL OR m.ExpiresAt > $now)";
    private static readonly HashSet<string> _tooCommon = new HashSet<string>
    {
        "hogy", "vagy", "mert", "nekem", "neki", "amit", "legyen", "kérek", "kérem",
        "about", "that", "with", "this", "from", "have", "task", "please"
    };
    private readonly CompanyDb _db;

    public MemoryStore(CompanyDb db) { _db = db; }

    /// <summary>All of it, the archived ones only if asked for.</summary>
    public List<MemoryEntry> All(bool withArchived = false) => _find(withArchived ? "1=1" : _alive, "m.Level, m.Id DESC");

    public MemoryEntry? Get(long id) => _find($"m.Id=$id AND {_alive}", "m.Id", ("$id", id)).FirstOrDefault();

    /// <summary>Remembers it, or gives back the one that already says the same.</summary>
    public MemoryEntry Add(MemoryEdit edit, string author, bool isOwner)
    {
        string _text = _checked(edit, isOwner);
        return Get(_db.InTransaction(s => AddIn(s, edit with { Text = _text }, author)))!;
    }

    internal long AddIn(DbSession s, MemoryEdit edit, string author)
    {
        List<long> _same = s.Query($"SELECT m.Id FROM Memory m WHERE m.Text=$text AND m.Scope=$scope AND {_alive}", r => r.GetInt64(0),
            ("$text", edit.Text), ("$scope", edit.Scope), ("$now", DateTime.UtcNow));
        if (_same.Count > 0) return _same[0];
        if (edit.Kind != MemoryKind.Guide) return _put(s, edit, author, null);
        List<long> _old = s.Query("SELECT Id FROM Memory WHERE Kind='Guide' AND Scope=$scope AND ArchivedAt IS NULL", r => r.GetInt64(0), ("$scope", edit.Scope));
        return _put(s, edit, author, _old.Count == 0 ? null : _old[0]);
    }

    /// <summary>A guide only gets in when the owner accepts it, better to know before that if it couldn't.</summary>
    public void CheckGuide(string scope, string text)
    {
        try { _checked(new MemoryEdit(MemoryLevel.LongTerm, scope, MemoryKind.Guide, text), true); }
        catch (MemoryRefusedException ex) { throw new Agents.AgentFailedException(ex.Message); }
    }

    /// <summary>A new version in place of the old one. The level stays what it was.</summary>
    public MemoryEntry Change(long id, MemoryEdit edit, string author, bool isOwner)
    {
        MemoryEntry _old = _there(id);
        MemoryEdit _new = edit with { Level = _old.Level };
        string _text = _checked(_new, isOwner, id);
        if (_old.Text == _text && _old.Scope == edit.Scope && _old.Kind == edit.Kind) return _old;
        return Get(_db.InTransaction(s => _put(s, _new with { Text = _text }, author, id)))!;
    }

    /// <summary>Into the archive. An agent can only let go of what would go by itself anyway.</summary>
    public void Forget(long id, bool isOwner)
    {
        MemoryEntry _entry = _there(id);
        if (!isOwner && _entry.Level != MemoryLevel.ShortTerm) throw new MemoryRefusedException(string.Format(Texts.MemoryNeedsYes, id));
        _db.Exec("UPDATE Memory SET ArchivedAt=$now WHERE Id=$id AND ArchivedAt IS NULL", ("$now", DateTime.UtcNow), ("$id", id));
    }

    /// <summary>The owner wants it to stay for good.</summary>
    public MemoryEntry Keep(long id)
    {
        _there(id);
        _db.Exec("UPDATE Memory SET Level='LongTerm', ExpiresAt=NULL WHERE Id=$id AND Level='ShortTerm'", ("$id", id));
        return _there(id);
    }

    /// <summary>Back from the archive, unless there's a newer version of it.</summary>
    public void Restore(long id)
    {
        int _count = _db.Exec("""
            UPDATE Memory SET ArchivedAt=NULL, ExpiresAt=CASE WHEN Level='ShortTerm' THEN $ends END WHERE Id=$id AND ArchivedAt IS NOT NULL
            AND NOT EXISTS (SELECT 1 FROM Memory n WHERE n.Replaces=$id)
            AND NOT (Kind='Guide' AND EXISTS (SELECT 1 FROM Memory g WHERE g.Kind='Guide' AND g.Scope=Memory.Scope AND g.ArchivedAt IS NULL))
            """, ("$ends", _shortEnds()), ("$id", id));
        if (_count == 0) throw new MemoryRefusedException(Texts.MemoryHasNewer);
    }

    /// <summary>Puts away what ran out, and deletes what's been in the archive for a month. Old versions of the rules stay.</summary>
    public void Clean()
    {
        DateTime _limit = DateTime.UtcNow.AddDays(-_archiveDays);
        _db.Exec("UPDATE Memory SET ArchivedAt=$now WHERE ArchivedAt IS NULL AND ExpiresAt <= $now", ("$now", DateTime.UtcNow));
        _db.Exec("DELETE FROM Memory WHERE Level<>'Core' AND ArchivedAt < $limit", ("$limit", _limit));
        _db.Exec("DELETE FROM MemoryUses WHERE At < $limit OR MemoryId NOT IN (SELECT Id FROM Memory)", ("$limit", _limit));
    }

    /// <summary>The owner's rules for this colleague, one in a line. Empty if there are none.</summary>
    public string RulesFor(string agent)
    {
        List<MemoryEntry> _rules = _find($"m.Level='Core' AND m.Scope IN ('global', $agent) AND {_alive}", "m.Id", ("$agent", agent));
        return string.Join("\n", _rules.Select(m => "- " + m.Text));
    }

    /// <summary>How the owner writes, for the one who writes in their name.</summary>
    public MemoryEntry? GuideOf(string scope)
        => _find($"m.Kind='Guide' AND m.Scope=$scope AND {_alive}", "m.Id", ("$scope", scope)).FirstOrDefault();

    /// <summary>
    /// What's worth knowing for this task: what the search finds, the colleague's own notes and the owner's habits, and the latest few.
    /// Only a find counts as use, everything else would be here anyway.
    /// </summary>
    public List<MemoryEntry> For(string agent, long workItemId)
    {
        List<string> _task = _db.Query("SELECT Title || ' ' || Details FROM WorkItems WHERE Id=$id OR Id=(SELECT ParentId FROM WorkItems WHERE Id=$id)",
            r => r.GetString(0), ("$id", workItemId));
        List<MemoryEntry> _found = _search(agent, string.Join("\n", _task), 6);
        _db.InTransaction(s =>
        {
            foreach (MemoryEntry _entry in _found.Where(m => m.Level == MemoryLevel.ShortTerm))
            {
                int _count = s.Exec("INSERT OR IGNORE INTO MemoryUses(MemoryId, WorkItemId, At) VALUES($id, $work, $now)",
                    ("$id", _entry.Id), ("$work", workItemId), ("$now", DateTime.UtcNow));
                if (_count > 0) s.Exec("UPDATE Memory SET ExpiresAt=$ends WHERE Id=$id", ("$ends", _shortEnds()), ("$id", _entry.Id));
            }
            return true;
        });

        List<MemoryEntry> _own = _find($"m.Level='LongTerm' AND m.Kind<>'Guide' AND (m.Scope=$agent OR m.Scope='global' AND m.Kind<>'Fact') AND {_alive}",
            "m.Id DESC LIMIT 12", ("$agent", agent));
        List<MemoryEntry> _fresh = _find($"m.Level='ShortTerm' AND m.Scope IN ('global', $agent) AND {_alive}", "m.Id DESC LIMIT 3", ("$agent", agent));

        List<MemoryEntry> _all = new List<MemoryEntry>();
        int _room = _promptRoom;
        foreach (MemoryEntry _entry in _found.Concat(_own).Concat(_fresh).DistinctBy(m => m.Id))
        {
            _room -= _entry.Text.Length;
            if (_room < 0) break;
            _all.Add(_entry);
        }
        return _all.OrderBy(m => m.Id).ToList();
    }

    /// <summary>For Szintia, who may be asked about any of it.</summary>
    public List<MemoryEntry> Search(string text) => _search(null, text, 10);

    private List<MemoryEntry> _search(string? agent, string text, int count)
    {
        string _words = _query(text);
        if (_words == "") return new List<MemoryEntry>();
        return _db.Query($"""
            SELECT {_columns} FROM MemoryIndex x JOIN Memory m ON m.Id=x.rowid
            WHERE MemoryIndex MATCH $words AND ($agent IS NULL OR m.Level<>'Core' AND m.Scope IN ('global', $agent)) AND m.Kind<>'Guide' AND {_alive}
            ORDER BY bm25(MemoryIndex) LIMIT $count
            """, _read, ("$words", _words), ("$agent", agent), ("$count", count), ("$now", DateTime.UtcNow), ("$month", _monthAgo()));
    }

    /// <summary>Hungarian words change at their end, so the search only goes by their beginning.</summary>
    private static string _query(string text)
    {
        HashSet<string> _starts = new HashSet<string>();
        foreach (Match _word in Regex.Matches(text.ToLowerInvariant(), @"\p{L}[\p{L}\p{M}\p{N}]{3,}"))
        {
            if (_tooCommon.Contains(_word.Value)) continue;
            _starts.Add(_word.Value[..Math.Max(4, _word.Length - 3)]);
            if (_starts.Count == 40) break;
        }
        return string.Join(" OR ", _starts.Select(w => $"\"{w}\"*"));
    }

    private long _put(DbSession s, MemoryEdit edit, string author, long? replaces)
    {
        if (replaces != null)
        {
            int _count = s.Exec("UPDATE Memory SET ArchivedAt=$now WHERE Id=$id AND ArchivedAt IS NULL", ("$now", DateTime.UtcNow), ("$id", replaces));
            if (_count == 0) throw new MemoryRefusedException(Texts.MemoryGone);
        }
        return s.Query("""
            INSERT INTO Memory(Level, Scope, Kind, Text, Author, Created, ExpiresAt, Replaces)
            VALUES($level, $scope, $kind, $text, $author, $now, $ends, $replaces) RETURNING Id
            """, r => r.GetInt64(0),
            ("$level", edit.Level), ("$scope", edit.Scope), ("$kind", edit.Kind), ("$text", edit.Text), ("$author", author), ("$now", DateTime.UtcNow),
            ("$ends", edit.Level == MemoryLevel.ShortTerm ? _shortEnds() : null), ("$replaces", replaces)).Single();
    }

    /// <summary>The text as it can be stored. Throws if it can't, replaced is the one it would take the place of.</summary>
    private string _checked(MemoryEdit edit, bool isOwner, long? replaced = null)
    {
        string _text = edit.Text.Trim();
        if (!isOwner && (edit.Level == MemoryLevel.Core || edit.Kind == MemoryKind.Guide)) throw new MemoryRefusedException(Texts.MemoryOwnerOnly);
        if (edit.Scope != MemoryEntry.Global && Agents.StaffList.All.All(m => m.Id != edit.Scope)) throw new MemoryRefusedException(Texts.MemoryNobody);
        if (_text == "") throw new MemoryRefusedException(Texts.MemoryEmpty);
        int _limit = edit.Kind == MemoryKind.Guide ? _longestGuide : _longest;
        if (_text.Length > _limit) throw new MemoryRefusedException(string.Format(Texts.MemoryTooLong, _limit));
        if (SecretText.IsIn(_text)) throw new MemoryRefusedException(Texts.MemorySecret);
        if (edit.Level != MemoryLevel.Core) return _text;
        int _taken = All().Where(m => m.Level == MemoryLevel.Core && m.Id != replaced).Sum(m => m.Text.Length);
        if (_taken + _text.Length > _coreRoom) throw new MemoryRefusedException(string.Format(Texts.CoreFull, _coreRoom));
        return _text;
    }

    private MemoryEntry _there(long id) => Get(id) ?? throw new MemoryRefusedException(Texts.MemoryGone);

    private static DateTime _shortEnds() => DateTime.UtcNow.AddDays(_shortDays);
    private static DateTime _monthAgo() => DateTime.UtcNow.AddDays(-_archiveDays);

    private List<MemoryEntry> _find(string where, string order, params (string name, object? value)[] args)
        => _db.Query($"SELECT {_columns} FROM Memory m WHERE {where} ORDER BY {order}", _read,
            args.Append(("$now", DateTime.UtcNow)).Append(("$month", _monthAgo())).ToArray());

    private static MemoryEntry _read(SqliteDataReader r) => new MemoryEntry(
        r.GetInt64(0),
        Enum.Parse<MemoryLevel>(r.GetString(1)),
        r.GetString(2),
        Enum.Parse<MemoryKind>(r.GetString(3)),
        r.GetString(4),
        r.GetString(5),
        Core.Db.ReadUtc(r, 6),
        r.IsDBNull(7) ? null : Core.Db.ReadUtc(r, 7),
        r.GetInt32(8),
        r.IsDBNull(9) ? null : Core.Db.ReadUtc(r, 9),
        r.IsDBNull(10) ? null : r.GetInt64(10));
}
