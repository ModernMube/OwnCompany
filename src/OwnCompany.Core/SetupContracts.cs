namespace OwnCompany.Core;

/// <summary>Missing means there's no Claude Code on this machine.</summary>
public enum ClaudeState { Missing, SignedOut, SigningIn, NoSubscription, Ready }

/// <summary>OnVps: the bot is read from there, this machine has nothing to set up.</summary>
public enum TelegramState { Missing, WaitingForOwner, Connected, OnVps }

/// <summary>The Claude Code program on this machine, and the subscription it is signed in with.</summary>
public record ClaudeStatus(ClaudeState State, string? Plan = null, DateTime? SignInEnds = null, string? Error = null);

/// <summary>The bot. Until the owner writes to it with the code, it belongs to nobody.</summary>
public record TelegramStatus(TelegramState State, string? BotName = null, string? PairCode = null, string? Error = null);

/// <summary>How far we got with the owner's Google account.</summary>
public enum MailState { Missing, SignedOut, SigningIn, Connected }

/// <summary>The owner's Gmail. Missing means we don't have the Google client file yet.</summary>
public record MailStatus(MailState State, string? Address = null, string? SignInUrl = null, string? Error = null, DateTime? Checked = null, bool CanSend = false);

/// <summary>The calendar of deadlines. It's off until the owner signs in to Google with that permission as well.</summary>
public record CalendarStatus(bool IsOn, string? Error = null);

/// <summary>The archive. Without an address it isn't set up yet, Error is about the last try.</summary>
public record NasStatus(string? Address = null, string? Share = null, string? User = null, string? Error = null, DateTime? Seen = null);

/// <summary>The password goes to the Keychain and never comes back from the worker.</summary>
public record NasLogin(string Address, string Share, string User, string Password);

/// <summary>The ones after IsDone are null only if an older worker answers.</summary>
public record SetupStatus(ClaudeStatus Claude, TelegramStatus Telegram, bool IsDone, MailStatus? Mail = null,
    CalendarStatus? Calendar = null, NasStatus? Nas = null, List<CodeProject>? Projects = null, Mandate? Mandate = null);

/// <summary>Content of the json that Google gives for a desktop client.</summary>
public record GoogleClientFile(string Json);

/// <summary>From BotFather.</summary>
public record BotToken(string Token);
