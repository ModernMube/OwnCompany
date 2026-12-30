# OwnCompany

Egy kis cég, amelyet szoftverügynökök visznek. A tulajdonos Szintiával beszél Telegramon, ő továbbadja a munkát.
Ádám kiosztja a feladatokat és átnézi az eredményt, ami pedig elkészül, az asztali alkalmazásban a tulajdonos Irodájába kerül.
Brigi a titkárnő: minden bejövő és kimenő iratot iktat, és rendben tartja az irattárat. A terv 0–6. fázisa kész.
Veronika ír, Lajos utánanéz a dolgoknak, Bálint kódol, Zsuzsa vezeti a könyvet. Levél csak akkor megy ki, ha a tulajdonos az Irodában jóváhagyta, vagy ha belefér a Szintiának adott megbízásba. Közzétenni itt egyelőre senki nem tud semmit.

A funkciókat és a használatot a honlap mutatja be: **https://modernmube.github.io/OwnCompany/** (a forrása a [webpage](webpage) mappában van). Az adatkezelésről a [PRIVACY.md](PRIVACY.md) szól, angolul.

![A Munkaterület: felül a hét munkatárs, alattuk a feladatok négy oszlopban. Veronika és Ádám dolgozik.](webpage/kepek/ablak-munkaterulet.webp)

| Projekt | Hol fut | Feladata |
| --- | --- | --- |
| `OwnCompany.Core` | mindkettőn | közös modellek és az SQLite-segédosztály |
| `OwnCompany.Relay` | VPS | fogadja és tárolja a Telegram-üzeneteket, elküldi a válaszokat és az emlékeztetőket |
| `OwnCompany.Worker` | főgép | feladatlista, eseménynapló, ütemező, postafiók, kimenő kapu, iktató, irattár és maguk az ügynökök |
| `OwnCompany.App` | főgép | a tulajdonos ablaka: Iroda (ami döntésre vár), Munkaterület (ki min dolgozik), Iktató (minden bejövő és kimenő irat), Memória (amire a cég emlékszik) és Pénzügy (amit ki kell fizetni) |

A relay csak azután igazolja vissza az üzenetet a Telegramnak, hogy elmentette, és a VPS-en csak akkor lesz kézbesített, ha a worker már
feladatként eltárolta. A chatazonosító és az üzenetazonosító párja egyedi a feladatlistában, így egy újraküldés nem változtat semmin.
Válasz kétszer is kimehet, ha a VPS éppen a küldés és a feljegyzés közötti pillanatban áll le.

Az alkalmazás az adatmappában lévő `worker.sock` fájlon át beszél a workerrel, hálózati portot nem nyit. Egy kivétel van,
a Google-bejelentkezés: ahhoz néhány percre helyi port kell, amíg a böngésző visszatér. Az ablak bezárása
csak a tálcára rejti az alkalmazást, az ikonja addig marad ott, amíg a cég dolgozik.

Ha egy feladat kétszer nem sikerül, kérdés lesz belőle az Irodában.

## Fordítás és tesztek

```bash
dotnet test --solution OwnCompany.slnx
```

A tesztek az igazi relayt és workert indítják el, hamis Telegram-, Gmail- és Claude-kiszolgálóval szemben, kulcs nem kell hozzájuk.
A Claude Code programot helyettesítő szkripthez `python3` szükséges.
A `SCREENSHOTS=<mappa>` beállítással elmentik, hogyan nézett ki az ablak.

Az `src/Assets` portréi változtatás nélkül épülnek be az alkalmazásba. Ha kicserélsz egyet, elég újrafordítani.

## Futtatható változat

A GitHubon az Actions lapon a „Build the program” sornál a Run workflow gomb fordítja le a programot, magától nem indul el. A futás oldalának alján,
az Artifacts résznél 90 napig tölthető le az öt csomag. Külön telepített .NET nem kell hozzájuk, Claude Code igen.

