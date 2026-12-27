namespace OwnCompany.Core;

/// <summary>Replies only covers answers to a letter that came in, Letters new ones as well.</summary>
public enum MandateScope { Replies, Letters }

/// <summary>
/// The owner's leave for Szintia to send letters without asking each time. Partners are the addresses it's good for, empty means
/// anybody the owner has written to from here before.
/// </summary>
public record Mandate(long Id, MandateScope Scope, List<string> Partners, int DailyLimit, DateTime GivenAt, DateTime ExpiresAt, int SentToday);

/// <summary>What the owner gives. Partners are separated by commas.</summary>
public record MandateEdit(MandateScope Scope, string Partners, int DailyLimit, int Days);
