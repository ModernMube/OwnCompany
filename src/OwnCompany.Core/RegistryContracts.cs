namespace OwnCompany.Core;

/// <summary>Out is for the letters that leave through the office, once that's possible.</summary>
public enum DocumentDirection { In, Out }

/// <summary>What Brigi makes of a letter. The first two always land on the owner's desk.</summary>
public enum LetterKind { Reply, Task, Invoice, Info, Ad }

/// <summary>One line of Brigi's book. Without a Kind nobody has sorted it yet.</summary>
public record RegistryEntry(
    long Id,
    string No,
    DocumentDirection Direction,
    DateTime At,
    string Partner,
    string Address,
    string Subject,
    LetterKind? Kind,
    string Summary,
    DateTime? DueAt,
    long? WorkItemId,
    string Attachments,
    string Hash,
    string Link);

/// <summary>The entry together with what's in the letter, as plain text.</summary>
public record Letter(RegistryEntry Entry, string Text);

public record LetterKindEdit(LetterKind Kind);
