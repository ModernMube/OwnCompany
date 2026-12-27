using OwnCompany.Core;

namespace OwnCompany.Worker.Agents;

/// <summary>Anybody who gets subtasks from Ádám and hands back a text. Those who need tools for it have a class of their own.</summary>
public class Colleague : Desk
{
    private readonly StaffMember _who;

    public Colleague(StaffMember who, DeskTools tools) : base(who.Id, tools) { _who = who; }

    protected override async Task Handle(WorkItem item, CancellationToken token)
    {
        if (item.SourceType == StyleBook.Source)
        {
            await _writeGuide(item, token);
            return;
        }
        string _result = await Do(item, token);
        if (Tools.Work.FinishSubtask(item, _result)) Tools.Audit.Write(_who.Id, "finished", item.Id, "");
    }

    /// <summary>The work itself, returns what Ádám gets back.</summary>
    protected virtual Task<string> Do(WorkItem item, CancellationToken token)
        => Tools.Runner.Run(_who.Id, item.Id, new List<Storage.ChatLine>(), Describe(item), new AgentTool[0], item.IsCareful, token);

    protected string Describe(WorkItem item)
        => $"[now {Tools.Time.Show(DateTime.UtcNow)}, due {Tools.Time.Show(item.DueAt)}]\nTask #{item.Id}: {item.Title}\n\n{item.Details}"
            + Tools.Registry.Quote(item.RegistryNo);

    private async Task _writeGuide(WorkItem item, CancellationToken token)
    {
        string _request = await Tools.Styles.Request(item, token);
        string _guide = await Tools.Runner.Run(_who.Id, item.Id, new List<Storage.ChatLine>(), _request, new AgentTool[0], item.IsCareful, token);
        Tools.Memory.CheckGuide(_who.Id, _guide);
        if (Tools.Work.ToOffice(item.Id, OfficeItemKind.Result, _who.Id, _guide)) Tools.Audit.Write(_who.Id, "guide_written", item.Id, "");
    }

    protected override void GiveUp(WorkItem item, string reason)
    {
        if (item.SourceType == StyleBook.Source) Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, _who.Id, string.Format(Texts.StyleFailed, reason));
        else Tools.Work.FailSubtask(item, reason, string.Format(Texts.ColleagueFailed, Tools.Staff.NameOf(_who.Id), reason));
    }
}
