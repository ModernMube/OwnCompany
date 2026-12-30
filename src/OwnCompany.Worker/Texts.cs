using System.Globalization;
using OwnCompany.Core;

namespace OwnCompany.Worker;

/// <summary>Fixed messages to the owner, hence Hungarian.</summary>
public static class Texts
{
    private static readonly CultureInfo _hungarian = CultureInfo.GetCultureInfo("hu-HU");

    public const string CantProcess = "Ezt a kérést kétszer próbáltam, de nem sikerült feldolgoznom. Megfogalmaznád másképp?";
    public const string CantDecide = "Kétszer nekifutottam, de nem tudtam eldönteni, hogyan tovább. Mit tegyek vele?";
    public const string ColleagueFailed = "{0} kétszer próbálta, de nem sikerült neki: {1}\nPróbáljuk újra, vagy csináljuk másképp?";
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
    public const string TodayLetters = "Brigi ma {0} levelet és fájlt nézett át, ebből {1} igényel tőled valamit.";
    public const string TodayDue = "Holnap estig lejár:";
    public const string TodayNothingDue = "Holnap estig nincs lejáró határidő.";
    public const string LetterInOffice = "Az Irodában vár egy levél, amivel dolgod van (#{0}): {1}";
    public const string LettersInOffice = "Az Irodában {0} új levél vár rád:";
    public const string FileInOffice = "Új dokumentum vár az Irodában, döntsd el, mi legyen vele (#{0}): {1}";
    public const string FilesInOffice = "Az Irodában {0} új dokumentum vár rád, döntsd el, mi legyen velük:";
    public const string DueSoon = "Közeleg a határidő: {0} (#{1})";
    public const string SortLetters = "{0} új dokumentum átnézése";
    public const string CantSort = "Kétszer is megpróbáltam, de nem mindent tudtam átnézni. A fájlokat összefoglaló nélkül tettem eléd, a levelek az Iktatóban „Besorolásra vár” jelzéssel látszanak, ott te is besorolhatod őket.";
    public const string BadClientFile = "Ez nem az a fájl. A Google-nál „Desktop app” típusú klienst hozz létre, és annak a letöltött JSON-fájlját válaszd ki.";
    public const string GmailRefused = "A Google-bejelentkezés nem sikerült: {0}";
    public const string GmailNoAccess = "Nem kaptam jogot a levelek olvasásához. Jelentkezz be újra, és hagyd bejelölve az engedélyt.";
    public const string GmailApiOff = "A Google-projektedben nincs bekapcsolva a Gmail API. Kapcsold be, várj egy-két percet, és próbáld újra.";
    public const string GmailExpired = "Lejárt vagy visszavontad a Gmail-hozzáférést, ezért nem látom az új leveleket. Az OwnCompany beállításaiban tudsz újra bejelentkezni.";
    public const string GmailDown = "Most nem érem el a Gmailt: {0}";
    public const string GmailDone = "Kész, a postafiókod be van kötve. Ezt a lapot bezárhatod.";
    public const string GmailFailed = "A bejelentkezés nem sikerült. A részleteket az OwnCompany beállításainál látod.";
    public const string CalendarName = "OwnCompany határidők";
    public const string CalendarApiOff = "A Google-projektedben nincs bekapcsolva a Google Calendar API. Kapcsold be, várj egy-két percet, és a határidők maguktól bekerülnek.";
    public const string CalendarDown = "Most nem tudom frissíteni a naptárat: {0}";