| Rendszer | Csomag | Mit kell elindítani |
| --- | --- | --- |
| Windows (x64) | `OwnCompany-0.3.0-windows-x64.zip` | `OwnCompany.App.exe` |
| Windows (ARM64) | `OwnCompany-0.3.0-windows-arm64.zip` | `OwnCompany.App.exe` |
| macOS (Apple Silicon) | `OwnCompany-0.3.0-macos-arm64.zip` | `OwnCompany.app` |
| Linux (x64) | `OwnCompany-0.3.0-linux-x64.tar.gz` | `OwnCompany.App` |
| Linux (ARM64) | `OwnCompany-0.3.0-linux-arm64.tar.gz` | `OwnCompany.App` |

A mappa fájljait együtt kell tartani, mert az alkalmazás a mellette lévő workert indítja el. A verziószám a `Directory.Build.props` fájlból jön.
A csomagok nincsenek fejlesztői tanúsítvánnyal aláírva, ezért a macOS és a Windows első indításkor figyelmeztet. macOS-en a Rendszerbeállítások
Adatvédelem és biztonság lapján lehet engedélyezni, Windowson a További információ, majd a Futtatás mindenképpen gombbal.

## Futtatás egy gépen

```bash
dotnet run --project src/OwnCompany.App
```

Az alkalmazás magától elindítja a workert, és első induláskor végigvezet a beállításon:

