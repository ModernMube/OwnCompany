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

    /// <summary>A task or a bill as it should look in the calendar. EventId is ours, Told is what Google heard about it last.</summary>
    private record Deadline(string Table, long Id, string EventId, string Details, string Title, DateTime? Due, bool IsDone, string? Told);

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
        List<Deadline> _all = _db.Query("""
            SELECT w.Id, w.Title, w.DueAt, w.Status, e.State FROM WorkItems w LEFT JOIN CalendarEvents e ON e.WorkItemId=w.Id
            WHERE e.State IS NOT NULL OR w.DueAt IS NOT NULL AND w.SourceType<>'reminder' AND w.Status NOT IN ('Closed', 'Rejected')
            AND NOT EXISTS (SELECT 1 FROM WorkItems p WHERE p.Id=w.ParentId AND p.DueAt IS NOT NULL)
            """, r =>
        {
            long _id = r.GetInt64(0);
            WorkStatus _status = Enum.Parse<WorkStatus>(r.GetString(3));
            DateTime? _due = r.IsDBNull(2) || _status == WorkStatus.Rejected ? null : Core.Db.ReadUtc(r, 2);
            return new Deadline("CalendarEvents(WorkItemId, State)", _id, "task" + _id, $"OwnCompany #{_id}", r.GetString(1), _due,
                _status == WorkStatus.Closed, r.IsDBNull(4) ? null : r.GetString(4));
        });

        List<(long id, string? told)> _bills = _db.Query("""
            SELECT b.Id, e.State FROM Bills b LEFT JOIN BillEvents e ON e.BillId=b.Id WHERE e.State IS NOT NULL OR b.Due IS NOT NULL AND b.State='Open'
            """, r => (r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1)));
        foreach ((long id, string? told) in _bills)
        {
            Bill _bill = _book.Get(id)!;
            DateTime? _due = null;
            if (_bill.Due != null && _bill.State != BillState.Cancelled) _due = _time.FromLocal(_bill.Due.Value.ToDateTime(new TimeOnly(12, 0)));
            string _title = string.Format(_bill.Direction == BillDirection.Payable ? Texts.BillEvent : Texts.BillInEvent, _book.Show(_bill));
            _all.Add(new Deadline("BillEvents(BillId, State)", id, "bill" + id, _bill.RegistryNo ?? "OwnCompany", _title, _due, _bill.State == BillState.Paid, told));
        }

        foreach (Deadline _one in _all)
        {
            if (!await _tell(_one, token)) return;
        }
    }

    /// <summary>
    /// One deadline, if it isn't as Google knows it. False if the owner deleted the whole calendar, then the next round makes a new one
    /// with everything in it.
    /// </summary>
    private async Task<bool> _tell(Deadline one, CancellationToken token)
    {
        string _title = one.IsDone ? "✓ " + one.Title : one.Title;
        string _state = one.Due == null ? "gone" : $"{one.Due:O} {_title}";
        if (_state == one.Told) return true;
        string _calendar = _setup.Data.CalendarId ?? await _create(token);
        string _events = $"calendars/{Uri.EscapeDataString(_calendar)}/events";

        if (one.Due == null) await _google.Calendar(HttpMethod.Delete, $"{_events}/{one.EventId}", null, token);
        else
        {
            JsonObject _event = new JsonObject
            {
                ["id"] = one.EventId,
                ["status"] = "confirmed",
                ["summary"] = _title,
                ["description"] = one.Details,
                ["start"] = new JsonObject { ["dateTime"] = $"{one.Due:yyyy-MM-ddTHH:mm:ssZ}" },
                ["end"] = new JsonObject { ["dateTime"] = $"{one.Due.Value.AddMinutes(15):yyyy-MM-ddTHH:mm:ssZ}" },
                ["transparency"] = "transparent",
            };
            HttpStatusCode _answer = await _google.Calendar(HttpMethod.Put, $"{_events}/{one.EventId}", _event, token);
            if (_answer == HttpStatusCode.NotFound) _answer = await _google.Calendar(HttpMethod.Post, _events, _event, token);
            if (_answer == HttpStatusCode.NotFound)
            {
                _setup.Change(s => s with { CalendarId = null });
                return false;
            }
        }
        _db.Exec($"INSERT OR REPLACE INTO {one.Table} VALUES($id, $state)", ("$id", one.Id), ("$state", _state));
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
