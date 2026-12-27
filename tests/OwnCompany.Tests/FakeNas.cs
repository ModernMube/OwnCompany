using System.Net;
using System.Net.Sockets;
using DiskAccessLibrary.FileSystems.Abstractions;
using SMBLibrary;
using SMBLibrary.Adapters;
using SMBLibrary.Authentication.GSSAPI;
using SMBLibrary.Authentication.NTLM;
using SMBLibrary.Server;

namespace OwnCompany.Tests;

/// <summary>A real SMB server over a temp folder. One share named company, and one user.</summary>
public class FakeNas : IDisposable
{
    public const string Password = "j3l \"szó\" ő";
    private readonly PortServer _server;

    public string Folder { get; } = Directory.CreateTempSubdirectory("owncompany-nas-").FullName;
    public int Port { get; } = _freePort();

    /// <summary>Spoils what's written, as a dying disk would.</summary>
    public bool IsBroken { get; set; }

    public FakeNas()
    {
        SMBShareCollection _shares = new SMBShareCollection();
        _shares.Add(new FileSystemShare("company", new NTFileSystemAdapter(new FolderSystem(this))));
        _server = new PortServer(_shares, new GSSProvider(new IndependentNTLMAuthenticationProvider(user => user == "iroda" ? Password : null)));
        Start();
    }

    public void Start() => _server.Listen(Port);
    public void Stop() => _server.Stop();

    public string Path(params string[] parts) => System.IO.Path.Combine(parts.Prepend(Folder).ToArray());

    public string[] Files(string folder) => Directory.Exists(Path(folder)) ? Directory.GetFiles(Path(folder), "*", SearchOption.AllDirectories) : new string[0];

    public void Dispose()
    {
        _server.Stop();
        Directory.Delete(Folder, true);
    }

    private static int _freePort()
    {
        using (TcpListener _listener = new TcpListener(IPAddress.Loopback, 0))
        {
            _listener.Start();
            return ((IPEndPoint)_listener.LocalEndpoint).Port;
        }
    }

    /// <summary>Lets us choose the port, the server keeps that to itself.</summary>
    private class PortServer : SMBServer
    {
        public PortServer(SMBShareCollection shares, GSSProvider security) : base(shares, security) { }

        public void Listen(int port) => Start(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, port, false, true, true, null);
    }

    /// <summary>A folder of ours, the way the server wants to see a disk.</summary>
    private class FolderSystem : FileSystem
    {
        private readonly FakeNas _nas;

        public FolderSystem(FakeNas nas) { _nas = nas; }

        public override string Name => "test";
        public override long Size => 1L << 40;
        public override long FreeSpace => 1L << 39;
        public override bool SupportsNamedStreams => false;

        public override FileSystemEntry GetEntry(string path)
        {
            string _full = _real(path);
            FileSystemInfo _info = Directory.Exists(_full) ? new DirectoryInfo(_full) : new FileInfo(_full);
            return _info.Exists ? _entry(_info, path) : throw new FileNotFoundException();
        }

        public override FileSystemEntry CreateFile(string path)
        {
            using (File.Create(_real(path))) { }
            return GetEntry(path);
        }

        public override FileSystemEntry CreateDirectory(string path)
        {
            Directory.CreateDirectory(_real(path));
            return GetEntry(path);
        }

        public override void Move(string source, string destination) => File.Move(_real(source), _real(destination));

        public override void Delete(string path)
        {
            if (Directory.Exists(_real(path))) Directory.Delete(_real(path));
            else File.Delete(_real(path));
        }

        public override List<FileSystemEntry> ListEntriesInDirectory(string path)
            => new DirectoryInfo(_real(path)).GetFileSystemInfos().Select(i => _entry(i, path.TrimEnd('\\') + "\\" + i.Name)).ToList();

        public override Stream OpenFile(string path, FileMode mode, FileAccess access, FileShare share, FileOptions options)
        {
            FileStream _stream = new FileStream(_real(path), mode, access, FileShare.ReadWrite | FileShare.Delete);
            return _nas.IsBroken && access.HasFlag(FileAccess.Write) ? new BrokenStream(_stream) : _stream;
        }

        public override void SetAttributes(string path, bool? isHidden, bool? isReadonly, bool? isArchived) { }
        public override void SetDates(string path, DateTime? creationDT, DateTime? lastWriteDT, DateTime? lastAccessDT) { }

        private string _real(string path) => System.IO.Path.Combine(_nas.Folder, path.Trim('\\').Replace('\\', '/'));

        private static FileSystemEntry _entry(FileSystemInfo info, string path)
        {
            ulong _size = info is FileInfo _file ? (ulong)_file.Length : 0;
            return new FileSystemEntry(path, info.Name, info is DirectoryInfo, _size, info.CreationTime, info.LastWriteTime, info.LastAccessTime, false, false, false);
        }
    }

    /// <summary>Takes everything and writes zeros.</summary>
    private class BrokenStream : Stream
    {
        private readonly Stream _inner;

        public BrokenStream(Stream inner) { _inner = inner; }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(new byte[count], 0, count);
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); }
    }
}