1. Claude: az ügynökök a [Claude Code](https://code.claude.com/docs/en/setup) programban futnak, a tulajdonos saját előfizetésével.
   A bejelentkezést az alkalmazás a böngészőben nyitja meg. A gépen lévő API-kulcsokat és Console-bejelentkezéseket szándékosan elrejti előle,
   és leállítja a futást, ha az az előfizetés keretén túl már külön pénzbe kerülne.
2. Telegram: hozz létre egy botot a [@BotFather](https://t.me/BotFather) segítségével, és illeszd be a tokenjét. Utána küldd el a botnak azt a kódot, amelyet az
   alkalmazás mutat, ebből tudja meg, ki a tulajdonos. Ez a lépés ráér, feladatot az alkalmazásban is lehet adni.
3. Gmail és naptár: szintén ráér. Lásd lejjebb.
4. Irattár a NAS-on: ez is ráér, addig az iratok ezen a gépen maradnak.

A bot tokenje, a Google-kliens, a Google-bejelentkezés és a NAS jelszava a macOS Kulcskarikába kerül (`OwnCompany` néven), más rendszeren egy olyan fájlba, amelyet csak a felhasználó olvashat. A beállítás
a Beállítások gombbal később is megnyitható. Az előfizetés a tulajdonos saját használatára szól: egy másoknak készülő változathoz
API-kulcs kellene.

A worker macOS-en a `~/Library/Application Support/OwnCompany` mappában tartja az adatait. Az ott lévő `worker.json` felülírja az
`appsettings.json` értékeit, így a személyes beállítások nem kerülnek a repóba. A tálcamenüből és az ablak Leállítás gombjával
a cég és az alkalmazás együtt áll le, a macOS Kilépés parancsa csak az ablakot teszi el.

## Levelek

A Google minden programtól saját klienst kér. A beállítás Gmail-kártyája végigvezet rajta: kell egy projekt a Google Cloud
Console-ban, bekapcsolt Gmail API és Google Calendar API, egy saját használatú alkalmazás és egy Desktop app típusú kliens. A letöltött JSON-t az
alkalmazásban kell kiválasztani, ezután jön a bejelentkezés a böngészőben. Az External típusú alkalmazást közzé is kell tenni: amíg Testing állapotban van, a Google
[7 nap után megszünteti a bejelentkezést](https://developers.google.com/identity/protocols/oauth2#expiration).

A postafiókhoz a program a `gmail.readonly` és a `gmail.send` jogot kéri, tehát törölni és címkézni nem tud. A besorolást a saját iktatónk tárolja.
Aki még a levélküldés előtt jelentkezett be, annak egyszer újra be kell lépnie, addig a leveleket meg lehet írni, de elküldeni nem.

A worker `MailMinutes` (10) percenként néz bele a postafiókba, a bejelentkezés pillanatától kezdve. Amit a Gmail
a Promotions, a Social vagy a Forums fülre tett, azt le sem tölti. A többit Brigi kapja meg, tízesével, és olvasás közben nincs
eszköze, így egy levél nem tudja rávenni semmire. A tájékoztatókat és a hirdetéseket ezután eldobja, csak a Gmail-azonosítójuk marad meg, hogy ne jöjjenek be
újra. A többi levél `B-2026/0001` formájú számot kap, a teljes levél pedig az adatmappa `documents` mappájába kerül.
Egy levél és a mellékletei együtt egy irat.
Amelyik levélre válaszolni kell, vagy más teendő van vele, és amelyiknek határideje van, az a tulajdonos asztalára kerül, és egy nappal a határidő
előtt emlékeztető jön. A besorolást az Iktatóban át lehet írni, Brigi ezt a feladó következő levelénél megkapja. Telegramon a `/ma` felsorolja,
mi vár a tulajdonosra, ehhez sem kell modell.

## Levélküldés

Veronika megírja a vázlatot, Ádám átnézi, és levélként a tulajdonos asztalára teszi: címzett, tárgy, szöveg. Az Irodában mindhárom átírható,
és a tulajdonos egyedül is írhat levelet. A címnek a tulajdonos szavaiból, a memóriából vagy az iktatóból kell származnia, a kitaláltat a program visszautasítja. Ha egy
vázlathoz 72 óráig senki nem nyúl, Szintia egyszer szóba hozza.

Megbízás nélkül (lásd lejjebb) az Elküldöm gomb az egyetlen jóváhagyás. Egyik ügynöknek sincs hozzá eszköze, és Telegramról sem lehet megtenni. Ami abban a pillanatban a képernyőn volt, az
`K-` számot kap és lezárul, az adatbázis triggerei (`CompanyDb.cs`) nem engedik módosítani. A `Mail/OutboundGate.cs` küldi el, innen és csak innen megy ki
bármi. A válasz az eredeti levél beszélgetésébe kerül.

Ha a Google visszautasítja a levelet, az az okkal együtt visszakerül az asztalra. Ha nem világos, hogy kiment-e (időtúllépés, összeomlás), a kapu megkeresi az elküldött
levelek között, néhányszor, `SentCheckSeconds` (15) másodperces szünetekkel. Ugyanazt a jóváhagyást soha nem küldi el kétszer: a meg nem talált levél is visszakerül, és a tulajdonos dönt.

Mellékletet és másolatot (cc) még nem lehet küldeni.

### Megbízás

A tulajdonos a beállításokban megengedheti Szintiának, hogy a gomb nélkül küldjön levelet: csak választ vagy új levelet is, a megadott címekre (ha nincs megadva cím, akkor
bárkinek, akinek a tulajdonos innen már küldött levelet), legfeljebb 30 napig és naponta legfeljebb 20-at. Telegramon a `/megbizas 7` a legszűkebbet adja: válasz ismert partnereknek,
7 napig, naponta 5. Egyszerre egy megbízás élhet. Az alkalmazásban a „Visszavonom”, Telegramon a `/visszavon` azonnal megszünteti, és az a levél, amelyik még nem ment el, visszakerül az asztalra.

A megbízás csak az utolsó lépést váltja ki: levélre senki nem válaszol, ha a tulajdonos nem kérte. A `Storage/MandateStore.cs` egyszerű szabályok alapján dönt, ebbe egyik modellnek sincs beleszólása, és
megbízást adni egyik ügynök sem tud. A levél ugyanúgy az Irodában vár, az okkal együtt, ha nem egy címzettje van, ha máshová menne, mint
ahonnan a levél jött, ha hiányzik belőle valami, ha jelszó vagy bankszámlaszám lehet benne, ha már járt a tulajdonos asztalán, vagy ha arra a levélre egyszer már ment válasz. Ádám is visszatarthat egy levelet, átengedni nem tud. A
kapu és az adatbázis a küldés előtt újra ellenőrzi, hogy él-e még a megbízás. Ami kiment, utólag a teljes szövegével megjelenik az Irodában.

## Memória

A memória szabályait a `Storage/MemoryStore.cs` és az adatbázis triggerei tartatják be, nem a promptok. Három szint van:

| Szint | Mi kerül bele | Ki írhatja | Mikor tűnik el |
| --- | --- | --- | --- |
| Szabály (Core) | mindenkinek vagy egy munkatársnak szóló szabály, minden promptban benne van, összesen 2000 karakter | a tulajdonos | ha a tulajdonos visszavonja; minden változata megmarad |
| Tartós (LongTerm) | tények, szokások, javítások, stílus-útmutatók | a tulajdonos, vagy Szintia a tulajdonos üzenetéből | csak ha a tulajdonos kéri |
| Átmeneti (ShortTerm) | ami néhány napig számít | ugyanők | ha 14 napig nem kellett |

Az elfelejtett bejegyzést 30 napig vissza lehet hozni. A program szöveget soha nem ír át, a régi helyére új változat kerül. Ha egy átmeneti bejegyzés 30 napon belül 5
feladathoz kellett, a program felajánlja, hogy maradjon meg. A szabályokat a munkatárs mindig megkapja, a többiből csak azt, amit a teljes szövegű keresés
a feladathoz talál, a tulajdonos szokásait és a legutóbbi néhányat.

Menteni csak Szintiának van eszköze, és az is letiltódik az adott futásban, amint feladatokat nézett meg, mert azokban idegen szövege is lehet. Hogy mi lett elmentve, azt a program
teszi hozzá a válaszához. Jelszót, kulcsot, kártya- és számlaszámot a tulajdonostól sem fogad el. Ezek a parancsok modell nélkül futnak le:
`/memoria` (lista), `/szabaly` (új szabály, vagy `/szabaly #12` és az új szöveg), `/felejt 12`, `/megjegyez 12` (maradjon meg végleg).

Stílus-útmutató a Memória lap Stílus tanulása gombjával készül: Veronikáé legfeljebb 25 elküldött levélből, Bálinté egy mappa 8 forrásfájljából.
Az útmutató az Irodába kerül, és csak elfogadás után használják. Ha a tulajdonos 3 levélnél is átírta a vázlatot, Veronika magától készít egy jobb változatot.

## A tulajdonos profilja

Amíg nincs profil, Szintia 8 és 20 óra között magától, máskor a tulajdonos üzenete után megkérdezi, mikor érne rá 20 rövid kérdésre, naponta legfeljebb egyszer. Mehet rögtön, egy megadott időpontban, vagy későbbre halasztva.
A kérdések az `Agents/ProfileQuestions.cs` fájlban vannak, a szövegük szabadon átírható. A betűvel adott válasz és a „kihagyom” modell nélkül megy tovább, a szabad szöveget Szintia nézi meg,
mert az lehet egy közbevetett kérés is. Félbehagyni bármikor lehet, a válaszok megmaradnak.

A válaszokból a `profil.md` készül az adatok mappájában. Az eleje írja le, hogyan bánjon Szintia a tulajdonossal, ezt minden üzenetnél megkapja. Alatta a 20 válasz és a változások listája áll.
A fájl kézzel is szerkeszthető. Más munkatárs nem látja, és nem ad semmire jogot: levél továbbra is csak jóváhagyással vagy megbízással megy ki.

Ha legalább egy nap és 10 új üzenet eltelt az utolsó átnézés óta, Szintia összeveti a profilt azzal, amit a tulajdonos írt, és csak azt írja át, ami már nem illik rá. Ha a tulajdonos szól, hogy valami nem
stimmel, azonnal átírja. A `/profil` megmutatja a profilt, a `/profil újra` elölről kezdi a kérdéseket.

A profil `## Időzítés` részét a program is követi, token nélkül:

```
- Reggeli összefoglaló: 07:30
- Esti összefoglaló: hétköznap 18:00
- Csendes idő: 19:00-07:00
- Csendes idő: vasárnap egész nap
```

Az összefoglaló azt sorolja fel, mi vár az Irodában, hány levél jött, mi jár le, és milyen emlékeztetők jönnek. A fő gép küldi: ha ki volt kapcsolva, legfeljebb 4 óra késéssel még elmegy, utána aznap kimarad.
A csendes időben csak az jön át, amit a tulajdonos kért: a válasz az üzenetére és az általa beállított emlékeztető. A többi értesítés a csendes idő végén, egy üzenetben érkezik. A program saját
emlékeztetői közül a határidőről szóló a csendes idő elé kerül, a többi utána.

## Folyamatban lévő feladat módosítása

A tulajdonos a Munkaterületen a feladatnál írhatja be, mi legyen másképp, vagy Szintiának mondja, aki a `work_change` eszközzel adja tovább. A változás Ádám feladatához kerül, és a sorában mindent
megelőz, akkor is, ha fogytán a keret. Ádám a `work_stop` eszközzel leállítja, aki már hiába dolgozik, és újra kiadja a munkát. Minden munkatárs másodpercenként megnézi, hogy a feladata
az övé-e még (`WorkStore.IsTakenAway`), ha nem, a program leállítja a Claude Code folyamatát. Az elvetett vagy lezárt feladat ugyanígy véget vet az alatta lévő futásoknak.
Bálint a már meglévő kódból folytatja, a többiek elölről kezdik.

## Kutatás

Lajos a Claude Code saját `WebSearch` eszközével keres, az oldalakat pedig a mi eszközünkkel nyitja meg (`Web/WebReader.cs`). A válaszát a program rakja össze olyan
állításokból, amelyeknek forrásuk van: az oldalt abban a futásban megnyitotta, az idézet szó szerint ott áll rajta, és az állítás minden száma benne van az
idézetben. Minden mást, amit ír, a program eldob, és ha egyetlen igazolt állítás sincs, a válasz az, hogy nem tudja megmondani. Azt a program nem tudja ellenőrizni, hogy az
idézet tényleg azt jelenti-e, amit az állítás mond, és hogy elég hivatalos-e az oldal, ezért az idézetek ott vannak a válasz alatt.

Csak a keresési találatokból, a feladatból vagy egy megnyitott oldalról származó címet lehet megnyitni, az otthoni hálózaton lévőt nem. Böngésző nincs mögötte, a
szkriptet igénylő oldalakat nem tudja elolvasni.

## Kód

Bálint azokon a git-tárolókon dolgozik, amelyeket a tulajdonos a beállításokban hozzáadott. Minden feladat saját másolatot kap saját ággal az adatmappa `code` mappájában (`Code/CodeRoom.cs`),
az utolsó commitból, így a figyelmen kívül hagyott és a nem commitolt fájlok soha nem kerülnek oda. A feladat lezárásakor a másolat törlődik.

Egyetlen dolgot futtathat, azt az ellenőrző parancsot, amelyet a tulajdonos a projekthez megadott (például `dotnet test`), ahányszor csak akarja. A `Code/Sandbox.cs` a macOS
`sandbox-exec` programjával zárja körbe: csak a másolatba és egy ideiglenes mappába írhat, a tulajdonos mappái közül csak a csomagok gyorsítótárát olvashatja, és nincs hálózata. Ezért azokat a csomagokat, amelyek még
nincsenek a gyorsítótárban, nem lehet visszaállítani, és a tárolóban nem szereplő `node_modules` sincs ott. Más rendszeren semmi nem fut. Az ellenőrzés `CheckTimeoutMinutes` (10) perc után vagy
`CheckMemoryMb` (8192, másodpercenként kétszer nézi) fölött leáll, és amit futva hagyott, azt a program a végén leállítja.

Az elkészült fájlokat az Irodában, a feladatnál lehet letölteni bármelyik mappába, egyenként vagy egyszerre (`Files/WorkFiles.cs`). Ugyanígy azokat az iratokat is, amelyeket Brigi
előkeres. Útvonalat senki nem ír a tulajdonosnak, a program visszautasítja Ádám bejegyzését, ha a saját mappáink útvonala van benne. A feladat lezárása törli a másolatot, ezért az alkalmazás
figyelmeztet, ha a tulajdonos semmit nem töltött le és nem vett át.

A változások az Irodában láthatók, azzal együtt, hogy a program szerint hogyan végződött az utolsó ellenőrzés. Az „Átveszem a kódot” gomb új ágként teszi be őket a tulajdonos tárolójába,
például `feladat-12` néven. Az az ág, amelyiken a tulajdonos éppen van, és az ott lévő fájlok nem változnak, és a program semmit nem pushol.

## Számlák

Amit Brigi számlának sorol be, az magától Zsuzsához kerül, az olvasható mellékleteivel együtt. Ő beírja a könyvbe (`Storage/BillBook.cs`), a program pedig
ellenőrzi, hogy a szám, az összeg és a dátumok tényleg benne vannak-e az iratban. Ha valamit nem tud megállapítani, az Irodában megkérdezi. Ugyanaz a számla csak egyszer kerül be. A beszkennelt
számlában nincs szöveg, ezért abból is kérdés lesz. Az adókat és más befizetéseket Szintiának lehet megmondani, vagy a Pénzügy lapon beírni.

Szintia három nappal a határidő előtt és a határidő utáni napon szól, és a határidők a Google-naptárban is ott vannak. Telegramon a `/szamlak` modell nélkül felsorolja, mi van
nyitva. Fizetni itt senki nem tud: a tulajdonos fizet, és a Pénzügy lapon jelöli. Azok a számlák, amelyeket még e funkció előtt iktattak, nincsenek a könyvben,
ezeket a számuk alapján lehet kérni.

## Iratok

Az Iktatóban mindennek van száma (`B-` a bejövő, `K-` a kimenő), típusa, státusza, és mindig van valaki, akinél éppen van.
A státusz a feladatokat követi, az adatbázis triggereivel (`CompanyDb.cs`): vár, amíg a tulajdonos meg nem mondja, mi legyen vele, feldolgozás alatt van,
amíg dolgoznak rajta, és lezárul, ha minden feladata lezárult. A tulajdonos kézzel is lezárhatja vagy újranyithatja. Az Irodában elfogadott kész munkából
kimenő irat lesz.

Fájl az Iktatón vagy a NAS-on keresztül jön be. Azonnal számot kap, és a napi mappába kerül:
`~/OwnCompany/Iroda/2026-12-25` (az elejét az `OfficePath` írja át). Brigi elolvassa az elejét, és ír róla egy mondatot. A keresés a szöveg-,
PDF-, docx- és xlsx-fájlok tartalmát nézi, minden mást a neve alapján talál meg. Pontosan ugyanazt a fájlt nem iktatja kétszer.

Új feladathoz az alkalmazásban fájl is csatolható. Ugyanúgy számot kap és a napi mappába kerül, mint amit a `sendbox` mappából vesz át a program, csak nem kell hozzá NAS, és
Brigi sem teszi külön az asztalra. Az `Enclosures` tábla köti a feladathoz, és addig van feldolgozás alatt, amíg a feladat nyitva van. Ádám minden fájlnak az elejét látja, aki a munkát
kapja, a szövegét is, a hosszúakat a `document_read` eszközzel olvashatja tovább. Bálint a `document_copy` eszközzel magát a fájlt is beteheti a projektbe.

Az irattár az otthoni hálózaton lévő NAS egyik megosztott mappája, SMB 2-n vagy 3-on keresztül. A címét, a megosztást, a felhasználót és a jelszót a beállításokban kell megadni, és
csak belső hálózati címet fogad el. Három mappa van benne, a hiányzókat a program létrehozza:

- `sendbox`: amit ide teszel, azt a program bejövő iratként iktatja. Percenként megnézi (`NasSeconds`), és egy fájlt csak akkor
  visz el, ha már nem változik.
- `inbox` és `outbox`: a bejövő és a kimenő iratok irattára, év és hónap szerint. Egy irat egy nappal a lezárása után kerül ide
  (`ArchiveHours`).

A másolásban és a törlésben egyik ügynök sem vesz részt, az mind a `Files/FileRoom.cs` dolga. Fájlt csak azután töröl, hogy a másolatát visszaolvasta, és
az egyezett. Ha a NAS nem érhető el, minden a helyén marad, és Szintia egy nap után szól.

Az irattárból vissza lehet kérni egy iratot, az Iktatóban vagy Szintiától. A másolat a napi mappába kerül, és egy nap múlva törlődik. Ha közben
módosult, a program előbb megkérdezi a tulajdonost.

Fölösleges iratot csak a tulajdonos törölhet, az Iktatóban, akár többet is egyszerre. Az irat a fájljával együtt tűnik el, a napi mappából és az irattárból is, ezért archivált irat
csak akkor törölhető, ha a NAS elérhető. A `Removed` tábla csak a számát és a Gmail-azonosítóját őrzi meg: a szám nem kerül újra kiosztásra, és a levél nem jön be még egyszer.
Amihez nyitott feladat vagy épp kimenő levél tartozik, az marad. A számlából felvett tétel a Pénzügy lapon akkor is megmarad, ha az irat eltűnik.

A nyitott feladatok határideje bekerül egy Google-naptárba, amelyet a program magának hoz létre (`calendar.app.created`, ezzel a tulajdonos többi naptárát
nem látja). Ez egyirányú: a naptárban végzett módosítás nem jön vissza. Aki még e funkció előtt jelentkezett be, annak egyszer újra be kell lépnie.

## Egy munkatárs átállítása

A Munkaterületen egy kártyára kattintva megnyílik a munkatárs adatlapja. Itt a neve, a fotója, a modellje, az effortja és a promptja változtatható,
a következő feladattól érvényesen. A cég szabályai látszanak, de nem írhatók át: az eszközöket írják le, és azt, hogyan kell egy futásnak véget érnie,
nélkülük a program nem működne. A szabályok a `StaffList.cs` fájlban vannak, a tulajdonos módosításai a `StaffFiles` táblában.
Azok a modellek választhatók, amelyeket az előfizetés külön kredit nélkül futtat.

Ha az alkalmazásnak valami új kell a workertől, növeld meg a `CompanyPaths.ApiVersion` értékét, ekkor a régebbi, még futó workert lecseréli.

## A Claude-keret

A worker az előfizetés 5 órás és heti keretét követi: minden futás jelenti ezeket, közben pedig 5 percenként lekérdezi a Claude Code
`/usage` parancsát, ami nem kerül tokenbe. `FiveHourStop` (80%) vagy `WeeklyStop` (80%) fölött csak ezek indulnak el: a sürgős
feladatok, azok, amelyeknek a határideje az újratöltődés előtt vagy az utána következő két órában van, és Szintia válaszai a tulajdonosnak. Minden más az
újratöltődés idejére kerül. Mindkét szám átírható a `worker.json` fájlban. Telegramon a `/keret` mondja meg, hol tart a keret.
A program azt is számolja, melyik munkatárs hány tokent használt, de ez semmit nem állít meg.

## Miért nincs benne Rust

A terv helyet hagyott a Rustnak ott, ahol egy mérés indokolja. A tulajdonos gépén egy Kulcskarika-lekérdezés körülbelül 15 ms, a sandbox indítása körülbelül 11 ms. A legnagyobb
projekt 966 fájlból áll, egy keresés benne 0,03 s, így egy fájlfigyelő vagy egy index sem gyorsítana semmin. Ha ez megváltozik, érdemes újra megnézni.

## A továbbító telepítése VPS-re

1. `dotnet publish src/OwnCompany.Relay -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish`
2. Másold a `publish/` mappát ide: `/opt/owncompany-relay`, a `deploy/owncompany-relay.service` fájlt pedig ide: `/etc/systemd/system`.
3. Hozd létre az `ownco-relay` rendszerfelhasználót a szolgáltatásnak, és egy külön `ownco` felhasználót az alagúthoz.
4. A titkok az `/etc/owncompany-relay.env` fájlba kerüljenek, amelyet csak a root olvashat:
   ```
   Relay__BotToken=...
   Relay__OwnerChatId=...
   ```
5. `systemctl enable --now owncompany-relay`
6. SSH: csak kulcsos belépés, kikapcsolt jelszavak, és a tűzfalon csak az SSH-port legyen nyitva. Maga a relay a loopbacken figyel.
7. A főgépen: `ssh-keygen -t ed25519 -f ~/.ssh/owncompany_relay`, add hozzá a publikus kulcsot a VPS-en az `ownco` felhasználóhoz,
   aztán csatlakozz egyszer kézzel, hogy ellenőrizd és elfogadd a gép kulcsát.
8. Állítsd be a `Company:Relay:SshHost` értéket a `worker.json` fájlban. Az alagutat innentől a worker nyitja meg.

Egy bot tokenjét egyszerre csak egy folyamat kérdezheti le. Ha az `SshHost` be van állítva, a worker már nem futtat saját relayt, ezért előbb ezt állítsd be, indítsd újra
a workert, és csak utána indítsd el a VPS-en lévőt. A tulajdonos chatazonosítója az `OwnerId` az adatmappa `setup.json` fájljában.
