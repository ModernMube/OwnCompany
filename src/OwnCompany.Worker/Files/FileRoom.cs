using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Files;

/// <summary>
/// Everything that happens to the files themselves: handing in, archiving, getting back. It's plain program code, no agent decides
/// about a copy or a delete, and nothing is deleted before another copy of it proved to be good, unless the owner says so.
/// </summary>
public class FileRoom
{
    private readonly CompanyDb _db;
    private readonly Registry _registry;
    private readonly DailyFolder _daily;
    private readonly NasLink _nas;
    private readonly OwnerChat _chat;
    private readonly OwnerTime _time;
    private readonly AuditLog _audit;
    private readonly WorkerOptions _options;
    private readonly ILogger<FileRoom> _log;
    private readonly SemaphoreSlim _door = new SemaphoreSlim(1);
    private Dictionary<string, NasFile> _lastLook = new Dictionary<string, NasFile>();

    public FileRoom(CompanyDb db, Registry registry, DailyFolder daily, NasLink nas, OwnerChat chat, OwnerTime time, AuditLog audit,
        WorkerOptions options, ILogger<FileRoom> log)
    {
        _db = db;
        _registry = registry;
        _daily = daily;
        _nas = nas;
        _chat = chat;
        _time = time;
        _audit = audit;
        _options = options;
        _log = log;
    }

    /// <summary>A file from the owner, through the app. One that comes for a task needs no sorting, it's clear what it's here for.</summary>
    public async Task<TakenFile> TakeIn(Stream content, string name, bool forTask, CancellationToken token)
    {
        string _temp = _daily.Unfinished();
        try
        {
            using (FileStream _file = new FileStream(_temp, FileMode.CreateNew)) await content.CopyToAsync(_file, token);
            TakenFile _taken = _register(_temp, name, Texts.FromOwner, forTask ? LetterKind.Task : null);
            if (!forTask) _registry.Pack();
            return _taken;
        }
        finally
        {
            DailyFolder.Remove(_temp);
        }
    }

    /// <summary>Writes out what was accepted since. If we crashed in between, the next round makes up for it.</summary>
    public void WriteOutgoing()
    {
        lock (_daily)
        {
            foreach (Document _made in _registry.ToWrite())
            {
                byte[]? _mail = _registry.SentMail(_made.Entry.Id);
                string _path = _daily.FreePath(DailyFolder.NameOf(_made.Entry.No, _made.Entry.Subject) + (_mail == null ? ".txt" : ".eml"));
                if (_mail == null) File.WriteAllText(_path, _made.Text);
                else File.WriteAllBytes(_path, _mail);
                DailyFolder.Protect(_path);
                _registry.SetFile(_made.Entry.Id, _path, DailyFolder.HashOf(_path));
            }
        }
    }

    /// <summary>
    /// Empties the sendbox. A file has to look the same as at the last look, before that it may still be on its way there.
    /// One bad file doesn't hold up the others.
    /// </summary>
    public void PickUp(NasSession nas)
    {
        Dictionary<string, NasFile> _now = new Dictionary<string, NasFile>();
        _pickUp(nas, NasLink.Sendbox, _now);
        _lastLook = _now;
        _registry.Pack();
    }

    /// <summary>
    /// Takes over to the NAS what was closed a day ago, then deletes it here. Not if somebody has touched it since the copy was made.
    /// </summary>
    public void PutAway(NasSession nas)
    {
        NasException? _trouble = null;
        foreach (RegistryEntry _entry in _registry.ToArchive(DateTime.UtcNow.AddHours(-_options.ArchiveHours)))
        {
            _door.Wait();
            try
            {
                if (_registry.Read(_entry.Id) != null) _putAway(nas, _entry);
            }
            catch (NasException ex) when (nas.IsAlive)
            {
                _trouble = ex;
            }
            finally
            {
                _door.Release();
            }
        }
        foreach (RegistryEntry _entry in _registry.ToClear())
        {
            if (File.Exists(_entry.Path) && DailyFolder.HashOf(_entry.Path) != _entry.Hash) continue;
            DailyFolder.Remove(_entry.Path!);
            _registry.SetFile(_entry.Id, null, _entry.Hash);
        }
        if (_trouble != null) throw _trouble;
    }

