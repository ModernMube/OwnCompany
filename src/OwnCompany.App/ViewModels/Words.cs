using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>Names, colors and dates as the owner sees them.</summary>
public static class Words
{
    public const string DateFormat = "yyyy.MM.dd. HH:mm";
    public static readonly IValueConverter DesksWidth = new FuncValueConverter<int, double>(n => n * 158);
    public static readonly IValueConverter FileName = new FuncValueConverter<string, string>(p => Path.GetFileName(p) ?? "");
    private static readonly CultureInfo _hungarian = CultureInfo.GetCultureInfo("hu-HU");

    private static readonly Dictionary<string, string> _names = new Dictionary<string, string>
    {
        [Staff.Szintia] = "Szintia",
        [Staff.Adam] = "Ádám",
        [Staff.Brigi] = "Brigi",
        [Staff.Veronika] = "Veronika",
        [Staff.Balint] = "Bálint",
        [Staff.Zsuzsa] = "Zsuzsa",
        [Staff.Lajos] = "Lajos",
        [Staff.Owner] = "Te"
    };

    public static string Name(string? id) => _names.GetValueOrDefault(id ?? "", "Nincs felelőse");

    /// <summary>The worker knows the names the owner gave, the ones above only count until it answers.</summary>
    public static void Rename(string id, string name) => _names[id] = name;

    public static string Model(string id) => id switch
    {
        "claude-opus-5-6" => "Opus 5.6, a legokosabb",
        "claude-sonnet-5-6" => "Sonnet 5.6, takarékosabb",
        "claude-haiku-5-5" => "Haiku 5.5, a leggyorsabb",
        _ => id
    };

    public static string Effort(string id) => id switch
    {
        "low" => "Alacsony (low)",
        "medium" => "Közepes (medium)",
        "high" => "Magas (high)",
        "xhigh" => "Nagyon magas (xhigh)",
        "max" => "Maximális (max)",
        _ => id
    };

    /// <summary>Everybody has a color, and it means the same person everywhere in the app.</summary>
    public static Color Color(string? id) => Avalonia.Media.Color.Parse(id switch
    {
        Staff.Szintia => "#C2477F",
        Staff.Adam => "#2F6F5E",
        Staff.Brigi => "#B4631B",
        Staff.Veronika => "#7A4FC0",
        Staff.Balint => "#2468B0",
        Staff.Zsuzsa => "#8A7414",
        Staff.Lajos => "#A8392F",
        _ => "#6B7773"
    });

    public static string Kind(OfficeItemKind? kind) => kind switch
    {
        OfficeItemKind.Result => "Eredmény",
        OfficeItemKind.ApprovalRequest => "Jóváhagyásra vár",
        OfficeItemKind.Question => "Kérdés",
        _ => "Értesítés"
    };

    public static string Letter(LetterKind? kind) => kind switch
    {
        LetterKind.Reply => "Válaszolni kell",
        LetterKind.Task => "Teendő",
        LetterKind.Invoice => "Számla",
        LetterKind.Info => "Tájékoztató",
        LetterKind.Ad => "Hirdetés",
        _ => "Besorolásra vár"
    };

    public static string Level(MemoryLevel level) => level switch
    {
        MemoryLevel.Core => "Szabály",
        MemoryLevel.LongTerm => "Tartós",
        _ => "Átmeneti"
    };

    public static string Memory(MemoryKind kind) => kind switch
    {
        MemoryKind.Fact => "Tény",
        MemoryKind.Preference => "Szokás, kívánság",
        MemoryKind.Rule => "Szabály",
        MemoryKind.Correction => "Javítás",
        _ => "Stílus-útmutató"
    };

    public static string Scope(string scope) => scope == MemoryEntry.Global ? "Mindenki" : Name(scope);

    public static string Document(DocumentType type) => type switch
    {
        DocumentType.Mail => "Bejövő e-mail",
        DocumentType.File => "Bejövő fájl",
        _ => "Kimenő dokumentum"
    };

    public static string Status(DocumentStatus status) => status switch
    {
        DocumentStatus.Waiting => "Feldolgozásra vár",
        DocumentStatus.Processing => "Feldolgozás alatt",
        _ => "Lezárva"
    };

    public static string Status(WorkStatus status) => status switch
    {
        WorkStatus.New => "Sorban áll",
        WorkStatus.Scheduled => "Időzítve",
        WorkStatus.Assigned => "Kiosztva",
        WorkStatus.InProgress => "Folyamatban",
        WorkStatus.InOffice => "Az Irodában",
        WorkStatus.Closed => "Lezárva",
        _ => "Elvetve"
    };

    public static string Source(string type) => type switch
    {
        "telegram" => "Telegram",
        "schedule" => "Ütemező",
        "office" => "Iroda",
        "gmail" => "Gmail",
        "file" or "copy" => "Fájl",
        "reminder" => "Emlékeztető",
        "guide" => "Stílus",
        "profile" => "Profil",
        "invoice" => "Iktató",
        "mandate" => "Megbízás",
        _ => "Munkatárs"
    };

    /// <summary>What Szintia may send without asking, in one sentence.</summary>
    public static string Mandate(Mandate mandate)
    {
        string _what = mandate.Scope == MandateScope.Replies ? "válaszlevelet" : "levelet";
        string _whom = mandate.Partners.Count == 0 ? "azoknak, akiknek innen már írtál" : "ezekre a címekre: " + string.Join(", ", mandate.Partners);
        return $"{Name(Staff.Szintia)} jóváhagyás nélkül is küldhet {_what} {_whom}. "
            + $"Ma eddig {mandate.SentToday} ment ki, naponta legfeljebb {mandate.DailyLimit} mehet. Lejár: {When(mandate.ExpiresAt)}.";
    }

    public static string Repeat(string? schedule) => schedule switch
    {
        "daily" => "naponta",
        "weekdays" => "hétköznaponként",
        "weekly" => "hetente",
        "monthly" => "havonta",
        _ => ""
    };

    public static string Money(decimal? amount, string currency)
    {
        if (amount == null) return "összeg nélkül";
        string _format = amount == decimal.Truncate(amount.Value) ? "N0" : "N2";
        return amount.Value.ToString(_format, _hungarian) + " " + (currency == "HUF" ? "Ft" : currency);
    }

    public static string Day(DateOnly? day) => day?.ToString("yyyy.MM.dd.", CultureInfo.InvariantCulture) ?? "-";

    public static string When(DateTime utc)
    {
        DateTime _local = utc.ToLocalTime();
        int _days = (_local.Date - DateTime.Today).Days;
        if (_days == 0) return "ma " + _local.ToString("HH:mm");
        if (_days == -1) return "tegnap " + _local.ToString("HH:mm");
        if (_days == 1) return "holnap " + _local.ToString("HH:mm");
        return _local.ToString(_local.Year == DateTime.Today.Year ? "MMM d. HH:mm" : "yyyy. MMM d. HH:mm", _hungarian);
    }
}
