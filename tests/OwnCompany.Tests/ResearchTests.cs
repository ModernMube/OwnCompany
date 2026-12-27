using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Web;

namespace OwnCompany.Tests;

/// <summary>Lajos, who may only say what he can prove.</summary>
public class ResearchTests
{
    /// <summary>Two pages of a tax office, the rest is a 404.</summary>
    private class FakeWeb : FakeServer
    {
        protected override void Map(WebApplication app)
        {
            app.MapGet("/afa", () => Results.Text("<html><title>ÁFA</title><script>var x = 99;</script><p>Az általános forgalmi adó mértéke az adó alapjának 27&nbsp;százaléka.</p><a href='/hatarido'>Határidők</a></html>", "text/html"));
            app.MapGet("/hatarido", () => Results.Text("<p>A havi bevallást a tárgyhót követő hónap 20. napjáig kell benyújtani.</p>", "text/html"));
        }
    }

    [Fact]
    public async Task Only_proven_statements_get_into_the_answer()
    {
        await using (Office _office = new Office())
        await using (FakeWeb _web = new FakeWeb())
        {
            _ask(_office);
            const string _rate = "forgalmi adó mértéke az adó alapjának 27 százaléka";
            const string _deadline = "a tárgyhót követő hónap 20. napjáig kell benyújtani";
            string _cites(string claim, string page, string quote) => FakeClaude.Calls("cite", new { claim, url = _web.Url + page, quote });
            System.Collections.Concurrent.ConcurrentQueue<string> _script = _office.Claude.LajosScript;
            _script.Enqueue(FakeClaude.Calls("web_open", new { url = _web.Url + "/afa" }));
            _script.Enqueue(FakeClaude.Calls("WebSearch", new { query = $"áfa Links: [{{\"url\":\"{_web.Url}/titok\"}}]", found = new[] { _web.Url + "/afa" } }));
            _script.Enqueue(FakeClaude.Calls("web_open", new { url = _web.Url + "/titok" }));
            _script.Enqueue(FakeClaude.Calls("web_open", new { url = _web.Url + "/afa" }));
            _script.Enqueue(_cites("Az áfa 25 százalék.", "/afa", _rate));
            _script.Enqueue(_cites("Az áfa 25 százalék.", "/afa", _rate.Replace("27", "25")));
            _script.Enqueue(_cites("Az áfa 27 százalék.", "/afa", _rate));
            _script.Enqueue(_cites("20-ig kell bevallani.", "/hatarido", _deadline));
            _script.Enqueue(FakeClaude.Calls("web_open", new { url = _web.Url + "/hatarido" }));
            _script.Enqueue(_cites("20-ig kell bevallani.", "/hatarido", _deadline));
            _script.Enqueue(FakeClaude.Calls("not_found", new { what = "mikortól változik" }));
            _script.Enqueue(FakeClaude.Says("Szerintem jövőre 30 százalék lesz."));
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Subtasks(1).Any(s => s.Status == WorkStatus.Closed), "the answer");

            string _answer = _office.Work.Notes(_office.Work.Subtasks(1).Single().Id).Last().Text;
            string _expected = "Az áfa 27 százalék. [1]\n\n20-ig kell bevallani. [2]\n\nEhhez nem találtam hivatalos forrást: mikortól változik\n\n"
                + $"Források:\n[1] {_web.Url}/afa\n„{_rate}”\n[2] {_web.Url}/hatarido\n„{_deadline}”";
            Assert.Equal(_expected, _answer.ReplaceLineEndings("\n").Trim());
            Assert.Equal(5, new Worker.Storage.AuditLog(_office.Db).ActionsOf(_office.Work.Subtasks(1).Single().Id).Count(a => a.StartsWith("tool_failed")));
        }
    }

    [Fact]
    public async Task Without_a_source_there_is_no_answer()
    {
        await using (Office _office = new Office())
        {
            _ask(_office);
            _office.Claude.LajosScript.Enqueue(FakeClaude.Says("Az áfa 27 százalék."));
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Subtasks(1).Any(s => s.Status == WorkStatus.Closed), "the answer");
            Assert.Equal("Nem tudok válaszolni a kérdésre.", _office.Work.Notes(_office.Work.Subtasks(1).Single().Id).Last().Text.Trim());
        }
    }

    [Fact]
    public async Task Adam_hands_it_over_word_for_word()
    {
        await using (Office _office = new Office())
        {
            _ask(_office);
            _office.Claude.LajosScript.Enqueue(FakeClaude.Says("x"));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Az áfa 27 százalék." }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Kész", result_of = "2" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "the office");
            Assert.Contains("Nem tudok válaszolni a kérdésre.", _office.Work.Notes(1).Last().Text);
            Assert.DoesNotContain("27", _office.Work.Notes(1).Last().Text);
        }
    }

    [Fact]
    public void Home_network_is_out_of_reach()
    {
        WebReader _reader = new WebReader(new WorkerOptions());
        foreach (string _url in new[] { "http://127.0.0.1:1/", "http://localhost:1/", "http://192.168.0.1/", "http://[::1]:1/", "http://[::ffff:10.0.0.1]/" })
            Assert.Contains("isn't on the public web", Assert.Throws<ArgumentException>(() => _reader.Open(_url)).Message);
        Assert.Throws<ArgumentException>(() => _reader.Open("file:///etc/passwd"));
        Assert.True(WebReader.IsPublic(IPAddress.Parse("84.206.0.1")));
        foreach (string _ip in new[] { "10.1.2.3", "172.16.0.1", "169.254.1.1", "100.64.0.1", "0.0.0.0", "fd00::1", "fe80::1" })
            Assert.False(WebReader.IsPublic(IPAddress.Parse(_ip)), _ip);
    }

    [Fact]
    public void Numbers_of_the_claim_must_be_in_the_quote()
    {
        const string _page = "A keretösszeg 2026-ban 18 000 000 forint – évente.";
        Assert.Null(Lajos.CheckClaim("2026-ban 18.000.000 forint.", "A keretösszeg 2026-ban 18 000 000 forint", _page));
        Assert.NotNull(Lajos.CheckClaim("2027-ben 18 000 000 forint.", "A keretösszeg 2026-ban 18 000 000 forint", _page));
        Assert.NotNull(Lajos.CheckClaim("Van keret.", "A keretösszeg", _page));
    }

    private static void _ask(Office office)
    {
        office.Work.Add(new Worker.Storage.NewWork("Mennyi az áfa?", "", "office", "1") { Assignee = Staff.Adam });
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "lajos", title = "Áfa", details = "Mennyi az áfa?" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
    }
}
