using System.Net.Mail;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Utils;

namespace OwnCompany.Worker.Mail;

/// <summary>What has to be known about a letter that goes out: who it is for, and what it looks like on the wire.</summary>
public static class LetterText
{
    /// <summary>The addresses in the field, separated by commas. Null if any of them is wrong.</summary>
    public static List<MailboxAddress>? Recipients(string to)
    {
        if (to.Any(char.IsControl) || !InternetAddressList.TryParse(to.Replace(';', ','), out InternetAddressList? _list) || _list.Count == 0) return null;
        List<MailboxAddress> _all = _list.OfType<MailboxAddress>().ToList();
        return _all.Count == _list.Count && _all.All(a => _isGood(a.Address)) ? _all : null;
    }

    private static bool _isGood(string address) => Regex.IsMatch(address, @"^[^@\s]+@[^@\s]+\.[^@\s.]+\z") && MailAddress.TryCreate(address, out _);

    /// <summary>Every address written somewhere in a text.</summary>
    public static IEnumerable<string> AddressesIn(string text) => Regex.Matches(text, @"[\w.%+-]+@[\w-]+(\.[\w-]+)+").Select(m => m.Value.ToLowerInvariant());

    /// <summary>
    /// Veronika lists what she couldn't know in a last line. That's for the owner, it can't stay in the letter. Neither can a subject line
    /// on the top.
    /// </summary>
    public static (string body, string missing) Split(string text)
    {
        text = Regex.Replace(text, @"\A\s*[*_]*(Tárgy|Subject):[^\n]*\n", "", RegexOptions.IgnoreCase);
        Match _gaps = Regex.Match(text.TrimEnd(), @"(?:^|\n)[*_\s]*Hiányzik:[*_]*[ \t]*(?<what>[^\n]*(?:\n[ \t]*[-•*][^\n]*)*)\z");
        return _gaps.Success ? (text[.._gaps.Index].Trim(), _gaps.Groups["what"].Value.Trim()) : (text.Trim(), "");
    }

    /// <summary>Places the writer left to be filled in, like [dátum].</summary>
    public static List<string> Gaps(string body) => Regex.Matches(body, @"\[\p{L}[^\]\n]{0,80}\]").Select(m => m.Value).Distinct().ToList();

    /// <summary>A sent letter without what it quotes from the one it answers or forwards.</summary>
    public static string OwnWords(string text)
    {
        const string _start = @"^(>.*|-{2,} ?(Original Message|Eredeti üzenet|Forwarded message|Továbbított).*|.*\b(ezt írta|írta|wrote).{0,60}:\s*|(From|Feladó): .*)$";
        Match _quoted = Regex.Match(text, _start, RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return (_quoted.Success ? text[.._quoted.Index] : text).Trim();
    }

    public static string AnswerSubject(string subject)
    {
        if (subject == Texts.NoSubject) return "Re:";
        return Regex.IsMatch(subject, @"^\s*re:", RegexOptions.IgnoreCase) ? subject : "Re: " + subject;
    }

    /// <summary>Where the sender wants the answer, that isn't always where the letter came from. Null if the letter doesn't say.</summary>
    public static string? AnswerAddress(byte[] raw)
    {
        try
        {
            using (MimeMessage _mail = MimeMessage.Load(new MemoryStream(raw))) return _mail.ReplyTo.Mailboxes.FirstOrDefault()?.Address;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// The whole mail. The last two are from the letter it answers, so it gets into the same conversation. We make the message id
    /// ourselves, by default the name of this machine would be in it.
    /// </summary>
    public static byte[] Write(string from, string to, string subject, string body, string? messageId, string? references)
    {
        using (MimeMessage _mail = new MimeMessage())
        using (MemoryStream _raw = new MemoryStream())
        {
            _mail.From.Add(new MailboxAddress("", from));
            _mail.To.AddRange(Recipients(to)!);
            _mail.Subject = subject;
            _mail.MessageId = MimeUtils.GenerateMessageId(from.Split('@')[1]);
            _mail.Body = new TextPart("plain") { Text = body };
            if (messageId != null)
            {
                _mail.Headers.Add(HeaderId.InReplyTo, messageId);
                _mail.Headers.Add(HeaderId.References, $"{references} {messageId}".Trim());
            }
            _mail.WriteTo(_raw);
            return _raw.ToArray();
        }
    }

    /// <summary>Gmail gives every letter a new Message-ID, so what tells is who it went to and what's in it.</summary>
    public static bool IsSame(byte[] one, byte[] other)
    {
        if (_whom(one) != _whom(other)) return false;
        ParsedMail _first = MailText.Parse(one);
        ParsedMail _second = MailText.Parse(other);
        return _first.Subject == _second.Subject && _first.Text == _second.Text;
    }

    private static string _whom(byte[] raw)
    {
        using (MimeMessage _mail = MimeMessage.Load(new MemoryStream(raw)))
            return string.Join(",", _mail.To.Mailboxes.Select(m => m.Address.ToLowerInvariant()).Order());
    }
}
