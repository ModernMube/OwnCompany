using OwnCompany.Core;

namespace OwnCompany.Worker;

/// <summary>Settings of the main machine, "Company" section.</summary>
public class WorkerOptions
{
    /// <summary>Empty means the per-user app data folder.</summary>
    public string DataPath { get; set; } = "";
    public string TimeZone { get; set; } = "Europe/Budapest";
    public string Model { get; set; } = "claude-opus-5-6";
    public int MaxSteps { get; set; } = 8;
    public int RunTimeoutMinutes { get; set; } = 10;
    /// <summary>Coding takes longer than anything else, and its check can be a whole test suite.</summary>
    public int CodeTimeoutMinutes { get; set; } = 45;
    public double CheckTimeoutMinutes { get; set; } = 10;
    public int CheckMemoryMb { get; set; } = 8192;
    public long DailyTokenLimit { get; set; } = 500_000;

    /// <summary>Percent of the Claude plan. Past these only urgent work gets started, the rest waits for the refill.</summary>
    public int FiveHourStop { get; set; } = 80;
    public int WeeklyStop { get; set; } = 90;

    /// <summary>How often we look into the mailbox.</summary>
    public int MailMinutes { get; set; } = 10;

    /// <summary>If a letter may or may not have gone out, how long to wait before each look among the sent ones.</summary>
    public double SentCheckSeconds { get; set; } = 15;

    /// <summary>How often the memory gets tidied.</summary>
    public double MemorySeconds { get; set; } = 60;

    /// <summary>Where the daily folders are. Empty means OwnCompany/Iroda in the user's home, out of reach of iCloud.</summary>
    public string OfficePath { get; set; } = "";

    /// <summary>How often we look into the sendbox, and how long a closed document stays on this machine.</summary>
    public int NasSeconds { get; set; } = 60;
    public double ArchiveHours { get; set; } = 24;
    public int NasPort { get; set; } = 445;
    public RelayLink Relay { get; set; } = new RelayLink();

    /// <summary>Where the 'claude' program is. Null means we look for it.</summary>
    public string? ClaudePath { get; set; }

    /// <summary>Keychain entry for the secrets. Empty means a file in the data folder, that's how it goes off macOS too.</summary>
    public string KeychainName { get; set; } = "OwnCompany";

    /// <summary>Only for tests, null means the real Telegram.</summary>
    public string? TelegramApiUrl { get; set; }

    /// <summary>Same for Google.</summary>
    public string? GoogleUrl { get; set; }

    /// <summary>Only for tests: lets the researcher open pages on this machine.</summary>
    public bool AllowLocalWeb { get; set; }

    public TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    public string OfficeFolder => OfficePath != "" ? OfficePath
        : DataPath != "" ? Path.Combine(DataPath, "Iroda")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OwnCompany", "Iroda");

    public string DataFolder => DataPath != "" ? DataPath
        : CompanyPaths.DataFolder;
}

/// <summary>How we reach the VPS. Without SshHost we go straight to the local port, handy for development.</summary>
public class RelayLink
{
    public string SshHost { get; set; } = "";
    public int SshPort { get; set; } = 22;
    public string SshUser { get; set; } = "ownco";
    public string SshKeyPath { get; set; } = "";

    /// <summary>Empty means the user's own ~/.ssh/known_hosts.</summary>
    public string KnownHostsPath { get; set; } = "";
    public int RemotePort { get; set; } = 5480;
    public int LocalPort { get; set; } = 5480;
}
