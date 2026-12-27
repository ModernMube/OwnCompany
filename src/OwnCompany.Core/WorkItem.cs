namespace OwnCompany.Core;

/// <summary>Where a task stands. Order follows its usual life.</summary>
public enum WorkStatus { New, Scheduled, Assigned, InProgress, InOffice, Closed, Rejected }

/// <summary>What kind of thing is waiting on the owner's desk.</summary>
public enum OfficeItemKind { Result, ApprovalRequest, Question, Notice }

/// <summary>
/// One task in the company, whatever it came from. SourceType + SourceRef is unique, that's what keeps us from doing the same thing
/// twice. Postponed ones wait for the Claude plan to refill, careful ones are worth more thinking. Project is the code Bálint works on.
/// </summary>
public record WorkItem(
    long Id,
    long? ParentId,
    string Title,
    string Details,
    string SourceType,
    string SourceRef,
    string? Assignee,
    WorkStatus Status,
    OfficeItemKind? OfficeKind,
    DateTime Created,
    DateTime? DueAt,
    string? Schedule,
    string? RegistryNo,
    int Attempts,
    DateTime? StartAt,
    bool IsUrgent = false,
    bool IsPostponed = false,
    bool IsCareful = false,
    string? Project = null);

/// <summary>Agent ids, as they are stored in the db.</summary>
public static class Staff
{
    public const string Owner = "owner";
    public const string Szintia = "szintia";
    public const string Adam = "adam";
    public const string Brigi = "brigi";
    public const string Veronika = "veronika";
    public const string Balint = "balint";
    public const string Zsuzsa = "zsuzsa";
    public const string Lajos = "lajos";

    /// <summary>The colleagues in the order we list them, without the owner.</summary>
    public static readonly string[] Everybody = { Szintia, Adam, Brigi, Veronika, Balint, Zsuzsa, Lajos };
}
