using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>Something for Telegram, with the keys of the queued texts that are in it.</summary>
public record Parcel(OutgoingText Text, List<string> Keys);

/// <summary>
/// The daily summary, and what may reach the owner when. Goes by the times in their profile, straight from the books, no tokens.
/// </summary>
public class DailyNews
{
    private const int _lateHours = 4;
    private const int _longestList = 10;

    private readonly OwnerProfile _profile;
    private readonly OwnerChat _chat;
    private readonly OwnerTime _time;
    private readonly WorkStore _work;
    private readonly Registry _registry;
    private readonly BillBook _bills;

    public DailyNews(OwnerProfile profile, OwnerChat chat, OwnerTime time, WorkStore work, Registry registry, BillBook bills)
    {
        _profile = profile;
        _chat = chat;
        _time = time;
        _work = work;
        _registry = registry;
        _bills = bills;
    }

    /// <summary>Queues the summary when it's time. A machine that was off sends it a few hours late, after that it's old news.</summary>
    public void Keep(DateTime now)
    {
        OwnerHours _hours = _profile.Hours;
        DateTime _local = _time.ToLocal(now);
        if (_hours.IsQuiet(_local)) return;
        foreach (bool _isMorning in new[] { true, false })
        {
            if (_hours.Summary(_isMorning, _local) is not { } _due || _local < _due || _local > _due.AddHours(_lateHours)) continue;
            if (_profile.WrittenAt > _time.FromLocal(_due)) continue;
            _chat.Send($"summary:{_local:yyyyMMdd}:{(_isMorning ? "morning" : "evening")}", _summary(_isMorning, now));
        }
    }

    /// <summary>
    /// What can go out now. In quiet hours only answers to the owner can, and what they asked for at that time. The rest waits, and comes
    /// in one message when the quiet is over.
    /// </summary>
    public List<Parcel> Outgoing(DateTime now)
    {
        List<QueuedText> _waiting = _chat.Unsent();
        if (_waiting.Count == 0) return new List<Parcel>();
        OwnerHours _hours = _profile.Hours;
        if (_hours.IsQuiet(_time.ToLocal(now))) _waiting.RemoveAll(t => !_isAwaited(t));

        List<Parcel> _all = new List<Parcel>();
        List<QueuedText> _held = _waiting.Where(t => !_isAwaited(t) && _hours.IsQuiet(_time.ToLocal(t.At))).ToList();
        if (_held.Count > 1)
        {
            string _text = Texts.WhileQuiet + "\n\n" + string.Join("\n\n", _held.Select(t => "• " + t.Text));
            _all.Add(new Parcel(new OutgoingText("quiet:" + _held.Last().Key, _text), _held.Select(t => t.Key).ToList()));
            _waiting.RemoveAll(_held.Contains);
        }
        _all.AddRange(_waiting.Select(t => new Parcel(new OutgoingText(t.Key, t.Text), new List<string> { t.Key })));
        return _all;
    }

    /// <summary>
    /// When a reminder should arrive. One the owner asked for comes when they said. Ours keep out of the quiet: a deadline is told before it,
    /// the others after.
    /// </summary>
    public DateTime When(WorkItem reminder, OwnerHours hours, DateTime now)
    {
        DateTime _due = reminder.DueAt!.Value;
        bool _isDeadline = reminder.SourceRef.StartsWith("due:");
        if (!_isDeadline && !reminder.SourceRef.StartsWith("ask:") && !reminder.SourceRef.StartsWith("bill:")) return _due;
        DateTime _local = _time.ToLocal(_due);
        if (!hours.IsQuiet(_local)) return _due;
        DateTime _after = _time.FromLocal(hours.EndOfQuiet(_local)!.Value);
        if (!_isDeadline) return _after;

        DateTime _before = _time.FromLocal(hours.BeforeQuiet(_local)!.Value);
        if (_before > now) return _before;
        DateTime? _deadline = _work.Get(long.Parse(reminder.SourceRef.Split(':')[1]))?.DueAt;
        return _after < _deadline ? _after : _due;
    }

