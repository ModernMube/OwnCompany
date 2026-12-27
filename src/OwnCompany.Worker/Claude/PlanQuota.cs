using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OwnCompany.Core;

namespace OwnCompany.Worker.Claude;

/// <summary>
/// How much of the owner's Claude plan is used. Every run reports it. In between we ask Claude Code's own /usage, which costs
/// no tokens, because the owner uses the same plan elsewhere too.
/// </summary>
public class PlanQuota
{
    private readonly ClaudeCode _claude;
    private readonly WorkerOptions _options;
    private readonly OwnerTime _time;
    private readonly ILogger<PlanQuota> _log;
    private readonly SemaphoreSlim _oneCheck = new SemaphoreSlim(1);
    private PlanWindow? _fiveHour;
    private PlanWindow? _weekly;
    private DateTime _checked;

    public PlanQuota(ClaudeCode claude, WorkerOptions options, OwnerTime time, ILogger<PlanQuota> log)
    {
        _claude = claude;
        _options = options;
        _time = time;
        _log = log;
    }

    public bool IsKnown => _fiveHour != null || _weekly != null;

    /// <summary>The last reading. A window that has been refilled since counts as empty.</summary>
    public QuotaStatus Status
    {
        get
        {
            PlanWindow? _short = _current(_fiveHour);
            PlanWindow? _long = _current(_weekly);
            DateTime? _until = null;
            if (_short?.Used * 100 >= _options.FiveHourStop) _until = _short!.ResetsAt ?? DateTime.UtcNow.AddMinutes(30);
            if (_long?.Used * 100 >= _options.WeeklyStop)
            {
                DateTime _week = _long!.ResetsAt ?? DateTime.UtcNow.AddHours(3);
                if (_until == null || _week > _until) _until = _week;
            }
            return new QuotaStatus(_short, _long, _until);
        }
    }

    public async Task<DateTime?> TightUntil()
    {
        await _oneCheck.WaitAsync();
        try
        {
            if (DateTime.UtcNow - _checked > TimeSpan.FromMinutes(5))
            {
                if ((await _claude.Status(false)).State == ClaudeState.Ready) await _ask();
                _checked = DateTime.UtcNow;
            }
        }
        finally
        {
            _oneCheck.Release();
        }
        return Status.TightUntil;
    }

    /// <summary>Takes over what a run said about the limits.</summary>
    public void Note(JsonNode info)
    {
        JsonNode? _windows = info["unifiedWindows"];
        _fiveHour = _read(_windows?["five_hour"]) ?? _fiveHour;
        _weekly = _read(_windows?["seven_day"]) ?? _weekly;
        if (info["status"]?.ToString() == "rejected")
        {
            PlanWindow _full = new PlanWindow(1, _date(info["resetsAt"]));
            if (info["rateLimitType"]?.ToString().StartsWith("seven_day") == true) _weekly = _full;
            else _fiveHour = _full;
        }
        if (_windows != null) _checked = DateTime.UtcNow;
    }

    /// <summary>One line for the agents.</summary>
    public string Describe()
    {
        QuotaStatus _now = Status;
        string _text = $"Claude plan: {_show(_now.FiveHour)} of the 5-hour limit and {_show(_now.Weekly)} of the weekly limit used.";
        return _now.TightUntil == null ? _text : _text + $" It's tight: only urgent work starts before {_time.Show(_now.TightUntil)}, the rest has to wait until then.";
    }

    private async Task _ask()
    {
        string[] _args = { "-p", "--output-format", "text", "--tools", "", "--setting-sources", "", "--strict-mcp-config", "--no-session-persistence" };
        try
        {
            using (CancellationTokenSource _clock = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            using (Process _process = _claude.Start(_args))
            using (_clock.Token.Register(() => { if (!_process.HasExited) _process.Kill(true); }))
            {
                Task<string> _errors = _process.StandardError.ReadToEndAsync(CancellationToken.None);
                await _process.StandardInput.WriteAsync("/usage");
                _process.StandardInput.Close();
                string _text = await _process.StandardOutput.ReadToEndAsync(CancellationToken.None);
                await _errors;
                _fiveHour = _parse(_text, "Current session", _fiveHour);
                _weekly = _parse(_text, "Current week (all models)", _weekly);
                if (!IsKnown) _log.LogWarning("Claude Code's /usage said nothing about the limits");
            }
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning("Can't read the plan's usage: {Error}", ex.Message);
        }
    }

    /// <summary>Reads a line like "Current session: 3% used · 9m of 5h · resets Dec 25 at 6:30pm (Europe/Budapest)".</summary>
    private static PlanWindow? _parse(string text, string name, PlanWindow? last)
    {
        Match _line = Regex.Match(text, Regex.Escape(name) + @": (\d+)% used(?:.*?resets (.+?) \((.+?)\))?");
        if (!_line.Success) return last;

        DateTime? _resets = last?.ResetsAt > DateTime.UtcNow ? last.ResetsAt : null;
        string[] _formats = { "MMM d 'at' h:mmtt", "MMM d 'at' htt", "h:mmtt", "htt" };
        if (_resets == null && TimeZoneInfo.TryFindSystemTimeZoneById(_line.Groups[3].Value, out TimeZoneInfo? _zone)
            && DateTime.TryParseExact(_line.Groups[2].Value, _formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime _local))
        {
            DateTime _now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _zone);
            if (_local < _now.AddDays(-30)) _local = _local.AddYears(1);
            else if (_local < _now && !_line.Groups[2].Value.Contains("at")) _local = _local.AddDays(1);
            _resets = TimeZoneInfo.ConvertTimeToUtc(_local, _zone);
        }
        return new PlanWindow(int.Parse(_line.Groups[1].Value) / 100.0, _resets);
    }

    private static PlanWindow? _current(PlanWindow? window) => window?.ResetsAt < DateTime.UtcNow ? new PlanWindow(0, null) : window;

    private static PlanWindow? _read(JsonNode? window)
        => window?["utilization"] is { } _used ? new PlanWindow(_used.GetValue<double>(), _date(window["resetsAt"])) : null;

    private static DateTime? _date(JsonNode? seconds) => seconds == null ? null : DateTimeOffset.FromUnixTimeSeconds(seconds.GetValue<long>()).UtcDateTime;

    private static string _show(PlanWindow? window) => window == null ? "an unknown part" : $"{window.Used * 100:0}%";
}