    public const string LetterSent = "Elment a levél: {0}. Címzett: {1}";
    public const string LetterNotSent = "Nem ment el ez a levél: {0} (#{1}). {2}";
    public const string LetterRefused = "A Gmail nem fogadta el a levelet, a hibakódja {0}. Nézd meg a címzettet, és próbáld újra.";
    public const string LetterUnsure = "Megszakadt a kapcsolat küldés közben, és nem találom a levelet az elküldöttek között. Nézd meg a Gmailben, és csak akkor küldd el újra, ha ott sincs.";
    public const string LetterChanged = "A levél eltér attól, amit jóváhagytál, ezért nem küldtem el.";
    public const string CantSend = "Nincs engedélyem levelet küldeni ebből a postafiókból. A Beállításokban, a Gmailnél tudod megadni.";
    public const string BadRecipient = "A címzett nem jó e-mail-cím. Több címet vesszővel válassz el.";
    public const string LetterEmpty = "A levélnek tárgy és szöveg is kell.";
    public const string AnswerTo = "Válasz a(z) {0} számú levélre.";
    public const string ApprovalWaits = "Három napja vár a jóváhagyásodra: {0} (#{1})";

    public const string StoppedByAdam = "Leállítottam, mert közben változott a feladat.";
    public const string WorkFileGone = "Ez a fájl már nincs meg.";

    public const string MandateNone = "Most nincs megbízásom, minden levélhez a te jóváhagyásod kell az Irodában.";
    public const string MandateHelp = "Megbízás adása: /megbizas és hogy hány napra, például /megbizas 7. Így csak válaszlevelet küldhetek, és csak olyannak, akinek innen már írtál, naponta legfeljebb {0} levelet. Mást a Beállításokban adhatsz meg. Visszavonás: /visszavon";
    public const string MandateLine = "Megbízásod szerint {0} küldhetek jóváhagyás nélkül, {1} Naponta legfeljebb {2} levelet, ma eddig {3} ment ki. Eddig érvényes: {4}. Visszavonás: /visszavon";
    public const string MandateReplies = "válaszlevelet";
    public const string MandateLetters = "levelet";
    public const string MandateKnown = "csak olyannak, akinek innen már írtál.";
    public const string MandateNamed = "csak nekik: {0}.";
    public const string MandateRevoked = "Visszavontam a megbízást. Mostantól megint minden levélhez a te jóváhagyásod kell.";
    public const string MandateStopped = "Ezt nem vettem figyelembe, mert később visszavontad. Ha mégis kell, írd meg újra.";
    public const string MandateOver = "Ez a megbízás már lejárt, mire megkaptam.";
    public const string MandateDays = "A megbízás 1 és {0} nap közötti időre szólhat.";
    public const string MandateLimit = "Naponta 1 és {0} közötti levelet engedhetsz meg.";
    public const string MandateBadPartner = "Az egyik cím nem jó. Teljes e-mail-címeket adj meg, vesszővel elválasztva.";
    public const string MandateEnded = "A megbízás lejárt vagy visszavontad, mielőtt a levél elindult volna.";
    public const string MandateSent = "A megbízásod alapján elküldtem ezt a levelet: {0}. Címzett: {1}. Az Irodában megnézheted (#{2}).";
    public const string MandateSentTitle = "Megbízásból elküldve: {0}";
    public const string MandateSentFacts = "Iktatószám: {0}";
    public const string MandateSentText = "Ezt a levelet a megbízásod alapján küldtem el.\n\nCímzett: {0}\nTárgy: {1}\n\n{2}";
    public const string HeldRecipient = "nem pontosan egy címzettje van";
    public const string HeldSeen = "ez a feladat már járt nálad";
    public const string HeldNotReply = "a megbízás csak válaszlevélre szól";
    public const string HeldOtherAddress = "a válasz más címre menne, mint ahonnan a levél jött";
    public const string HeldPartner = "a megbízás erre a címzettre nem szól";
    public const string HeldAnswered = "erre már ment vagy próbált menni egy levél";
    public const string HeldGaps = "hiányos";
    public const string HeldSecret = "jelszó, kulcs, kártyaszám vagy bankszámlaszám lehet benne";
    public const string HeldLimit = "elfogyott a mai keret";
    public const string HeldByAdam = "előbb neked kell látnod";

