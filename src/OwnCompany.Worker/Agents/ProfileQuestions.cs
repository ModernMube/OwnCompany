namespace OwnCompany.Worker.Agents;

/// <summary>One question. Without options it's answered in a few words.</summary>
public record ProfileQuestion(string Text, params string[] Options)
{
    /// <summary>What stands behind a letter, null if there's no such option.</summary>
    public string? Option(char letter)
    {
        int _index = char.ToUpperInvariant(letter) - 'A';
        return _index >= 0 && _index < Options.Length ? Options[_index] : null;
    }

    public string Show() => Text + string.Concat(Options.Select((o, i) => $"\n{(char)('A' + i)}) {o}"));
}

/// <summary>What Szintia asks to get to know the owner. Can be reworded freely, the count is taken from here too.</summary>
public static class ProfileQuestions
{
    public static readonly ProfileQuestion[] All =
    {
        new ProfileQuestion("Hogyan szólítsalak, és tegeződjünk vagy magázódjunk?"),
        new ProfileQuestion("Mivel foglalkozol, és mi a legfontosabb szereped a mindennapokban?"),
        new ProfileQuestion("Mi a 3 legfontosabb célod a következő fél évben?"),
        new ProfileQuestion("Kik a legfontosabb emberek, akiknek az ügyei mindig elsőbbséget kapnak?"),

        new ProfileQuestion("Milyen választ szeretsz?", "egy mondat", "rövid összefoglaló", "részletes, indoklással"),
        new ProfileQuestion("Milyen hangnem áll közel hozzád?", "tárgyilagos", "barátságos", "humoros"),
        new ProfileQuestion("Hogyan közöljem a rossz hírt?", "azonnal, kertelés nélkül", "megoldási javaslattal együtt", "a napi összefoglalóban"),
        new ProfileQuestion("Ha szerintem tévedsz, mit tegyek?", "szóljak egyenesen", "kérdezzek rá finoman", "csak komoly kockázatnál szóljak"),

        new ProfileQuestion("Mikor vagy a leghatékonyabb?", "kora reggel", "délelőtt", "délután", "este"),
        new ProfileQuestion("Mikor ne zavarjalak?"),
        new ProfileQuestion("Mikor kérsz összefoglalót?", "reggel", "este", "mindkettőkor", "csak ha kérem"),
        new ProfileQuestion("Hogyan emlékeztesselek a határidőkre?", "egyszer, időben", "többször", "csak az utolsó napon"),

        new ProfileQuestion("Hogyan döntesz általában?", "gyorsan, megérzésből", "tények alapján", "alszom rá egyet", "mással egyeztetve"),
        new ProfileQuestion("Döntés előtt mit kérsz tőlem?", "egy javaslatot", "2-3 lehetőséget", "minden részletet"),
        new ProfileQuestion("Mennyi önállóságot kapjak?", "mindenről kérdezzelek", "az apróságokat intézzem", "csak a fontos dolgokról kérdezzelek"),
        new ProfileQuestion("Mi a fontosabb, ha választani kell?", "gyorsaság", "pontosság", "alacsony költség"),
        new ProfileQuestion("Ha túl sok a feladat, mi segít?", "rangsoroljam", "halasszak el, amit lehet", "egyszerre csak egyet mutassak"),

        new ProfileQuestion("Mi az, ami a leginkább bosszant másokkal vagy egy asszisztenssel kapcsolatban?"),
        new ProfileQuestion("Melyik feladatot halogatod, vagy adnád át a legszívesebben?"),
        new ProfileQuestion("Mit kell még tudnom rólad, amit egy régi ismerősöd biztosan tud?"),
    };
}