    /// <summary>Puts a copy of an archived document into today's folder. One that never left the machine is just shown.</summary>
    public async Task<FetchedCopy> Fetch(RegistryEntry entry)
    {
        await _door.WaitAsync();
        string _temp = _daily.Unfinished();
        try
        {
            if (File.Exists(entry.Path)) return new FetchedCopy(entry.Path, null);
            List<string> _copies = _db.Query("SELECT Path FROM Copies WHERE RegistryId=$id AND WorkItemId IS NULL", r => r.GetString(0), ("$id", entry.Id));
            string? _here = _copies.FirstOrDefault(File.Exists);
            if (_here != null)
            {
                _db.Exec("UPDATE Copies SET At=$now WHERE Path=$path", ("$now", DateTime.UtcNow), ("$path", _here));
                return new FetchedCopy(_here, null);
            }
            if (entry.ArchivePath == null) return new FetchedCopy(null, Texts.NoFile);
            if (!_nas.IsSet) return new FetchedCopy(null, Texts.NasNotSet);

            using (NasSession _session = await _nas.Enter()) await Task.Run(() => _session.Download(entry.ArchivePath, _temp));
            string _hash = DailyFolder.HashOf(_temp);
            if (_hash != entry.Hash) _audit.Write("archive", "differs_from_registered", null, entry.No);
            string _path = _daily.FreePath(entry.ArchivePath[(entry.ArchivePath.LastIndexOf('/') + 1)..]);
            _db.Exec("INSERT INTO Copies(RegistryId, Path, Hash, At) VALUES($id, $path, $hash, $now)",
                ("$id", entry.Id), ("$path", _path), ("$hash", _hash), ("$now", DateTime.UtcNow));
            File.Move(_temp, _path);
            _audit.Write("archive", "fetched", null, entry.No);
            return new FetchedCopy(_path, null);
        }
        catch (Exception ex) when (ex is NasException or IOException)
        {
            return new FetchedCopy(null, ex.Message);
        }
        finally
        {
            DailyFolder.Remove(_temp);
            _door.Release();
        }
    }

    /// <summary>
    /// Takes a document out of the registry together with every copy of its file, on the NAS too. All or nothing, so without the NAS an
    /// archived one stays. Returns why it can't go, or null.
    /// </summary>
    public async Task<string?> Discard(long id)
    {
        await _door.WaitAsync();
        try
        {
            if (_registry.Read(id)?.Entry is not { } _entry) return null;
            List<(string path, string hash, bool isAsked)> _copies = _db.Query("""
                SELECT Path, Hash, EXISTS(SELECT 1 FROM WorkItems w WHERE w.Id=Copies.WorkItemId AND w.Status='InOffice') FROM Copies WHERE RegistryId=$id
                """, r => (r.GetString(0), r.GetString(1), r.GetBoolean(2)), ("$id", id));
            foreach ((string path, string hash, bool isAsked) in _copies)
                if (isAsked || File.Exists(path) && DailyFolder.HashOf(path) != hash) return string.Format(Texts.CopyInTheWay, path);
            if (_entry.ArchivePath != null && !_nas.IsSet) return Texts.NasNotSet;

            using (NasSession? _session = _entry.ArchivePath == null ? null : await _nas.Enter())
            {
                string? _problem = await Task.Run(() =>
                {
                    lock (_daily) return _registry.Remove(id, e =>
                    {
                        if (e.ArchivePath != null && _session!.Exists(e.ArchivePath)) _session.Delete(e.ArchivePath, false);
                        foreach ((string path, _, _) in _copies) DailyFolder.Remove(path);
                        if (e.Path != null) DailyFolder.Remove(e.Path);
                    });
                });
                if (_problem == null) _audit.Write(Staff.Owner, "document_removed", null, _entry.No);
                return _problem;
            }
        }
        catch (Exception ex) when (ex is NasException or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
        finally
        {
            _door.Release();
        }
    }

    /// <summary>A copy goes after a day, the original is in the archive. If the owner worked on it, they get to decide.</summary>
    public void CleanCopies()
    {
        List<(long id, string path, string hash, string no)> _old = _db.Query("""
            SELECT c.Id, c.Path, c.Hash, r.No FROM Copies c JOIN Registry r ON r.Id=c.RegistryId WHERE c.At<=$limit AND c.WorkItemId IS NULL
            """, r => (r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)), ("$limit", DateTime.UtcNow.AddHours(-_options.ArchiveHours)));
        foreach ((long id, string path, string hash, string no) in _old)
        {
            if (File.Exists(path) && DailyFolder.HashOf(path) != hash)
            {
                string _title = string.Format(Texts.CopyChanged, Path.GetFileName(path));
                NewWork _question = new NewWork(_title, path, "copy", id.ToString()) { Assignee = Staff.Brigi };
                _db.InTransaction(s =>
                {
                    WorkItem _asked = WorkStore.AskOwner(s, _question, string.Format(Texts.CopyQuestion, no, path));
                    return s.Exec("UPDATE Copies SET WorkItemId=$work WHERE Id=$id", ("$work", _asked.Id), ("$id", id));
                });
                continue;
            }
            DailyFolder.Remove(path);
            _db.Exec("DELETE FROM Copies WHERE Id=$id", ("$id", id));
        }
    }

