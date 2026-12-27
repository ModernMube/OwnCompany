using OwnCompany.Core;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Files;

/// <summary>
/// The files that belong to a task on the owner's desk: what Bálint wrote and the documents Brigi brought out. The owner gets them by
/// name through the app, where they are on the disk is nobody's business.
/// </summary>
public class WorkFiles
{
    private readonly CompanyDb _db;
    private readonly Registry _registry;
    private readonly FileRoom _room;
    private readonly CodeRoom _code;

    public WorkFiles(CompanyDb db, Registry registry, FileRoom room, CodeRoom code)
    {
        _db = db;
        _registry = registry;
        _room = room;
        _code = code;
    }

    /// <summary>A registered document goes along with the task.</summary>
    public void Attach(long taskId, long registryId)
        => _db.Exec("INSERT OR IGNORE INTO WorkFiles(WorkItemId, RegistryId) VALUES($task, $document)", ("$task", taskId), ("$document", registryId));

    public List<string> Of(long taskId) => _code.FilesOf(taskId).Concat(_documents(taskId).Select(_nameOf)).ToList();

    /// <summary>Only what Of lists can be had. A document that's in the archive by now is brought back for it.</summary>
    public async Task<(byte[]? content, string? problem)> Read(long taskId, string name)
    {
        if (_code.FilesOf(taskId).Contains(name)) return (_code.ReadFile(taskId, name), null);
        if (_documents(taskId).FirstOrDefault(d => _nameOf(d) == name) is not { } _entry) return (null, Texts.WorkFileGone);
        FetchedCopy _copy = await _room.Fetch(_entry);
        return _copy.Path == null ? (null, _copy.Problem) : (await File.ReadAllBytesAsync(_copy.Path), null);
    }

    private List<RegistryEntry> _documents(long taskId)
    {
        List<long> _ids = _db.Query("SELECT RegistryId FROM WorkFiles WHERE WorkItemId=$id ORDER BY RegistryId", r => r.GetInt64(0), ("$id", taskId));
        return _ids.Select(id => _registry.Read(id)!.Entry).ToList();
    }

    /// <summary>The registry number is in it, so no two are the same.</summary>
    private static string _nameOf(RegistryEntry entry)
    {
        string _path = entry.Path ?? entry.ArchivePath ?? DailyFolder.NameOf(entry.No, entry.Subject);
        return _path[(_path.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
    }
}
