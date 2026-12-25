namespace OwnCompany.Relay;

/// <summary>Settings of the VPS side. The bot token comes from the environment, never from a file in the repo.</summary>
public class RelayOptions
{
    public string BotToken { get; set; } = "";
    public long OwnerChatId { get; set; }
    public string DbPath { get; set; } = "data/relay.db";
    public int Port { get; set; } = 5480;
    public int KeepDays { get; set; } = 7;

    /// <summary>Only for tests, null means the real Telegram.</summary>
    public string? TelegramApiUrl { get; set; }
}
