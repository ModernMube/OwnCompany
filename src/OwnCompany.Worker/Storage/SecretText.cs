using System.Text.RegularExpressions;

namespace OwnCompany.Worker.Storage;

/// <summary>Spots what must never be remembered: passwords, keys, card and account numbers.</summary>
public static class SecretText
{
    private const string _names = @"jelsz[óo]\p{L}*|password|passwd|passphrase|pin.?k[óo]d\p{L}*|cvc|cvv|api.?key|secret|token\p{L}*";

    /// <summary>"a jelszavam almafa12" is one, "soha ne kérj jelszót 2 napon belül" isn't.</summary>
    public static bool IsIn(string text)
    {
        if (Regex.IsMatch(text, $@"\b({_names})\s*[""']?\s*[:=]\s*\S", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(text, @"\b(jelsz\p{L}*|password|pin.?k[óo]d\p{L}*|cvc|cvv)\b[^.\n]{0,15}?\s(?=\S*\d)\S{3,}", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(text, @"\b(sk-[\w-]{12,}|gh[pousr]_\w{20,}|AKIA[0-9A-Z]{16}|GOCSPX-[\w-]{10,}|\d{8,10}:[\w-]{30,})|-----BEGIN [A-Z ]*PRIVATE KEY")) return true;
        if (Regex.IsMatch(text, @"\b[A-Z]{2}\d{2}([ -]?[A-Z0-9]{4}){3,}|\b\d{8}[ -]\d{8}([ -]\d{8})?\b")) return true;
        return Regex.Matches(text, @"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)").Any(m => _isCard(m.Value));
    }

    /// <summary>The check digit every card number has.</summary>
    private static bool _isCard(string number)
    {
        int[] _digits = number.Where(char.IsDigit).Select(c => c - '0').Reverse().ToArray();
        int _sum = 0;
        for (int i = 0; i < _digits.Length; i++)
        {
            int _digit = i % 2 == 0 ? _digits[i] : _digits[i] * 2;
            _sum += _digit > 9 ? _digit - 9 : _digit;
        }
        return _sum % 10 == 0;
    }
}