    public const string MemoryNeedsYes = "Ezt csak te törölheted. Ha tényleg felejtsük el, írd ezt: /felejt {0}";
    public const string MemoryOwnerOnly = "Szabályt és stílus-útmutatót csak te írhatsz, a Memória lapon. Szabályt itt is adhatsz: /szabaly és a szövege.";
    public const string MemoryNobody = "Nincs ilyen munkatárs.";
    public const string MemoryEmpty = "Üres szöveget nem tudok megjegyezni.";
    public const string MemoryTooLong = "Ez túl hosszú, legfeljebb {0} karakter lehet.";
    public const string MemorySecret = "Ebben jelszó, kártyaszám, bankszámlaszám vagy kulcs van. Ilyet nem jegyzek meg.";
    public const string CoreFull = "A szabályok együtt legfeljebb {0} karakteresek lehetnek, mert minden feladatnál elolvassa őket mindenki. Rövidíts vagy vonj vissza egyet.";
    public const string MemoryGone = "Nincs ilyen számú bejegyzés.";
    public const string MemoryHasNewer = "Ezt nem tudom visszahozni, mert újabb változat van helyette, vagy már törlődött.";
    public const string MemoryOften = "Ezt mostanában sokszor használtuk: „{0}” Ha maradjon meg végleg, írd ezt: /megjegyez {1}";
    public const string MemorySaved = "Megjegyeztem (#{0}): {1}";
    public const string MemoryForgotten = "Elfelejtettem (#{0}).";
    public const string RuleSaved = "Mostantól ez szabály (#{0}): {1}";
    public const string RuleHelp = "Új szabály: /szabaly és a szövege. Meglévő átírása: /szabaly #12 és az új szöveg.";
    public const string NoRules = "Még nincs szabályod.";
    public const string MemoryNothing = "Még semmit nem jegyeztünk meg.";
    public const string MemoryCommandHelp = "Írd mögé a bejegyzés számát is, a /memoria listában találod.";
    public const string WritingGuide = "Veronika hangnem-útmutatója";
    public const string CodeGuide = "Bálint kódstílus-útmutatója";
    public const string StyleNeedsMail = "Ehhez a Gmail-fiókodat kell bekötni a Beállításokban.";
    public const string StyleNoFolder = "Nem találom ezt a mappát.";
    public const string StyleUnderWay = "Már készül egy útmutató, vagy az Irodában vár rád. Előbb azt zárd le.";
    public const string StyleFewLetters = "Kevés olyan elküldött levelet találtam, amit te írtál. Legalább három kell.";
    public const string StyleNoCode = "Ebben a mappában nem találtam olyan kódot, amiből tanulni lehet.";
    public const string StyleFailed = "Nem készült el az útmutató: {0}\nHa válaszolsz, újra megpróbálom.";

    public const string MorningTitle = "Reggeli összefoglaló";
    public const string EveningTitle = "Esti összefoglaló";
    public const string LettersOfDay = "Brigi az elmúlt 24 órában {0} levelet és fájlt nézett át, ebből {1} igényel választ vagy teendőt.";
    public const string DueToday = "Ma lejár:";
    public const string NothingDueToday = "Ma nincs lejáró határidő.";
    public const string RemindersToCome = "Beállított emlékeztetők:";
    public const string WhileQuiet = "Ez érkezett a csendes idő alatt:";
    public const string AlwaysQuiet = "A csendes idők együtt az egész hetet lefedik, ezért egyiket sem veszem figyelembe.";
    public const string HoursUnclear = "Az Időzítés részben ezt nem tudom követni:";

