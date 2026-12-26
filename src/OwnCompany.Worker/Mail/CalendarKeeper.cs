using System.Net;
using System.Text.Json.Nodes;
using OwnCompany.Core;
using OwnCompany.Worker.Setup;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Mail;

/// <summary>
/// Copies the deadlines into a Google calendar of our own, the owner's other calendars are out of our reach. Goes one way only: what's
/// changed there by hand doesn't come back here. Nobody is ever invited to these.
/// </summary>
public class CalendarKeeper : BackgroundService
{
    private readonly MailLink _google;
    private readonly SetupStore _setup;
    private readonly CompanyDb _db;
    private readonly WorkerOptions _options;
    private readonly ILogger<CalendarKeeper> _log;
    private readonly BillBook _book;
    private readonly OwnerTime _time;
    private string? _error;

    public CalendarKeeper(MailLink google, SetupStore setup, CompanyDb db, BillBook book, OwnerTime time, WorkerOptions options, ILogger<CalendarKeeper> log)
    {
        _google = google;
        _setup = setup;
        _db = db;
        _book = book;
        _time = time;
        _options = options;
        _log = log;
    }

    private bool _isOn => _google.IsConnected && _setup.Data.HasCalendar;

    public CalendarStatus Status => new CalendarStatus(_isOn, _isOn ? _error : null);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan _pause = TimeSpan.FromSeconds(2);
            if (_isOn)
            {
                try
                {
                    await _sync(stoppingToken);
                    _error = null;
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _log.LogWarning("Can't update the calendar: {Error}", ex.Message);
                    _error = ex.Message == Texts.CalendarApiOff ? ex.Message : string.Format(Texts.CalendarDown, ex.Message);
                    _pause = TimeSpan.FromMinutes(1);
                }
            }
            await Task.Delay(_pause, stoppingToken);
        }
    }

    /// <summary>State is what we last told Google about a deadline, so it only hears about changes.</summary>
    private async Task _sync(CancellationToken token)
    {
        List<(long id, string title, DateTime? due, WorkStatus status, string? told)> _all = _db.Query("""
            SELECT w.Id, w.Title, w.DueAt, w.Status, e.State FROM WorkItems w LEFT JOIN CalendarEvents e ON e.WorkItemId=w.Id
            WHERE e.State IS NOT NULL OR w.DueAt IS NOT NULL AND w.SourceType<>'reminder' AND w.Status NOT IN ('Closed', 'Rejected')
            AND NOT EXISTS (SELECT 1 FROM WorkItems p WHERE p.Id=w.ParentId AND p.DueAt IS NOT NULL)
            """, r => (r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? (DateTime?)null : Core.Db.ReadUtc(r, 2), Enum.Parse<WorkStatus>(r.GetString(3)), r.IsDBNull(4) ? null : r.GetString(4)));

        foreach ((long id, string title, DateTime? due, WorkStatus status, string? told) in _all)
        {
            if (!await _tell("CalendarEvents(WorkItemId, State)", id, "task" + id, $"OwnCompany #{id}", title, status == WorkStatus.Rejected ? null : due, status == WorkStatus.Closed, told, token)) return;
        }
        List<(long id, string? told)> _bills = _db.Query("SELECT b.Id, e.State FROM Bills b LEFT JOIN BillEvents e ON e.BillId=b.Id WHERE e.State IS NOT NULL OR b.Due IS NOT NULL AND b.State='Open'",
            r => (r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1)));
        foreach ((long id, string? told) in _bills)
        {
            Bill _bill = _book.Get(id)!;
            DateTime? _due = _bill.Due == null || _bill.State == BillState.Cancelled ? null : _time.FromLocal(_bill.Due.Value.ToDateTime(new TimeOnly(12, 0)));
            string _title = string.Format(_bill.Direction == BillDirection.Payable ? Texts.BillEvent : Texts.BillInEvent, _book.Show(_bill));
            if (!await _tell("BillEvents(BillId, State)", id, "bill" + id, _bill.RegistryNo ?? "OwnCompany", _title, _due, _bill.State == BillState.Paid, told, token)) return;
        }
    }

    /// <summary>One deadline, if it isn't as Google knows it. False if the calendar itself is gone.</summary>
    private async Task<bool> _tell(string table, long id, string eventId, string details, string title, DateTime? due, bool isDone, string? told, CancellationToken token)
    {
        string _title = isDone ? "✓ " + title : title;
        string _state = due == null ? "gone" : $"{due:O} {_title}";
        if (_state == told) return true;
        string _calendar = _setup.Data.CalendarId ?? await _create(token);
        string _events = $"calendars/{Uri.EscapeDataString(_calendar)}/events";

        if (_state == "gone") await _google.Calendar(HttpMethod.Delete, $"{_events}/{eventId}", null, token);
        else
        {
            JsonObject _event = new JsonObject
            {
                ["id"] = eventId,
                ["status"] = "confirmed",
                ["summary"] = _title,
                ["description"] = details,
                ["start"] = new JsonObject { ["dateTime"] = $"{due:yyyy-MM-ddTHH:mm:ssZ}" },
                ["end"] = new JsonObject { ["dateTime"] = $"{due!.Value.AddMinutes(15):yyyy-MM-ddTHH:mm:ssZ}" },
                ["transparency"] = "transparent",
            };
            if (await _google.Calendar(HttpMethod.Put, $"{_events}/{eventId}", _event, token) == HttpStatusCode.NotFound
                && await _google.Calendar(HttpMethod.Post, _events, _event, token) == HttpStatusCode.NotFound)
            {
                //The owner deleted the whole calendar. The next round makes a new one with everything in it
                _setup.Change(s => s with { CalendarId = null });
                return false;
            }
        }
        _db.Exec($"INSERT OR REPLACE INTO {table} VALUES($id, $state)", ("$id", id), ("$state", _state));
        return true;
    }

    private async Task<string> _create(CancellationToken token)
    {
        string _id = await _google.CreateCalendar(Texts.CalendarName, _options.TimeZone, token);
        _db.Exec("DELETE FROM CalendarEvents; DELETE FROM BillEvents");
        _setup.Change(s => s with { CalendarId = _id });
        return _id;
    }
}
