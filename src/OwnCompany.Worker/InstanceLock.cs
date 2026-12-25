namespace OwnCompany.Worker;

/// <summary>One worker per data folder, and the folder is closed to other users.</summary>
public sealed class InstanceLock : IDisposable
{
    private readonly FileStream _file;

    public InstanceLock(string folder)
    {
        Directory.CreateDirectory(folder);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            _file = new FileStream(Path.Combine(folder, "worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new InvalidOperationException("Another worker is already running on " + folder);
        }
    }

    public void Dispose() => _file.Dispose();
}