    public const string ProfileTitle = "A tulajdonos profilja";
    public const string ProfileAsk = "Szeretnélek jobban megismerni, hogy a lehető legjobban intézhessem a mindennapi ügyeidet. Ehhez {0} rövid kérdésem lenne. Mikor lenne rá néhány perced? Írj egy időpontot, vagy azt, hogy most.";
    public const string ProfileIntro = "Köszönöm, hogy időt szánsz rám! Ahol betűk vannak, elég egy betűt írnod, de a saját szavaiddal is válaszolhatsz. A „kihagyom” átugorja a kérdést, és ha közben más dolgod akad, szólj, és később folytatjuk.";
    public const string ProfileGoOn = "Folytassuk ott, ahol abbahagytuk.";
    public const string ProfileWaits = "Ha folytathatjuk, ez a kérdés vár rád:";
    public const string ProfileLast = "Köszönöm, ez volt az utolsó kérdés. Összeállítom a profilodat, és szólok, ha kész.";
    public const string ProfileReady = "Elkészült a profilod, mostantól ehhez igazodom. A /profil paranccsal elolvashatod, és ha valamit rosszul látok benne, csak írd meg.";
    public const string ProfileRaw = "Nem sikerült összefoglalnom a válaszaidat, ezért egyelőre magukhoz a válaszokhoz igazodom. Napi összefoglalót és csendes időt ezekből még nem tudok beállítani. A /profil paranccsal megnézheted őket.";
    public const string ProfileFixed = "Átírtam a profilodat. {0}";
    public const string ProfileSame = "Átnéztem a profilodat, de nem találtam benne, mit kellene átírni. A /profil paranccsal elolvashatod.";
    public const string ProfileNotFixed = "Nem sikerült átírnom a profilodat. Megfogalmaznád másképp, mi változzon benne?";
    public const string ProfileHelp = "Ha valami nem stimmel, írd meg, és átírom. A kérdéseket a /profil újra paranccsal kezdjük elölről.";
    public const string ProfileWritten = "Most állítom össze a profilodat, szólok, ha kész.";
    public const string ProfileBuild = "Profil összeállítása";
    public const string ProfileFix = "Profil átnézése";
    public const string ProfileFirst = "Elkészült a válaszaidból.";
    public const string ProfileSkipped = "(kihagyta)";

    public const string CantAnswer = "Nem tudok válaszolni a kérdésre.";
    public const string NoSourceFor = "Ehhez nem találtam hivatalos forrást: {0}";
    public const string ResearchCut = "a kutatás a vége előtt megszakadt, lehet, hogy nem teljes";
    public const string Sources = "Források:";

    public const string RecordInvoice = "Számla: {0}";
    public const string InvoiceUnclear = "Kétszer is megpróbáltam, de nem tudtam felvenni ezt a számlát. Írd meg, mi a sorszáma, az összege és a határideje, vagy vedd fel te a Pénzügy lapon.";
    public const string BillRecorded = "Felvettem: {0}";
    public const string NothingRecorded = "Nem volt mit felvenni: {0}";
    public const string BillToPay = "{0} felvett egy fizetendő tételt: {1}. Határidő: {2}";
    public const string NoDue = "nincs megadva";
    public const string BillDue = "Fizetési határidő közeleg: {0}. Eddig: {1}";
    public const string BillOverdue = "Lejárt a fizetési határidő: {0}. Eddig kellett volna: {1} Ha már kifizetted, jelöld a Pénzügy lapon.";
    public const string BillNotIn = "Lejárt a határideje egy kimenő számlának: {0}. Eddig kellett volna megérkeznie: {1}";
    public const string BillEvent = "Fizetni: {0}";
    public const string BillInEvent = "Várt bevétel: {0}";
    public const string BillsToPay = "Fizetendő:";
    public const string BillsToCome = "Várt bevétel:";
    public const string NoBills = "Nincs nyitott számla vagy befizetés.";
    public const string IsLate = "(lejárt)";
    public const string BillNeedsPartner = "Add meg, kitől jött vagy kinek szól.";
    public const string BillNeedsAmount = "Az összeg hiányzik vagy nem jó. Csak adónál maradhat üresen.";
    public const string BillBadCurrency = "A pénznem három betű, például HUF vagy EUR.";
    public const string BillTwice = "Ez már szerepel a könyvben: {0}.";
    public const string NoAmount = "összeg nélkül";

