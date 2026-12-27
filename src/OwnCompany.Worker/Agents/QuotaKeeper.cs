using OwnCompany.Core;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The part of Ádám's job that needs no thinking, so it costs no tokens: near the plan's limit he moves everything
/// that can wait to after the refill, and brings it back when there's room again.
/// </summary>
public class QuotaKeeper : BackgroundService
{
    private readonly PlanQuota _quota;
    private readonly WorkStore _work;
    private readonly OwnerChat _chat;
    private readonly AuditLog _audit;
    private readonly OwnerTime _time;
    private readonly StaffFiles _staff;

    public QuotaKeeper(PlanQuota quota, WorkStore work, OwnerChat chat, AuditLog audit, OwnerTime time, StaffFiles staff)
    {
        _quota = quota;
        _work = work;
        _chat = chat;
        _audit = audit;
        _time = time;
        _staff = staff;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            DateTime? _until = await _quota.TightUntil();
            if (_until != null || _quota.IsKnown)
                foreach (WorkItem _item in _work.BringBack(_until)) _audit.Write(Staff.Adam, "resumed", _item.Id, _item.Title);
            if (_until != null)
            {
                List<WorkItem> _moved = _work.Postpone(_until.Value);
                foreach (WorkItem _item in _moved) _audit.Write(Staff.Adam, "postponed", _item.Id, $"until {_time.Show(_until)}");
                string _refill = _time.ToLocal(_until.Value).ToString("MM.dd. HH:mm");
                if (_moved.Count > 0) _chat.Send($"tight:{_until:yyyyMMddHH}", string.Format(Texts.Postponed, _staff.NameOf(Staff.Adam), _refill));
            }
            await Task.Delay(1000, stoppingToken);
        }
    }
}