    /// <summary>
    /// The owner's word on a changed copy: it's either a new document or it can go. The old number is taken off its name, it gets its own.
    /// False if it's been settled already.
    /// </summary>
    public bool SettleCopy(long workId, bool keep)
    {
        string? _path = _db.Query("SELECT Path FROM Copies WHERE WorkItemId=$id", r => r.GetString(0), ("$id", workId)).FirstOrDefault();
        if (_path == null || !_db.InTransaction(s => WorkStore.GetIn(s, workId)?.Status == WorkStatus.InOffice)) return false;
        if (keep && File.Exists(_path))
        {
            string _temp = _daily.Unfinished();
            File.Copy(_path, _temp);
            _register(_temp, Path.GetFileName(_path).Split(' ', 2).Last(), Texts.FromOwner);
            _registry.Pack();
        }
        DailyFolder.Remove(_path);
        _db.Exec("DELETE FROM Copies WHERE WorkItemId=$id", ("$id", workId));
        return _registry.Accept(workId);
    }

    private void _putAway(NasSession nas, RegistryEntry entry)
    {
        if (!File.Exists(entry.Path))
        {
            _registry.SetFile(entry.Id, null, entry.Hash);
            _audit.Write("archive", "file_missing", null, entry.No);
            _chat.Send("lost:" + entry.No, string.Format(Texts.FileLost, entry.No, entry.Subject));
            return;
        }
        string _hash = DailyFolder.HashOf(entry.Path);
        if (_hash != entry.Hash) _audit.Write("archive", "changed_since_registered", null, entry.No);
        string _name = entry.Type == DocumentType.Mail ? DailyFolder.NameOf(entry.No, entry.Subject) + ".eml" : Path.GetFileName(entry.Path);
        string _folder = entry.Direction == DocumentDirection.In ? NasLink.Inbox : NasLink.Outbox;
        string _there = nas.Upload(entry.Path, $"{_folder}/{_time.ToLocal(entry.At):yyyy'/'MM}/{_name}");
        _registry.SetArchived(entry.Id, _there, _hash);
        _audit.Write("archive", "archived", null, entry.No);
    }

    private void _pickUp(NasSession nas, string folder, Dictionary<string, NasFile> now)
    {
        foreach (NasFile _found in nas.List(folder))
        {
            if (_isJunk(_found.Name)) continue;
            if (_found.IsFolder)
            {
                _pickUp(nas, _found.Path, now);
                if (_lastLook.TryGetValue(_found.Path, out NasFile? _was) && _was == _found && nas.List(_found.Path).Count == 0) nas.Delete(_found.Path, true);
                now[_found.Path] = _found;
                continue;
            }
            now[_found.Path] = _found;
            if (!_lastLook.TryGetValue(_found.Path, out NasFile? _before) || _before != _found) continue;

            string _temp = _daily.Unfinished();
            try
            {
                nas.TakeAway(_found.Path, _temp, () => _register(_temp, _found.Name, NasLink.Sendbox));
            }
            catch (Exception ex) when (ex is NasException or IOException && nas.IsAlive)
            {
                _log.LogWarning("Can't take {File} from the sendbox: {Error}", _found.Path, ex.Message);
                _stuck(_found, ex.Message);
            }
            finally
            {
                DailyFolder.Remove(_temp);
            }
        }
    }

    /// <summary>Notes that Finder and Windows leave for themselves, and our own trial folders.</summary>
    private static bool _isJunk(string name)
        => name is ".DS_Store" or "Thumbs.db" or "desktop.ini" || name.StartsWith("._") || name.StartsWith(".owncompany-");

    private void _stuck(NasFile file, string problem)
        => _chat.Send($"stuck:{file.Path}:{file.Changed:O}", string.Format(Texts.FileStuck, file.Name, problem));

    /// <summary>
    /// The temp file is moved to its place, or stays if we have the same one. If our own copy of that got lost, this one takes its place.
    /// </summary>
    private TakenFile _register(string temp, string name, string partner, LetterKind? kind = null)
    {
        string _hash = DailyFolder.HashOf(temp);
        string _text = DocumentText.Read(temp, name);
        lock (_daily)
        {
            string _place(string no)
            {
                string _path = _daily.FreePath(DailyFolder.NameOf(no, name));
                File.Move(temp, _path);
                DailyFolder.Protect(_path);
                return _path;
            }
            (RegistryEntry _entry, bool _isNew) = _registry.AddFile(name, partner, _hash, _text, kind, _place);
            if (_isNew) _audit.Write(partner == NasLink.Sendbox ? NasLink.Sendbox : Staff.Owner, "registered", null, _entry.No);
            else
            {
                if (_entry.ArchivePath == null && !File.Exists(_entry.Path)) _registry.SetFile(_entry.Id, _place(_entry.No), _hash);
                if (partner == NasLink.Sendbox) _chat.Send($"again:{_entry.No}:{DateTime.UtcNow:yyyyMMddHHmm}", string.Format(Texts.SameFile, name, _entry.No));
            }
            return new TakenFile(_entry.No, _isNew);
        }
    }
}
