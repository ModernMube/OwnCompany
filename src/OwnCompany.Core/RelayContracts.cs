namespace OwnCompany.Core;

/// <summary>
/// A message from the owner, parked on the VPS until the main machine picks it up.
/// Keyed by the chat's message id, because Telegram restarts update ids at random after a quiet week.
/// </summary>
public record RelayMessage(long MessageId, long ChatId, string Text, DateTime ReceivedAt, long BotId = 0);

/// <summary>Message ids the main machine has safely stored.</summary>
public record AckRequest(long[] MessageIds);

/// <summary>Text for the owner. The key makes a resend harmless.</summary>
public record OutgoingText(string Key, string Text);

/// <summary>Reminder the VPS can send on its own, even with the main machine off.</summary>
public record RelayReminder(string Key, DateTime DueAt, string Text);

/// <summary>Keys of the reminders that already went out.</summary>
public record ReminderReport(string[] SentKeys);
