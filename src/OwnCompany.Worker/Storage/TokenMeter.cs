namespace OwnCompany.Worker.Storage;

/// <summary>Counts tokens per day so a runaway agent can't eat the budget.</summary>
public class TokenMeter
{
    private readonly CompanyDb _db;
    private readonly WorkerOptions _options;

    public TokenMeter(CompanyDb db, WorkerOptions options)
    {
        _db = db;
        _options = options;
    }

    public string Today => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _options.Zone).ToString("yyyy-MM-dd");

    public bool IsUsedUp => _db.Count("SELECT SUM(Tokens) FROM TokenUsage WHERE Day=$day", ("$day", Today)) >= _options.DailyTokenLimit;

    public long SpentToday(string agent)
        => _db.Count("SELECT Tokens FROM TokenUsage WHERE Day=$day AND Agent=$agent", ("$day", Today), ("$agent", agent));

    /// <summary>Last seven days, today included.</summary>
    public long SpentThisWeek(string agent)
        => _db.Count("SELECT SUM(Tokens) FROM TokenUsage WHERE Day>date($day, '-7 days') AND Agent=$agent", ("$day", Today), ("$agent", agent));

    public void Add(string agent, long tokens)
        => _db.Exec("""
            INSERT INTO TokenUsage(Day, Agent, Tokens) VALUES($day, $agent, $tokens)
            ON CONFLICT(Day, Agent) DO UPDATE SET Tokens = Tokens + excluded.Tokens
            """, ("$day", Today), ("$agent", agent), ("$tokens", tokens));
}
