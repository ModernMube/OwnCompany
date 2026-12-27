using System.IO.Compression;
using System.Text;
using System.Xml;
using MimeKit;
using OwnCompany.Worker.Mail;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace OwnCompany.Worker.Files;

/// <summary>
/// Gets the words out of a file, for the search and for the colleagues. Nothing in it gets run or loaded from outside. What we can't
/// read, a scan for example, gives an empty text, such a file can still be found by its name.
/// </summary>
public static class DocumentText
{
    private const int _longest = 200_000;
    private const long _biggest = 100_000_000;

    /// <summary>A broken or tricky file may take forever, that's why there's a time limit.</summary>
    public static string Read(string path, string name)
    {
        if (new FileInfo(path).Length > _biggest) return "";
        try
        {
            Task<string> _reading = Task.Run(() => _read(path, Path.GetExtension(name).ToLowerInvariant()));
            if (!_reading.Wait(TimeSpan.FromSeconds(30))) return "";
            return _reading.Result.Replace("\0", "").Trim().Cut(_longest, "");
        }
        catch (AggregateException)
        {
            return "";
        }
    }

    /// <summary>What's attached to a saved mail, as text. Only the first few, nobody sends more invoices than that at once.</summary>
    public static List<(string name, string text)> Attachments(string path)
    {
        List<(string name, string text)> _all = new List<(string name, string text)>();
        using (MimeMessage _mail = MimeMessage.Load(path))
        {
            foreach (MimePart _part in _mail.BodyParts.OfType<MimePart>().Where(p => _isReadable(p.FileName ?? "")).Take(5))
            {
                string _file = Path.GetTempFileName();
                try
                {
                    using (FileStream _to = File.Create(_file)) _part.Content?.DecodeTo(_to);
                    _all.Add((_part.FileName!, Read(_file, _part.FileName!)));
                }
                finally
                {
                    File.Delete(_file);
                }
            }
        }
        return _all;
    }

    private static bool _isReadable(string name) => Path.GetExtension(name).ToLowerInvariant() is ".pdf" or ".docx" or ".xlsx" or ".txt" or ".csv";

    private static string _read(string path, string type) => type switch
    {
        ".txt" or ".md" or ".csv" or ".log" => _plain(path),
        ".pdf" => _pdf(path),
        ".docx" => _word(path),
        ".xlsx" => _excel(path),
        ".eml" => MailText.Parse(File.ReadAllBytes(path)).Text,
        _ => ""
    };

    /// <summary>Not everybody writes UTF-8, older Hungarian files are in 1250.</summary>
    private static string _plain(string path)
    {
        try
        {
            using (StreamReader _reader = new StreamReader(path, new UTF8Encoding(false, true))) return _start(_reader);
        }
        catch (DecoderFallbackException)
        {
            using (StreamReader _reader = new StreamReader(path, CodePagesEncodingProvider.Instance.GetEncoding(1250)!)) return _start(_reader);
        }
    }

    private static string _start(StreamReader reader)
    {
        char[] _buffer = new char[_longest];
        return new string(_buffer, 0, reader.ReadBlock(_buffer, 0, _longest));
    }

    private static string _pdf(string path)
    {
        StringBuilder _text = new StringBuilder();
        using (PdfDocument _pdf = PdfDocument.Open(path))
        {
            for (int i = 1; i <= _pdf.NumberOfPages && _text.Length < _longest; i++) _text.AppendLine(ContentOrderTextExtractor.GetText(_pdf.GetPage(i)));
        }
        return _text.ToString();
    }

    private static string _word(string path)
    {
        StringBuilder _text = new StringBuilder();
        using (ZipArchive _zip = ZipFile.OpenRead(path))
        using (XmlReader _xml = _open(_zip.GetEntry("word/document.xml")))
        {
            while (_xml.Read() && _text.Length < _longest)
            {
                if (_xml.NodeType == XmlNodeType.Element && _xml.LocalName == "t") _text.Append(_xml.ReadString());
                if (_xml.NodeType == XmlNodeType.Element && _xml.LocalName == "tab") _text.Append(' ');
                if (_xml.NodeType == XmlNodeType.Element && _xml.LocalName == "br") _text.Append('\n');
                if (_xml.NodeType == XmlNodeType.EndElement && _xml.LocalName == "p") _text.Append('\n');
            }
        }
        return _text.ToString();
    }

    /// <summary>One line for each row. Dates come out as Excel's own day numbers, that's how the file has them.</summary>
    private static string _excel(string path)
    {
        StringBuilder _text = new StringBuilder();
        using (ZipArchive _zip = ZipFile.OpenRead(path))
        {
            List<string> _shared = _sharedStrings(_zip);
            foreach (ZipArchiveEntry _sheet in _zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet")).OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName))
            using (XmlReader _xml = _open(_sheet))
            {
                bool _isShared = false;
                while (_xml.Read() && _text.Length < _longest)
                {
                    if (_xml.NodeType == XmlNodeType.EndElement && _xml.LocalName == "row") _text.Append('\n');
                    if (_xml.NodeType != XmlNodeType.Element) continue;
                    if (_xml.LocalName == "c") _isShared = _xml.GetAttribute("t") == "s";
                    if (_xml.LocalName == "v")
                    {
                        string _value = _xml.ReadString();
                        if (_isShared && int.TryParse(_value, out int _index) && _index < _shared.Count) _value = _shared[_index];
                        _text.Append(_value).Append("  ");
                    }
                    else if (_xml.LocalName == "t") _text.Append(_xml.ReadString()).Append("  ");
                }
            }
        }
        return _text.ToString();
    }

    private static List<string> _sharedStrings(ZipArchive zip)
    {
        List<string> _strings = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is not { } _entry) return _strings;
        using (XmlReader _xml = _open(_entry))
        {
            StringBuilder _one = new StringBuilder();
            while (_xml.Read())
            {
                if (_xml.NodeType == XmlNodeType.Element && _xml.LocalName == "t") _one.Append(_xml.ReadString());
                if (_xml.LocalName != "si" || _xml.NodeType != XmlNodeType.EndElement) continue;
                _strings.Add(_one.ToString());
                _one.Clear();
            }
        }
        return _strings;
    }

    /// <summary>No DTD, and a small zip can't unpack into gigabytes.</summary>
    private static XmlReader _open(ZipArchiveEntry? entry)
    {
        if (entry == null) throw new InvalidDataException();
        XmlReaderSettings _settings = new XmlReaderSettings();
        _settings.DtdProcessing = DtdProcessing.Prohibit;
        _settings.XmlResolver = null;
        _settings.MaxCharactersInDocument = 50_000_000;
        _settings.CloseInput = true;
        return XmlReader.Create(entry.Open(), _settings);
    }
}