    public const string CodeNoGit = "Ez nem git-tároló. Azt a mappát válaszd ki, amelyikben a .git van.";
    public const string CodeLongCheck = "A parancs egyetlen sor legyen, legfeljebb 300 karakter.";
    public const string CodeSameName = "Már van egy {0} nevű projekt másik mappából.";
    public const string CodeUnknown = "Nincs ilyen projekt a Beállításokban: {0}";
    public const string CodeNoCommit = "Ebben a projektben még nincs commit, vagy nem tudom olvasni: {0}";
    public const string CodeGone = "Ez a kód már nincs meg, vagy már átvetted.";
    public const string CodeNotTried = "A program feljegyzése: ezen a változaton nem futott ellenőrzés.";
    public const string CodeCheckOk = "A program feljegyzése: az ellenőrzés sikeresen lefutott ezen a változaton.";
    public const string CodeCheckBad = "A program feljegyzése: az ellenőrzés hibával zárult ezen a változaton.";

    public const string FromOwner = "tulajdonos";
    public const string WorkWith = "Dokumentum: {0}";
    public const string MadeFor = "A(z) {0} számú dokumentumhoz készült.";
    public const string SameFile = "Ezt a fájlt már iktattam, nem kapott új számot: {0}. A száma: {1}.";
    public const string FileStuck = "Nem tudtam átvenni a sendboxból ezt a fájlt: {0}. {1} Ott marad, később újra próbálom.";
    public const string FileLost = "Nem találom a(z) {0} számú dokumentum fájlját a gépen, ezért nem került az irattárba: {1}. Ha megvan, add át újra Briginek.";
    public const string NoFile = "Ennek a dokumentumnak nincs meg a fájlja.";
    public const string DocumentBusy = "Nyitott feladat vagy épp kimenő levél tartozik hozzá, ezért nem töröltem. Várd meg, amíg kész, vagy előbb állítsd le a feladatot.";
    public const string CopyInTheWay = "Az előkeresett másolatát módosítottad, ezért semmit nem töröltem. Tedd át máshová, vagy döntsd el az Irodában, mi legyen vele, ha már rákérdeztem: {0}";
    public const string CopyChanged = "Módosított másolat: {0}";
    public const string CopyQuestion = "A(z) {0} előkeresett másolatát módosítottad, ezért nem töröltem. Mi legyen vele? Itt van: {1}\n\nAz eredeti változatlanul az irattárban van.";
    public const string NasNotSet = "Még nincs beállítva a NAS. Az OwnCompany beállításaiban tudod megadni.";
    public const string NasNotHome = "Ez nem otthoni hálózati IP-cím. Ilyet adj meg: 192.168.1.10";
    public const string NasNeedsShare = "Add meg a megosztott mappa nevét is, perjel nélkül.";
    public const string NasSilent = "A NAS nem válaszol ezen a címen. Nézd meg, hogy be van-e kapcsolva, és engedélyezve van-e rajta az SMB 2 vagy 3. Ha a macOS a helyi hálózat elérésére kért engedélyt, azt is meg kell adnod.";
    public const string NasBadLogin = "A NAS nem fogadta el a felhasználónevet vagy a jelszót.";
    public const string NasNoShare = "Nincs ilyen megosztott mappa a NAS-on: {0}";
    public const string NasNoRight = "Ennek a felhasználónak nincs írási joga a megosztott mappában.";
    public const string NasFull = "Betelt a NAS.";
    public const string NasBadCopy = "A másolat nem egyezik az eredetivel.";
    public const string NasProblem = "A NAS hibát jelzett: {0}";
    public const string NasDown = "Egy napja nem sikerül elérnem a NAS-t. A dokumentumok addig a gépeden maradnak. {0}";
    public const string NoSubject = "(nincs tárgy)";

    public static string Money(decimal? amount, string currency)
    {
        if (amount == null) return NoAmount;
        string _format = amount == decimal.Truncate(amount.Value) ? "N0" : "N2";
        return amount.Value.ToString(_format, _hungarian) + " " + (currency == "HUF" ? "Ft" : currency);
    }

    public static string LevelName(MemoryLevel level) => level switch
    {
        MemoryLevel.Core => "Szabályok",
        MemoryLevel.LongTerm => "Tartós",
        _ => "Átmeneti"
    };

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
