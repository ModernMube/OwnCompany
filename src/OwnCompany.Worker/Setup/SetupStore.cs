using System.Text.Json;
using OwnCompany.Core;

namespace OwnCompany.Worker.Setup;

/// <summary>What the setup found out. No secrets in here.</summary>
public record SetupData(long OwnerId = 0, string? BotName = null, bool IsDone = false, string? MailAddress = null, DateTime? MailSince = null)
{
    public bool CanSend { get; init; }
    public bool HasCalendar { get; init; }
    public string? CalendarAccount { get; init; }
    public string? CalendarId { get; init; }
    public string? NasAddress { get; init; }
    public string? NasShare { get; init; }
    public string? NasUser { get; init; }
    public DateTime? NasDownSince { get; init; }
    public List<CodeProject> Projects { get; init; } = new List<CodeProject>();
}

/// <summary>Keeps it in setup.json in the data folder.</summary>
public class SetupStore
{
    private readonly string _path;
    private readonly object _gate = new object();

    public SetupData Data { get; private set; }

    public SetupStore(WorkerOptions options)
    {
        _path = Path.Combine(options.DataFolder, "setup.json");
        Data = File.Exists(_path) ? JsonSerializer.Deserialize<SetupData>(File.ReadAllText(_path))! : new SetupData();
    }

    public void Change(Func<SetupData, SetupData> change)
    {
        lock (_gate)
        {
            Data = change(Data);
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(Data));
            File.Move(_path + ".new", _path, true);
        }
    }
}
