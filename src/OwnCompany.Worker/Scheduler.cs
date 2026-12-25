using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker;

/// <summary>Starts timed tasks. If the machine was off, a repeating task runs once and not for every day missed.</summary>
public class Scheduler : BackgroundService
{
    public static readonly string[] Repeats = { "daily", "weekdays", "weekly", "monthly" };

    private readonly WorkStore _work;
    private readonly OwnerTime _time;
    private readonly AuditLog _audit;

    public Scheduler(WorkStore work, OwnerTime time, AuditLog audit)
    {
        _work = work;
        _time = time;
        _audit = audit;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (WorkItem _item in _work.DueToStart(DateTime.UtcNow))
            {
                _work.Start(_item, _item.Schedule == null ? null : Next(_item.StartAt!.Value, _item.Schedule, DateTime.UtcNow));
                _audit.Write("scheduler", "started", _item.Id, _item.Title);
            }
            await Task.Delay(2000, stoppingToken);
        }
    }

    /// <summary>First occurrence after now, same hour on the owner's clock.</summary>
    public DateTime Next(DateTime start, string repeat, DateTime now)
    {
        DateTime _first = _time.ToLocal(start);
        for (int i = 1; ; i++)
        {
            DateTime _day = repeat switch
            {
                "weekly" => _first.AddDays(7 * i),
                "monthly" => _first.AddMonths(i),
                _ => _first.AddDays(i)
            };
            if (repeat == "weekdays" && (_day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)) continue;
            DateTime _next = _time.FromLocal(_day);
            if (_next > now) return _next;
        }
    }
}
