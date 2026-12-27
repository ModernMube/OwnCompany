using System.Text;
using System.Text.RegularExpressions;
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
        string _visible = Regex.Replace(text.ReplaceLineEndings("\n"), "[\u200b\u200c\u200d\u034f\u00ad\ufeff]", "");
        StringBuilder _text = new StringBuilder();
        bool _wasEmpty = true;
        foreach (string _raw in _visible.Split('\n'))
        {
            string _clean = _line(_raw);
            if (_clean == "" && _wasEmpty) continue;
            _text.Append(_clean).Append('\n');
            _wasEmpty = _clean == "";
        }
        return _text.ToString().Trim();
    }

    private static string _line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