    /// <summary>The day in a few lines.</summary>
    public string Today()
    {
        DateTime _midnight = _dayStart(DateTime.UtcNow, 0);
        string _text = string.Format(Texts.TodayOffice, _inOffice().Count) + "\n" + _letters(Texts.TodayLetters, _midnight);
        return _text + "\n" + _list(Texts.TodayDue, _due(_midnight, 1), Texts.TodayNothingDue);
    }

    public string Line(Bill bill)
    {
        string _text = $"• {_bills.Show(bill)}, {(bill.Due == null ? Texts.NoDue : $"{bill.Due:yyyy.MM.dd.}")}";
        return bill.Due < _bills.Today ? _text + " " + Texts.IsLate : _text;
    }

    private string _summary(bool isMorning, DateTime now)
    {
        DateTime _midnight = _dayStart(now, 0);
        int _days = isMorning ? 0 : 1;
        List<string> _parts = new List<string> { isMorning ? Texts.MorningTitle : Texts.EveningTitle };
        _parts.Add(_list(Texts.OfficeList, _inOffice().Select(w => $"• {Texts.KindName(w.OfficeKind)} (#{w.Id}): {w.Title}").ToList(), Texts.OfficeEmpty));
        _parts.Add(isMorning ? _letters(Texts.LettersOfDay, now.AddDays(-1)) : _letters(Texts.TodayLetters, _midnight));
        _parts.Add(_list(isMorning ? Texts.DueToday : Texts.TodayDue, _due(_midnight, _days), isMorning ? Texts.NothingDueToday : Texts.TodayNothingDue));

        List<string> _reminders = _work.Reminders(_dayStart(now, _days + 1)).Where(w => w.DueAt > now && w.ParentId != null)
            .Select(w => $"• {_time.ToLocal(w.DueAt!.Value):MM.dd. HH:mm} {w.Title}").ToList();
        if (_reminders.Count > 0) _parts.Add(_list(Texts.RemindersToCome, _reminders, ""));
        return string.Join("\n\n", _parts);
    }

    private DateTime _dayStart(DateTime now, int days) => _time.FromLocal(_time.ToLocal(now).Date.AddDays(days));

    private List<WorkItem> _inOffice() => _work.Open().Where(w => w.Status == WorkStatus.InOffice).ToList();

    private string _letters(string text, DateTime since)
    {
        (List<RegistryEntry> _kept, int _leftOut) = _registry.Since(since);
        return string.Format(text, _kept.Count + _leftOut, _kept.Count(l => l.Kind is LetterKind.Reply or LetterKind.Task));
    }

    /// <summary>Tasks and bills that run out today, or in the given number of days after it. Late ones too.</summary>
    private List<string> _due(DateTime midnight, int days)
    {
        DateTime _end = _dayStart(midnight, days + 1);
        DateOnly _lastDay = DateOnly.FromDateTime(_time.ToLocal(midnight)).AddDays(days);
        List<string> _lines = new List<string>();
        foreach (WorkItem _item in _work.Open().Where(w => w.SourceType != "reminder" && w.ParentId == null && w.DueAt < _end).OrderBy(w => w.DueAt))
            _lines.Add($"• {_time.ToLocal(_item.DueAt!.Value):MM.dd. HH:mm} {_item.Title} (#{_item.Id})");
        _lines.AddRange(_bills.Open().Where(b => b.Direction == BillDirection.Payable && b.Due <= _lastDay).Select(Line));
        return _lines;
    }

    private static string _list(string title, List<string> lines, string ifNone)
    {
        if (lines.Count == 0) return ifNone;
        string _text = title + "\n" + string.Join("\n", lines.Take(_longestList));
        return lines.Count > _longestList ? $"{_text}\n(+{lines.Count - _longestList})" : _text;
    }

    private static bool _isAwaited(QueuedText text)
        => text.Key.StartsWith("reply:") || text.Key.StartsWith("profile");
}
