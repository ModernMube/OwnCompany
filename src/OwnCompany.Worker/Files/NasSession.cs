using System.Net;
using System.Security.Cryptography;
using SMBLibrary;
using SMBLibrary.Client;
using FileAttributes = SMBLibrary.FileAttributes;

namespace OwnCompany.Worker.Files;

/// <summary>The NAS said no, or nothing at all. The message is for the owner.</summary>
public class NasException : Exception
{
    public NasException(string message) : base(message) { }
}

/// <summary>Something in a folder of the NAS.</summary>
public record NasFile(string Path, bool IsFolder, long Size, DateTime Changed)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>
/// One visit to the shared folder over SMB 2 or 3. Paths go with / here, from the shared folder on. Every copy is read back
/// and compared before we believe in it.
/// </summary>
public class NasSession : IDisposable
{
    private const CreateOptions _fileOptions = CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT;
    private const ShareAccess _anybody = ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete;
    private readonly PortClient _client = new PortClient();
    private ISMBFileStore? _share;

    public NasSession(IPAddress address, int port, string share, string user, string password)
    {
        try
        {
            if (!_client.Open(address, port)) throw new NasException(Texts.NasSilent);
            NTStatus _login = _client.Login("", user, password);
            if (_login is NTStatus.STATUS_LOGON_FAILURE or NTStatus.STATUS_ACCESS_DENIED or NTStatus.STATUS_WRONG_PASSWORD) throw new NasException(Texts.NasBadLogin);
            if (_login != NTStatus.STATUS_SUCCESS) throw new NasException(string.Format(Texts.NasProblem, _login));

            _share = _client.TreeConnect(share, out NTStatus _found);
            if (_found is NTStatus.STATUS_BAD_NETWORK_NAME or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND) throw new NasException(string.Format(Texts.NasNoShare, share));
            if (_found != NTStatus.STATUS_SUCCESS) throw new NasException(string.Format(Texts.NasProblem, _found));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool IsAlive => _client.IsConnected;

    /// <summary>Makes the folder with everything above it. No harm if it's there.</summary>
    public void MakeFolder(string path)
    {
        string _part = "";
        foreach (string _name in path.Split('/'))
        {
            _part = _part == "" ? _name : _part + "/" + _name;
            _close(_open(_part, AccessMask.GENERIC_READ, _anybody, CreateDisposition.FILE_OPEN_IF, CreateOptions.FILE_DIRECTORY_FILE));
        }
    }

    public List<NasFile> List(string folder)
    {
        List<NasFile> _files = new List<NasFile>();
        object _handle = _open(folder, AccessMask.GENERIC_READ, _anybody, CreateDisposition.FILE_OPEN, CreateOptions.FILE_DIRECTORY_FILE);
        try
        {
            NTStatus _status = _share!.QueryDirectory(out List<QueryDirectoryFileInformation>? _found, _handle, "*", FileInformationClass.FileDirectoryInformation);
            if (_status is not (NTStatus.STATUS_SUCCESS or NTStatus.STATUS_NO_MORE_FILES or NTStatus.STATUS_NO_SUCH_FILE)) throw _problem(_status);
            if (_found == null) return _files;
            foreach (FileDirectoryInformation _one in _found.OfType<FileDirectoryInformation>())
            {
                if (_one.FileName is "." or "..") continue;
                bool _isFolder = _one.FileAttributes.HasFlag(FileAttributes.Directory);
                _files.Add(new NasFile(folder + "/" + _one.FileName, _isFolder, _one.EndOfFile, _one.LastWriteTime));
            }
            return _files;
        }
        finally
        {
            _close(_handle);
        }
    }

    public bool Exists(string path)
    {
        NTStatus _status = _tryOpen(out object _handle, path, AccessMask.GENERIC_READ, _anybody, CreateDisposition.FILE_OPEN, _fileOptions);
        if (_status is NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND or NTStatus.STATUS_NO_SUCH_FILE) return false;
        if (_status != NTStatus.STATUS_SUCCESS) throw _problem(_status);
        _close(_handle);
        return true;
    }

    /// <summary>
    /// Moves a file over to this machine. Nobody can write it while we have it. It's only deleted there once our copy is proven to be the
    /// same and register went through. False if somebody is still using it.
    /// </summary>
    public bool TakeAway(string path, string target, Action register)
    {
        NTStatus _status = _tryOpen(out object _handle, path, AccessMask.GENERIC_READ | AccessMask.DELETE, ShareAccess.Read, CreateDisposition.FILE_OPEN, _fileOptions);
        if (_status == NTStatus.STATUS_SHARING_VIOLATION) return false;
        if (_status != NTStatus.STATUS_SUCCESS) throw _problem(_status);
        try
        {
            _download(_handle, target);
            if (DailyFolder.HashOf(target) != _hash(_handle)) throw new NasException(Texts.NasBadCopy);
            register();
            _status = _share!.SetFileInformation(_handle, new FileDispositionInformation { DeletePending = true });
            if (_status != NTStatus.STATUS_SUCCESS) throw _problem(_status);
            return true;
        }
        finally
        {
            _close(_handle);
        }
    }

    public void Download(string path, string target)
    {
        object _handle = _open(path, AccessMask.GENERIC_READ, ShareAccess.Read, CreateDisposition.FILE_OPEN, _fileOptions);
        try { _download(_handle, target); }
        finally { _close(_handle); }
    }

    /// <summary>
    /// Puts a file there and gives back its path. It only gets its real name after it proved to be the same, so half a file never looks
    /// like a whole one. Somebody else's file under that name stays, ours gets a (2) then.
    /// </summary>
    public string Upload(string source, string path)
    {
        string _wanted = DailyFolder.HashOf(source);
        string _folder = path[..path.LastIndexOf('/')];
        string _final = path;
        MakeFolder(_folder);
        for (int i = 2; Exists(_final); i++)
        {
            if (HashOf(_final) == _wanted) return _final;
            _final = $"{_folder}/{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}";
        }

        const AccessMask _all = AccessMask.GENERIC_READ | AccessMask.GENERIC_WRITE | AccessMask.DELETE;
        object _handle = _open(path + ".part", _all, ShareAccess.None, CreateDisposition.FILE_OVERWRITE_IF, _fileOptions);
        try
        {
            using (FileStream _file = File.OpenRead(source))
            {
                byte[] _buffer = new byte[Math.Min(_share!.MaxWriteSize, 1 << 20)];
                for (long _at = 0; _file.Read(_buffer, 0, _buffer.Length) is > 0 and int _count;)
                {
                    NTStatus _status = _share.WriteFile(out int _written, _handle, _at, _count == _buffer.Length ? _buffer : _buffer[.._count]);
                    if (_status != NTStatus.STATUS_SUCCESS || _written != _count) throw _problem(_status);
                    _at += _count;
                }
            }
            _share.FlushFileBuffers(_handle);
            if (_hash(_handle) != _wanted) throw new NasException(Texts.NasBadCopy);
            NTStatus _renamed = _share.SetFileInformation(_handle, new FileRenameInformationType2 { FileName = _final.Replace('/', '\\') });
            if (_renamed != NTStatus.STATUS_SUCCESS) throw _problem(_renamed);
        }
        finally
        {
            _close(_handle);
        }
        return _final;
    }

    public string HashOf(string path)
    {
        object _handle = _open(path, AccessMask.GENERIC_READ, ShareAccess.Read, CreateDisposition.FILE_OPEN, _fileOptions);
        try { return _hash(_handle); }
        finally { _close(_handle); }
    }

    /// <summary>A folder only goes if it's empty, the NAS sees to that.</summary>
    public void Delete(string path, bool isFolder)
    {
        CreateOptions _options = isFolder ? CreateOptions.FILE_DIRECTORY_FILE : _fileOptions;
        object _handle = _open(path, AccessMask.DELETE, _anybody, CreateDisposition.FILE_OPEN, _options);
        NTStatus _status = _share!.SetFileInformation(_handle, new FileDispositionInformation { DeletePending = true });
        _close(_handle);
        if (_status != NTStatus.STATUS_SUCCESS) throw _problem(_status);
    }

    public void Dispose()
    {
        if (!_client.IsConnected) return;
        _share?.Disconnect();
        _client.Logoff();
        _client.Disconnect();
    }

    private void _download(object handle, string target)
    {
        using (FileStream _file = new FileStream(target, FileMode.Create, FileAccess.Write)) _readAll(handle, p => _file.Write(p));
    }

    private string _hash(object handle)
    {
        using (IncrementalHash _sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            _readAll(handle, p => _sum.AppendData(p));
            return Convert.ToHexString(_sum.GetHashAndReset());
        }
    }

    private void _readAll(object handle, Action<byte[]> take)
    {
        int _most = (int)Math.Min(_share!.MaxReadSize, 1 << 20);
        for (long _at = 0; ;)
        {
            NTStatus _status = _share.ReadFile(out byte[] _part, handle, _at, _most);
            if (_status == NTStatus.STATUS_END_OF_FILE || _status == NTStatus.STATUS_SUCCESS && _part.Length == 0) return;
            if (_status != NTStatus.STATUS_SUCCESS) throw _problem(_status);
            take(_part);
            _at += _part.Length;
        }
    }

    private object _open(string path, AccessMask access, ShareAccess share, CreateDisposition disposition, CreateOptions options)
    {
        NTStatus _status = _tryOpen(out object _handle, path, access, share, disposition, options);
        return _status == NTStatus.STATUS_SUCCESS ? _handle : throw _problem(_status);
    }

    private NTStatus _tryOpen(out object handle, string path, AccessMask access, ShareAccess share, CreateDisposition disposition, CreateOptions options)
    {
        FileAttributes _kind = options.HasFlag(CreateOptions.FILE_DIRECTORY_FILE) ? FileAttributes.Directory : FileAttributes.Normal;
        return _share!.CreateFile(out handle, out FileStatus _, path.Replace('/', '\\'), access | AccessMask.SYNCHRONIZE, _kind, share, disposition, options, null);
    }

    private void _close(object handle) => _share!.CloseFile(handle);

    private static NasException _problem(NTStatus status)
    {
        if (status == NTStatus.STATUS_ACCESS_DENIED) return new NasException(Texts.NasNoRight);
        if (status == NTStatus.STATUS_DISK_FULL) return new NasException(Texts.NasFull);
        return new NasException(string.Format(Texts.NasProblem, status));
    }

    /// <summary>Only there because the library keeps the port to itself, and the tests need another one.</summary>
    private class PortClient : SMB2Client
    {
        public PortClient() : base(15000) { }

        public bool Open(IPAddress address, int port) => Connect(address, SMBTransportType.DirectTCPTransport, port);
    }
}
