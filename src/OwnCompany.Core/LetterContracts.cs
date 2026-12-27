namespace OwnCompany.Core;

/// <summary>Draft can be changed by anybody, Failed only waits for the owner. In between it's on its way, and nobody can touch it.</summary>
public enum LetterState { Draft, Approved, Sending, Sent, Failed }

/// <summary>
/// A letter waiting in the office to be sent. AnswerTo is the registry number of the one it replies to, No is its own, that comes
/// with the approval. Missing is what the writer couldn't know, Held is why Szintia couldn't send it by the owner's mandate.
/// </summary>
public record OutgoingLetter(long WorkItemId, string To, string Subject, string Body, string Missing,
    string? AnswerTo, LetterState State, string? No, string? Error, string? Held = null);

/// <summary>The letter as the owner has it on the screen. This goes out to the last character, or nothing does.</summary>
public record LetterEdit(string To, string Subject, string Body);
