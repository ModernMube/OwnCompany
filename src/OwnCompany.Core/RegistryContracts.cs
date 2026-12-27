namespace OwnCompany.Core;

/// <summary>Came to us or was made here.</summary>
public enum DocumentDirection { In, Out }

/// <summary>A mail is one document together with its attachments.</summary>
public enum DocumentType { Mail, File, Outgoing }

/// <summary>Waiting has a number but no task yet. It's the tasks that move it on, see the triggers in CompanyDb.</summary>
public enum DocumentStatus { Waiting, Processing, Closed }

/// <summary>What Brigi makes of a letter. The first two always land on the owner's desk.</summary>
public enum LetterKind { Reply, Task, Invoice, Info, Ad }

/// <summary>
/// One line of Brigi's book. An incoming one without a Kind hasn't been read yet. Holder is whoever has it right now, null once
/// it's closed. The file is at Path on this machine, or at ArchivePath on the NAS.
/// </summary>
public record RegistryEntry(
    long Id,
    string No,
    DocumentDirection Direction,
    DocumentType Type,
    DateTime At,
    string Partner,
    string Address,
    string Subject,
    LetterKind? Kind,
    string Summary,
    DateTime? DueAt,
    DocumentStatus Status,
    string? Holder,
    long? WorkItemId,
    string Attachments,
    string Hash,
    string Link,
    string? Path,
    string? ArchivePath);

/// <summary>The entry together with what's in it, as plain text. Empty for a file we can't read.</summary>
public record Document(RegistryEntry Entry, string Text);

/// <summary>The owner sorts a letter by hand.</summary>
public record LetterKindEdit(LetterKind Kind);

/// <summary>What the owner wants done with a document. The key keeps a repeated click from making two tasks.</summary>
public record DocumentTask(string Key, string Text);

/// <summary>Answer to a file handed in. If we've had the very same one, No is the number it already has.</summary>
public record TakenFile(string No, bool IsNew);

/// <summary>Where the copy from the archive went, or why there isn't one.</summary>
public record FetchedCopy(string? Path, string? Problem);
