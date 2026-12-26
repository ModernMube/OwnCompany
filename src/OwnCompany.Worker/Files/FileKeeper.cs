using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Files;

/// <summary>Makes the round every minute: the day's folder first, then the NAS if there is one.</summary>
public class FileKeeper : BackgroundService
{
    private readonly FileRoom _room;
    private readonly DailyFolder _daily;
    private readonly NasLink _nas;
    private readonly OwnerChat _chat;
    private readonly WorkerOptions _options;
    private readonly ILogger<FileKeeper> _log;

    public FileKeeper(FileRoom room, DailyFolder daily, NasLink nas, OwnerChat chat, WorkerOptions options, ILogger<FileKeeper> log)
    {
        _room = room;
        _daily = daily;
        _nas = nas;
        _chat = chat;
        _options = options;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _room.WriteOutgoing();
                _room.CleanCopies();
                _daily.Tidy();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning("Trouble with the daily folder: {Error}", ex.Message);
            }
            if (_nas.IsSet) await _visit();
            await Task.Delay(TimeSpan.FromSeconds(_options.NasSeconds), stoppingToken);
        }
    }

    /// <summary>Files stay where they are if it doesn't work out. The owner only hears about it after a whole day.</summary>
    private async Task _visit()
    {
        try
        {
            using (NasSession _session = await _nas.Enter())
            {
                await Task.Run(() =>
                {
                    _room.PickUp(_session);
                    _room.PutAway(_session);
                });
            }
            _nas.Worked();
        }
        catch (Exception ex)
        {
            _log.LogWarning("The visit to the NAS failed: {Error}", ex.Message);
            DateTime _since = _nas.Failed(ex is NasException ? ex.Message : string.Format(Texts.NasProblem, ex.Message));
            if (_since < DateTime.UtcNow.AddDays(-1)) _chat.Send($"nas:{_since:yyyyMMddHHmm}", string.Format(Texts.NasDown, ex.Message));
        }
    }
}
