using OwnCompany.Core;

namespace OwnCompany.Worker;

/// <summary>Fixed messages to the owner, hence Hungarian.</summary>
public static class Texts
{
    public const string CantProcess = "Ezt a kérést kétszer próbáltam, de nem sikerült feldolgoznom. Megfogalmaznád másképp?";
    public const string CantDecide = "Kétszer nekifutottam, de nem tudtam eldönteni, hogyan tovább. Mit tegyek vele?";
    public const string ColleagueFailed = "{0} kétszer próbálta, de nem sikerült neki: {1}\nPróbáljuk újra, vagy csináljuk másképp?";
    public const string BudgetUsedUp = "Elfogyott a mai tokenkeret. A kéréseid megvannak, holnap folytatom velük.";
    public const string LimitReached = "Elértük a Claude-előfizetésed keretét. A kéréseid megvannak, {0} után folytatom velük.";
    public const string Postponed = "Fogytán a Claude-előfizetésed kerete, ezért {0} {1} utánra tette, ami várhat. Ha valami mégis sürgős, jelöld annak az alkalmazásban.";
    public const string QuotaLine = "Claude-keret: az 5 órásból {0}, a hetiből {1} fogyott el.";
    public const string QuotaTight = "Most csak a sürgős feladatok indulnak, a többi {0} után.";
    public const string SignInNeeded = "Lejárt a Claude-bejelentkezés, ezért most áll a munka. Nyisd meg az OwnCompany beállításait a gépeden, és jelentkezz be újra.";
    public const string Paired = "Szia, {0} vagyok! Mostantól itt írhatsz nekem.";
    public const string BadName = "A név betűvel kezdődjön, és legfeljebb 24 karakter legyen. Betű, szóköz, pont, kötőjel és aposztróf lehet benne.";
    public const string NameTaken = "Ilyen nevű munkatársad már van.";
    public const string PromptEmpty = "A prompt nem lehet üres. Az eredetit bármikor visszaállíthatod.";
    public const string PromptTooLong = "A prompt túl hosszú, legfeljebb {0} karakter lehet. Minden feladatnál a kereted fogyasztja.";
    public const string UnknownModel = "Ezt a modellt vagy effortot nem ismerem.";
    public const string BadToken = "Ez nem tűnik bot tokennek. A BotFather üzenetéből a számmal kezdődő, kettőspontot tartalmazó sort másold ide.";
    public const string TokenRefused = "A Telegram nem fogadta el ezt a tokent. Másold ki újra a BotFather üzenetéből.";
    public const string TelegramDown = "Most nem érem el a Telegramot: {0}";
    public const string SignInFailed = "A bejelentkezés nem fejeződött be. Próbáld újra.";
    public const string InOffice = "Az Irodában vár rád egy {0} (#{1}): {2}";
    public const string OfficeEmpty = "Az Irodában most semmi nem vár rád.";
    public const string OfficeList = "Az Irodában vár rád:";
    public const string NothingOpen = "Nincs folyamatban lévő vagy időzített feladat.";
    public const string OpenList = "Folyamatban és időzítve:";

    public const string TodayOffice = "Az Irodában {0} dolog vár rád.";
    public const string TodayLetters = "Brigi ma {0} levelet nézett át, ebből {1} igényel tőled valamit.";
    public const string TodayDue = "Holnap estig lejár:";
    public const string TodayNothingDue = "Holnap estig nincs lejáró határidő.";
    public const string LetterInOffice = "Az Irodában vár egy levél, amivel dolgod van (#{0}): {1}";
    public const string LettersInOffice = "Az Irodában {0} új levél vár rád:";
    public const string DueSoon = "Közeleg a határidő: {0} (#{1})";
    public const string SortLetters = "{0} új levél besorolása";
    public const string CantSort = "Kétszer is megpróbáltam, de nem mindegyik levelet tudtam besorolni. Ezek az Iktatóban „Besorolásra vár” jelzéssel látszanak, ott te is besorolhatod őket.";
    public const string BadClientFile = "Ez nem az a fájl. A Google-nál „Desktop app” típusú klienst hozz létre, és annak a letöltött JSON-fájlját válaszd ki.";
    public const string GmailRefused = "A Google-bejelentkezés nem sikerült: {0}";
    public const string GmailNoAccess = "Nem kaptam jogot a levelek olvasásához. Jelentkezz be újra, és hagyd bejelölve az engedélyt.";
    public const string GmailApiOff = "A Google-projektedben nincs bekapcsolva a Gmail API. Kapcsold be, várj egy-két percet, és próbáld újra.";
    public const string GmailExpired = "Lejárt vagy visszavontad a Gmail-hozzáférést, ezért nem látom az új leveleket. Az OwnCompany beállításaiban tudsz újra bejelentkezni.";
    public const string GmailDown = "Most nem érem el a Gmailt: {0}";
    public const string GmailDone = "Kész, a postafiókod be van kötve. Ezt a lapot bezárhatod.";
    public const string GmailFailed = "A bejelentkezés nem sikerült. A részleteket az OwnCompany beállításainál látod.";
    public const string NoSubject = "(nincs tárgy)";

    public static string KindName(OfficeItemKind? kind) => kind switch
    {
        OfficeItemKind.Result => "eredmény",
        OfficeItemKind.ApprovalRequest => "jóváhagyási kérés",
        OfficeItemKind.Question => "kérdés",
        _ => "értesítés"
    };

    public static string StatusName(WorkStatus status) => status switch
    {
        WorkStatus.New => "új",
        WorkStatus.Scheduled => "időzítve",
        WorkStatus.Assigned => "kiosztva",
        WorkStatus.InProgress => "folyamatban",
        WorkStatus.InOffice => "az Irodában",
        WorkStatus.Closed => "lezárva",
        _ => "elvetve"
    };
}
