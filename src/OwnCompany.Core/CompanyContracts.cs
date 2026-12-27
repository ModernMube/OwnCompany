namespace OwnCompany.Core;

/// <summary>Something said about a task: a result, a question, the owner's answer.</summary>
public record WorkNote(long Id, long WorkItemId, string Author, string Text, DateTime At);

/// <summary>
/// A task with everything around it. Document is what it's about, Letter and Code are waiting for the owner's yes. Files are only names,
/// those can be downloaded. Attached is what the owner gave along with it, names again.
/// </summary>
public record WorkDetails(WorkItem Item, List<WorkNote> Notes, List<WorkItem> Subtasks, Document? Document = null,
    OutgoingLetter? Letter = null, CodeWork? Code = null, List<string>? Files = null, List<string>? Attached = null);

/// <summary>One colleague and how busy they are right now. FaceVersion is 0 as long as they have their original portrait.</summary>
public record StaffStatus(string Id, string Name, string Role, bool IsActive,
    long? CurrentWorkId, string? CurrentTitle, int Queued, long TokensToday, long FaceVersion = 0);

/// <summary>
/// New task from the owner's own hand. The key keeps a double click from making two. Documents are the registry numbers of the files
/// attached to it, those have to be handed in first.
/// </summary>
public record OwnerRequest(string Key, string Title, string Details, bool IsUrgent = false, List<string>? Documents = null);

/// <summary>What the owner may change on a task that isn't being worked on.</summary>
public record WorkEdit(string Title, string Details, DateTime? DueAt, DateTime? StartAt, bool IsUrgent = false);

/// <summary>What the owner typed under a task in the office.</summary>
public record OwnerAnswer(string Text);

/// <summary>Everything about a colleague that the owner can look at. Rules are the part of the prompt the program needs as it is.</summary>
public record StaffProfile(string Id, string Name, string Role, bool IsActive, string Prompt, string OriginalPrompt, string Rules,
    string Model, List<string> Models, string Effort, List<string> Efforts, long TokensThisWeek = 0, long Finished = 0);

/// <summary>What the owner may change on a colleague. Face is a PNG, null leaves the old one.</summary>
public record StaffEdit(string Name, string Prompt, string Model, string Effort, byte[]? Face = null, bool IsFaceDropped = false);
