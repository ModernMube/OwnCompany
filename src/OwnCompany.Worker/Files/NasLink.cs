using System.Net;
using System.Net.Sockets;
using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker.Setup;

namespace OwnCompany.Worker.Files;

/// <summary>Where the archive is and how to get in. Only addresses of the home network are taken, so nothing can leave the house this way.</summary>
public class NasLink
{
    public const string Sendbox = "sendbox";
    public const string Inbox = "inbox";
    public const string Outbox = "outbox";
    private readonly Secrets _secrets;
    private readonly SetupStore _setup;
    private readonly WorkerOptions _options;
    private string? _password;
    private string? _error;
    private DateTime? _seen;

    public NasLink(Secrets secrets, SetupStore setup, WorkerOptions options)
    {
        _secrets = secrets;
        _setup = setup;
        _options = options;
        if (setup.Data.NasAddress != null && secrets.Read("nas-password") is { } _saved) _password = Encoding.UTF8.GetString(Convert.FromBase64String(_saved));
    }

    public bool IsSet => _setup.Data.NasAddress != null && _password != null;

    public NasStatus Status => IsSet ? new NasStatus(_setup.Data.NasAddress, _setup.Data.NasShare, _setup.Data.NasUser, _error, _seen) : new NasStatus(Error: _error);

    /// <summary>
    /// Tries it first, and only keeps it if it works. The three folders are there after that, and proven to be writable. The password is
    /// in base64 only because the Keychain tool would trip over quotes and the like.
    /// </summary>
    public async Task Connect(NasLogin login)
    {
        string _share = login.Share.Trim().Trim('/', '\\');
        try
        {
            using (NasSession _nas = await _enter(login.Address.Trim(), _share, login.User.Trim(), login.Password))
            {
                foreach (string _folder in new[] { Sendbox, Inbox, Outbox })
                {
                    _nas.MakeFolder(_folder);
                    string _trial = $"{_folder}/.owncompany-{Guid.NewGuid():N}";
                    _nas.MakeFolder(_trial);
                    _nas.Delete(_trial, true);
                }
            }
            _secrets.Save("nas-password", Convert.ToBase64String(Encoding.UTF8.GetBytes(login.Password)));
            _setup.Change(s => s with { NasAddress = login.Address.Trim(), NasShare = _share, NasUser = login.User.Trim(), NasDownSince = null });
            _password = login.Password;
            Worked();
        }
        catch (NasException ex)
        {
            _error = ex.Message;
        }
    }

    public Task<NasSession> Enter() => _enter(_setup.Data.NasAddress!, _setup.Data.NasShare!, _setup.Data.NasUser!, _password!);

    public void Forget()
    {
        _secrets.Save("nas-password", "");
        _password = null;
        _error = null;
        _seen = null;
        _setup.Change(s => s with { NasAddress = null, NasShare = null, NasUser = null, NasDownSince = null });
    }

    public void Worked()
    {
        _error = null;
        _seen = DateTime.UtcNow;
        if (_setup.Data.NasDownSince != null) _setup.Change(s => s with { NasDownSince = null });
    }

    /// <summary>Gives back since when it's been like this.</summary>
    public DateTime Failed(string problem)
    {
        _error = problem;
        if (_setup.Data.NasDownSince == null) _setup.Change(s => s with { NasDownSince = DateTime.UtcNow });
        return _setup.Data.NasDownSince!.Value;
    }

    /// <summary>192.168.x.x and its kind, the machine itself, and the same in IPv6.</summary>
    public static bool IsHome(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal) return true;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] _parts = address.GetAddressBytes();
        if (_parts[0] == 10) return true;
        if (_parts[0] == 172) return _parts[1] is >= 16 and <= 31;
        if (_parts[0] == 192) return _parts[1] == 168;
        return _parts[0] == 169 && _parts[1] == 254;
    }

    /// <summary>We knock first, the library would wait for minutes on an address where nobody is home.</summary>
    private async Task<NasSession> _enter(string address, string share, string user, string password)
    {
        bool _isWhole = address.Contains(':') || address.Count(c => c == '.') == 3;
        if (!_isWhole || !IPAddress.TryParse(address, out IPAddress? _ip) || !IsHome(_ip)) throw new NasException(Texts.NasNotHome);
        if (share == "" || share.IndexOfAny(new[] { '/', '\\' }) >= 0) throw new NasException(Texts.NasNeedsShare);

        using (Socket _knock = new Socket(_ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        using (CancellationTokenSource _clock = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            try { await _knock.ConnectAsync(new IPEndPoint(_ip, _options.NasPort), _clock.Token); }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException) { throw new NasException(Texts.NasSilent); }
        }
        return await Task.Run(() => new NasSession(_ip, _options.NasPort, share, user, password));
    }
}
