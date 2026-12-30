using OwnCompany.Core;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>What all desks need to do their work.</summary>
public record DeskTools(
    WorkStore Work,
    Registry Registry,
    LetterDesk Letters,
    MandateStore Mandates,
    MailLink Mail,
    MemoryStore Memory,
    StyleBook Styles,
    OwnerProfile Profile,
    DailyNews News,
    BillBook Bills,
    CodeRoom Code,
    OwnerChat Chat,
    AgentRunner Runner,
    AuditLog Audit,
    TokenMeter Meter,
    OwnerTime Time,
    PlanQuota Quota,
    StaffFiles Staff,
    WorkerOptions Options,
    ILoggerFactory Logs);

/// <summary>
/// An agent's desk: takes their tasks one at a time, watches the clock, and sorts out what to do when it goes wrong.
/// A failed task gets a second try, after that GiveUp decides. If it's taken away meanwhile, the run ends, so it costs no more tokens.
/// </summary>
public abstract class Desk : BackgroundService
{
    private const int _maxAttempts = 2;
    private readonly string _agent;
    private readonly ILogger _log;

    protected DeskTools Tools { get; }

    protected Desk(string agent, DeskTools tools)
    {
        _agent = agent;
        Tools = tools;
        _log = tools.Logs.CreateLogger("Desk." + agent);
    }

    protected virtual int Minutes => Tools.Options.RunTimeoutMinutes;

    /// <summary>One full run. Throw AgentFailedException if it can't be done.</summary>
    protected abstract Task Handle(WorkItem item, CancellationToken token);

    protected abstract void GiveUp(WorkItem item, string reason);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Tools.Work.RecoverInterrupted(_agent);
        while (!stoppingToken.IsCancellationRequested)
        {
            WorkItem? _item = Tools.Work.TakeNext(_agent, await Tools.Quota.TightUntil());
            TimeSpan _pause = _item == null ? TimeSpan.FromMilliseconds(500) : await _tryHandle(_item, stoppingToken);
            await Task.Delay(_pause, stoppingToken);
        }
    }

    /// <summary>Returns how long to rest before the next one.</summary>
    private async Task<TimeSpan> _tryHandle(WorkItem item, CancellationToken token)
    {
        using (CancellationTokenSource _clock = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            _clock.CancelAfter(TimeSpan.FromMinutes(Minutes));
            Task _watching = _watch(item.Id, _clock);
            try
            {
                await Handle(item, _clock.Token);
                return TimeSpan.Zero;
            }
            catch (Exception) when (!token.IsCancellationRequested && Tools.Work.IsTakenAway(item.Id))
            {
                Tools.Audit.Write(_agent, "stopped", item.Id, "");
                return TimeSpan.Zero;
            }
            catch (AgentFailedException ex)
            {
                return _failed(item, ex.Message);
            }
            catch (OperationCanceledException) when (_clock.IsCancellationRequested && !token.IsCancellationRequested)
            {
                return _failed(item, $"not finished in {Minutes} minutes");
            }
            catch (WorkPausedException ex)
            {
                Tools.Work.PutBack(item.Id, false);
                Tools.Chat.Send(ex.Key, ex.Message);
                return TimeSpan.FromMinutes(1);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                _log.LogWarning("Task {Id} stays in the queue: {Error}", item.Id, ex.Message);
                Tools.Work.PutBack(item.Id, false);
                return TimeSpan.FromSeconds(30);
            }
            finally
            {
                _clock.Cancel();
                await _watching;
            }
        }
    }

    private async Task _watch(long id, CancellationTokenSource clock)
    {
        using (PeriodicTimer _timer = new PeriodicTimer(TimeSpan.FromSeconds(1)))
        {
            try
            {
                while (await _timer.WaitForNextTickAsync(clock.Token))
                {
                    if (Tools.Work.IsTakenAway(id)) clock.Cancel();
                }
            }
            catch (OperationCanceledException) { }
        }
    }

    private TimeSpan _failed(WorkItem item, string reason)
    {
        _log.LogWarning("Task {Id} failed: {Error}", item.Id, reason);
        Tools.Audit.Write(_agent, "failed", item.Id, reason);
        if (item.Attempts < _maxAttempts)
        {
            Tools.Work.PutBack(item.Id, true);
            return TimeSpan.FromSeconds(2);
        }
        GiveUp(item, reason);
        return TimeSpan.Zero;
    }
}
