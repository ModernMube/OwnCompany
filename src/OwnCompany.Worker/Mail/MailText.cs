using System.Text;
using MimeKit;
using MimeKit.Text;

namespace OwnCompany.Worker.Mail;

/// <summary>What we keep of a raw mail.</summary>
public record ParsedMail(string Partner, string Address, string Subject, string Attachments, string Text);

/// <summary>Turns a raw mail into plain text. Pictures and links to outside are never loaded.</summary>
public static class MailText
{
    private static readonly HashSet<string> _newLines = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "br", "p", "div", "tr", "li", "h1", "h2", "h3", "h4" };

    public static ParsedMail Parse(byte[] raw)
    {
        using (MimeMessage _mail = MimeMessage.Load(new MemoryStream(raw)))
        {
            MailboxAddress? _from = _mail.From.Mailboxes.FirstOrDefault();
            string _address = _from?.Address ?? "";
            string _text = _mail.TextBody is { } _plain && _plain.Trim() != "" ? _plain : _fromHtml(_mail.HtmlBody ?? "");
            return new ParsedMail(
                _line(string.IsNullOrWhiteSpace(_from?.Name) ? _address : _from.Name),
                _line(_address).ToLowerInvariant(),
                _line(_mail.Subject ?? "") is { Length: > 0 } _subject ? _subject : Texts.NoSubject,
                string.Join(", ", _mail.Attachments.Select(a => _line(a.ContentDisposition?.FileName ?? a.ContentType.Name ?? "?"))),
                _tidy(_text));
        }
    }

    private static string _fromHtml(string html)
    {
        StringBuilder _text = new StringBuilder();
        string? _skipped = null;
        HtmlTokenizer _reader = new HtmlTokenizer(new StringReader(html)) { DecodeCharacterReferences = true };
        while (_reader.ReadNextToken(out HtmlToken? _token))
        {
            if (_token is HtmlTagToken _tag)
            {
                string _name = _tag.Name.ToLowerInvariant();
                if (_name is "script" or "style" or "title") _skipped = _tag.IsEndTag ? null : _name;
                if (_newLines.Contains(_name)) _text.Append('\n');
            }
            else if (_token is HtmlDataToken _data && _skipped == null) _text.Append(_data.Data);
        }
        return _text.ToString();
    }

    /// <summary>Newsletters are full of empty lines and invisible filler.</summary>
    private static string _tidy(string text)
    {
        IEnumerable<string> _lines = text.ReplaceLineEndings("\n").Split('\n')
            .Select(l => string.Join(' ', string.Concat(l.Where(c => c is not ('\u200b' or '\u200c' or '\u200d' or '\u034f' or '\u00ad' or '\ufeff'))).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        StringBuilder _text = new StringBuilder();
        bool _wasEmpty = true;
        foreach (string _line in _lines)
        {
            if (_line == "" && _wasEmpty) continue;
            _text.Append(_line).Append('\n');
            _wasEmpty = _line == "";
        }
        return _text.ToString().Trim();
    }

    private static string _line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
