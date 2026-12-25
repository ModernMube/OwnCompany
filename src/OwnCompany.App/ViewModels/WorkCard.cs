using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>A task as it shows up in a list or on a desk.</summary>
public class WorkCard
{
    public WorkItem Item { get; }

    public WorkCard(WorkItem item) { Item = item; }

    /// <summary>On the board the lane says most of it already.</summary>
    public bool IsOnBoard { get; init; }

    public string Title => Item.Title;
    public string Number => "#" + Item.Id;
    public string Kind => Words.Kind(Item.OfficeKind);
    public string Status => Words.Status(Item.Status);
    public Person Person => Person.Of(Item.Assignee);
    public bool IsWorking => Item.Status == WorkStatus.InProgress;
    public bool IsFinished => Item.Status is WorkStatus.Closed or WorkStatus.Rejected;
    public string Holder => _holder + (Item.IsUrgent && !IsFinished ? " · sürgős" : "");
    private string _holder => IsOnBoard && Item.Status is not (WorkStatus.Assigned or WorkStatus.Rejected) ? Person.Name : $"{Person.Name} · {Status.ToLower()}";
    public string FromWhom => $"{Words.Name(Item.Assignee)}, {Words.When(Item.Created)}";

    /// <summary>The date that matters: when it starts, when it's due, or else when it came in.</summary>
    public DateTime Date => Item.StartAt ?? Item.DueAt ?? Item.Created;

    public string Line
    {
        get
        {
            string _repeat = Words.Repeat(Item.Schedule);
            if (Item.IsPostponed) return "a keret újratöltése után, " + Words.When(Item.StartAt!.Value);
            if (Item.StartAt != null && Item.Status == WorkStatus.Scheduled) return "indul: " + Words.When(Item.StartAt.Value) + (_repeat == "" ? "" : ", " + _repeat);
            if (Item.DueAt != null) return "határidő: " + Words.When(Item.DueAt.Value);
            return Words.When(Item.Created);
        }
    }
}

/// <summary>One remark in the talk about a task.</summary>
public class NoteLine
{
    public WorkNote Note { get; }

    public NoteLine(WorkNote note) { Note = note; }

    public string Text => Note.Text;
    public string Who => $"{Words.Name(Note.Author)}, {Words.When(Note.At)}";
    public Person Person => Person.Of(Note.Author);
}
