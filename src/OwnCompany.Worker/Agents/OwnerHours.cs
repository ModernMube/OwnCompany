using System.Globalization;
using System.Text.RegularExpressions;

namespace OwnCompany.Worker.Agents;

/// <summary>When the owner wants the daily summary and when they want to be left alone. Read from the Időzítés part of their profile.</summary>
public class OwnerHours
{
    private static readonly string[] _dayNames = { "vasárnap", "hétfő", "kedd", "szerda", "csütörtök", "péntek", "szombat" };

    /// <summary>A quiet stretch, can run past midnight. The same time twice is the whole day.</summary>
    private record Span(DayOfWeek[] Days, TimeSpan From, TimeSpan To);

    /// <summary>When a summary goes out.</summary>
    private record Slot(DayOfWeek[] Days, TimeSpan At);

    private readonly List<Span> _quiet = new List<Span>();
    private Slot? _morning;
    private Slot? _evening;

    /// <summary>The part is there at all.</summary>
    public bool IsGiven { get; private set; }

    /// <summary>Lines we couldn't make sense of, or that would never let a summary through.</summary>
    public List<string> Unclear { get; } = new List<string>();

    public static OwnerHours Read(string profile)
    {
        OwnerHours _hours = new OwnerHours();
        Match _part = Regex.Match(profile.ReplaceLineEndings("\n"), @"^## Időzítés[^\n]*\n(?<lines>.*?)(?=^#|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        _hours.IsGiven = _part.Success;
        string? _morningLine = null, _eveningLine = null;
        foreach (string _raw in _part.Groups["lines"].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match _line = Regex.Match(_raw.Replace("*", "").ToLowerInvariant(), @"^-?\s*(?<what>reggeli összefoglaló|esti összefoglaló|csendes idő)\s*:\s*(?<when>.+?)\.?$");
            string _when = _line.Groups["when"].Value;
            if (_line.Success && _when == "nincs") continue;
            if (!_line.Success || _parse(_when) is not { } _found) { _hours.Unclear.Add(_raw); continue; }

            (DayOfWeek[] _days, List<TimeSpan> _times) = _found;
            bool _isQuiet = _line.Groups["what"].Value == "csendes idő";
            if (_isQuiet && _times.Count == 2 && _times[0] != _times[1]) _hours._quiet.Add(new Span(_days, _times[0], _times[1]));
            else if (_isQuiet && _times.Count == 0 && _days.Length < 7) _hours._quiet.Add(new Span(_days, TimeSpan.Zero, TimeSpan.Zero));
            else if (!_isQuiet && _times.Count == 1 && _line.Groups["what"].Value[0] == 'r') (_hours._morning, _morningLine) = (new Slot(_days, _times[0]), _raw);
            else if (!_isQuiet && _times.Count == 1) (_hours._evening, _eveningLine) = (new Slot(_days, _times[0]), _raw);
            else _hours.Unclear.Add(_raw);
        }

        if (_hours._quiet.Count > 0 && _hours.EndOfQuiet(DateTime.Today) == null)
        {
            _hours._quiet.Clear();
            _hours.Unclear.Add(Texts.AlwaysQuiet);
        }
        if (_hours._isNeverHeard(_hours._morning)) _hours.Unclear.Add(_morningLine!);
        if (_hours._isNeverHeard(_hours._evening)) _hours.Unclear.Add(_eveningLine!);
        return _hours;
    }

    /// <summary>When the summary is due on that day, null if there's none.</summary>
    public DateTime? Summary(bool isMorning, DateTime day)
    {
        Slot? _slot = isMorning ? _morning : _evening;
        return _slot != null && _slot.Days.Contains(day.DayOfWeek) ? day.Date + _slot.At : null;
    }

    public bool IsQuiet(DateTime local) => _quiet.Any(q => _isIn(q, local));

    /// <summary>The first minute they can be written to again. The time itself if it isn't quiet, null if that never comes.</summary>
    public DateTime? EndOfQuiet(DateTime local) => _nextLoud(local, 1);

    /// <summary>The last minute before the quiet started.</summary>
    public DateTime? BeforeQuiet(DateTime local) => _nextLoud(local, -1);

    private DateTime? _nextLoud(DateTime local, int step)
    {
        if (!IsQuiet(local)) return local;
        DateTime _at = local.Date.AddMinutes((int)local.TimeOfDay.TotalMinutes);
        for (int i = 0; i < 8 * 24 * 60; i++)
        {
            _at = _at.AddMinutes(step);
            if (!IsQuiet(_at)) return _at;
        }
        return null;
    }

    private bool _isNeverHeard(Slot? slot)
        => slot != null && Enumerable.Range(0, 7).Select(d => DateTime.Today.AddDays(d)).Where(d => slot.Days.Contains(d.DayOfWeek)).All(d => IsQuiet(d + slot.At));

    /// <summary>19:00-07:00 on Friday lasts till Saturday morning.</summary>
    private static bool _isIn(Span span, DateTime local)
    {
        bool _isToday = span.Days.Contains(local.DayOfWeek);
        if (span.From == span.To) return _isToday;
        if (span.From < span.To) return _isToday && local.TimeOfDay >= span.From && local.TimeOfDay < span.To;
        return _isToday && local.TimeOfDay >= span.From || span.Days.Contains(local.AddDays(-1).DayOfWeek) && local.TimeOfDay < span.To;
    }

    /// <summary>Day names and times in any order. Null if there's a word in it we don't know, better than guessing.</summary>
    private static (DayOfWeek[], List<TimeSpan>)? _parse(string when)
    {
        HashSet<DayOfWeek> _days = new HashSet<DayOfWeek>();
        List<TimeSpan> _times = new List<TimeSpan>();
        foreach (string _word in Regex.Replace(when, @"minden nap|egész nap|naponta", " ").Split(new[] { ' ', ',', '-', '–' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int _day = Array.IndexOf(_dayNames, _word);
            if (_day >= 0) _days.Add((DayOfWeek)_day);
            else if (_word == "hétvége") _days.UnionWith(new[] { DayOfWeek.Saturday, DayOfWeek.Sunday });
            else if (_word == "hétköznap") _days.UnionWith(Enumerable.Range(1, 5).Select(d => (DayOfWeek)d));
            else if (_word == "24:00") _times.Add(TimeSpan.Zero);
            else if (TimeSpan.TryParseExact(_word, @"h\:mm", CultureInfo.InvariantCulture, out TimeSpan _time)) _times.Add(_time);
            else if (_word != "és") return null;
        }
        if (Regex.IsMatch(when, @"\p{L}\s*[-–]\s*\p{L}")) return null;
        return (_days.Count == 0 ? Enum.GetValues<DayOfWeek>() : _days.ToArray(), _times);
    }
}
