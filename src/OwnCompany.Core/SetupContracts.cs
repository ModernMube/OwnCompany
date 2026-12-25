namespace OwnCompany.Core;

public enum ClaudeState { Missing, SignedOut, SigningIn, NoSubscription, Ready }

public enum TelegramState { Missing, WaitingForOwner, Connected, OnVps }

/// <summary>The Claude Code program on this machine, and the subscription it is signed in with.</summary>
public record ClaudeStatus(ClaudeState State, string? Plan = null, DateTime? SignInEnds = null, string? Error = null);

/// <summary>The bot. Until the owner writes to it with the code, it belongs to nobody.</summary>
public record TelegramStatus(TelegramState State, string? BotName = null, string? PairCode = null, string? Error = null);

public enum MailState { Missing, SignedOut, SigningIn, Connected }

/// <summary>The owner's Gmail. Missing means we don't have the Google client file yet.</summary>
public record MailStatus(MailState State, string? Address = null, string? SignInUrl = null, string? Error = null, DateTime? Checked = null);

/// <summary>Mail is null only if an older worker answers.</summary>
public record SetupStatus(ClaudeStatus Claude, TelegramStatus Telegram, bool IsDone, MailStatus? Mail = null);

/// <summary>Content of the json that Google gives for a desktop client.</summary>
public record GoogleClientFile(string Json);

public record BotToken(string Token);
