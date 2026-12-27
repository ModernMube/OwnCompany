using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit.Text;
using OwnCompany.Worker.Files;

namespace OwnCompany.Worker.Web;

/// <summary>A page as text, with the addresses it links to.</summary>
public record WebPage(string Title, string Text, List<(string text, string url)> Links);

/// <summary>
/// Opens public web pages for the researcher. No cookies, no scripts, nothing gets sent but the address. The home network and this very
/// machine can't be reached through it, not even by a redirect.
/// </summary>
public class WebReader
{
    private const int _biggest = 15_000_000;
    private static readonly HashSet<string> _skipped = new HashSet<string> { "script", "style", "noscript", "svg", "template" };
    private static readonly HashSet<string> _newLines = new HashSet<string> { "br", "p", "div", "tr", "li", "h1", "h2", "h3", "h4", "h5", "section", "article", "dt", "dd" };
    private readonly HttpClient _http;

    public WebReader(WorkerOptions options)
    {
        SocketsHttpHandler _handler = new SocketsHttpHandler();
        _handler.UseCookies = false;
        _handler.UseProxy = false;
        _handler.MaxAutomaticRedirections = 5;
        _handler.AutomaticDecompression = DecompressionMethods.All;
        _handler.ConnectCallback = async (context, token) =>
        {
            IPAddress[] _all = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token);
            IPAddress[] _good = _all.Where(a => options.AllowLocalWeb || IsPublic(a)).ToArray();
            if (_good.Length == 0) throw new HttpRequestException("this address isn't on the public web");
            Socket _socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await _socket.ConnectAsync(_good, context.DnsEndPoint.Port, token);
                return new NetworkStream(_socket, true);
            }
            catch
            {
                _socket.Dispose();
                throw;
            }
        };
        _http = new HttpClient(_handler) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (compatible)");
        _http.DefaultRequestHeaders.Add("Accept-Language", "hu,en;q=0.8");
    }

    /// <summary>Throws ArgumentException with the reason if there's nothing to read there.</summary>
    public WebPage Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? _uri) || _uri.Scheme is not ("http" or "https") || _uri.UserInfo != "")
            throw new ArgumentException("not a web address");
        try
        {
            return _open(_uri).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            throw new ArgumentException("couldn't open it: " + (ex is OperationCanceledException ? "it takes too long" : ex.Message));
        }
    }

    private async Task<WebPage> _open(Uri uri)
    {
        using (CancellationTokenSource _clock = new CancellationTokenSource(TimeSpan.FromSeconds(40)))
        using (HttpResponseMessage _response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, _clock.Token))
        {
            _response.EnsureSuccessStatusCode();
            string _type = _response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "text/html";
            byte[] _raw = await _read(await _response.Content.ReadAsStreamAsync(_clock.Token), _clock.Token);
            Uri _final = _response.RequestMessage!.RequestUri!;
            List<(string text, string url)> _noLinks = new List<(string text, string url)>();
            if (_type == "application/pdf" || _raw.AsSpan().StartsWith("%PDF"u8)) return new WebPage(Path.GetFileName(_final.LocalPath), _pdf(_raw), _noLinks);
            if (!_type.StartsWith("text/") && !_type.Contains("html") && !_type.Contains("xml") && !_type.Contains("json"))
                throw new ArgumentException($"can't read this kind of file: {_type}");

            string _text = _encoding(_response.Content.Headers.ContentType?.CharSet, _raw).GetString(_raw);
            return _type.Contains("html") ? ReadHtml(_text, _final) : new WebPage("", _text, _noLinks);
        }
    }

    private static async Task<byte[]> _read(Stream stream, CancellationToken token)
    {
        MemoryStream _all = new MemoryStream();
        byte[] _part = new byte[81920];
        for (int n; (n = await stream.ReadAsync(_part, token)) > 0;)
        {
            _all.Write(_part, 0, n);
            if (_all.Length > _biggest) throw new ArgumentException("this file is too big");
        }
        return _all.ToArray();
    }

    private static string _pdf(byte[] raw)
    {
        string _file = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(_file, raw);
            return DocumentText.Read(_file, "page.pdf");
        }
        finally
        {
            File.Delete(_file);
        }
    }

    /// <summary>The header knows best, then the page itself. Old Hungarian sites are still in 1250 or Latin 2.</summary>
    private static Encoding _encoding(string? charset, byte[] raw)
    {
        string? _name = charset?.Trim('"', '\'');
        if (_name == null)
        {
            string _head = Encoding.Latin1.GetString(raw, 0, Math.Min(raw.Length, 2048));
            _name = Regex.Match(_head, @"charset\s*=\s*[""']?([\w-]+)").Groups[1].Value;
        }
        if (_name == "") return Encoding.UTF8;
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(_name) ?? Encoding.GetEncoding(_name);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    internal static WebPage ReadHtml(string html, Uri page)
    {
        StringBuilder _text = new StringBuilder();
        List<(string text, string url)> _links = new List<(string text, string url)>();
        string _title = "";
        string? _inside = null;
        string? _link = null;
        int _linkStart = 0;
        HtmlTokenizer _reader = new HtmlTokenizer(new StringReader(html)) { DecodeCharacterReferences = true };
        while (_reader.ReadNextToken(out HtmlToken? _token))
        {
            if (_token is HtmlTagToken _tag)
            {
                string _name = _tag.Name.ToLowerInvariant();
                if (_skipped.Contains(_name) || _name == "title")
                {
                    if (_tag.IsEndTag) { if (_inside == _name) _inside = null; }
                    else if (_inside == null && !_tag.IsEmptyElement) _inside = _name;
                }
                if (_newLines.Contains(_name)) _text.Append('\n');
                if (_name is "td" or "th") _text.Append(' ');
                if (_name != "a") continue;
                if (_link != null && Uri.TryCreate(page, _link, out Uri? _to) && _to.Scheme is "http" or "https")
                {
                    string _said = _oneLine(_text.ToString(_linkStart, _text.Length - _linkStart));
                    if (_said != "") _links.Add((_said, _to.GetLeftPart(UriPartial.Query)));
                }
                _link = _tag.IsEndTag ? null : _tag.Attributes.FirstOrDefault(a => a.Name.Equals("href", StringComparison.OrdinalIgnoreCase))?.Value;
                _linkStart = _text.Length;
            }
            else if (_token is HtmlDataToken _data)
            {
                if (_inside == null) _text.Append(_data.Data);
                else if (_inside == "title" && _title == "") _title = _data.Data.Trim();
            }
        }
        IEnumerable<string> _lines = _text.ToString().Split('\n').Select(_oneLine).Where(l => l != "");
        return new WebPage(_title, string.Join("\n", _lines), _links.DistinctBy(l => l.url).ToList());
    }

    private static string _oneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Home networks, this machine, link-local and the like are all out.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        byte[] _b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return (_b[0] & 0xE0) == 0x20 && !(_b[0] == 0x20 && _b[1] == 0x02) && !(_b[0] == 0x20 && _b[1] == 0x01 && _b[2] == 0 && _b[3] == 0);
        return !(_b[0] is 0 or 10 or 127 or >= 224 || _b[0] == 100 && _b[1] is >= 64 and < 128 || _b[0] == 169 && _b[1] == 254
            || _b[0] == 172 && _b[1] is >= 16 and < 32 || _b[0] == 192 && _b[1] == 168 || _b[0] == 192 && _b[1] == 0 || _b[0] == 198 && _b[1] is 18 or 19);
    }
}
