using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Setup;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker;

/// <summary>
/// Tidies the memory: what ran out goes, what's needed again and again is offered to be kept. Finished copies of code go too, and it looks
/// after the owner's profile and the daily summary. No tokens.
/// </summary>
public class MemoryKeeper : BackgroundService
{
    private readonly MemoryStore _memory;
    private readonly StyleBook _styles;
    private readonly CodeRoom _code;
    private readonly OwnerProfile _profile;
    private readonly DailyNews _news;
    private readonly SetupStore _setup;
    private readonly OwnerTime _time;
    private readonly OwnerChat _chat;
    private readonly WorkerOptions _options;

    public MemoryKeeper(MemoryStore memory, StyleBook styles, CodeRoom code, OwnerProfile profile, DailyNews news, SetupStore setup, OwnerTime time, OwnerChat chat, WorkerOptions options)
    {
        _memory = memory;
        _styles = styles;
        _code = code;
        _profile = profile;
        _news = news;
        _setup = setup;
        _time = time;
        _chat = chat;
        _options = options;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            _memory.Clean();
            foreach (MemoryEntry _often in _memory.All().Where(m => m.Level == MemoryLevel.ShortTerm && m.Uses >= MemoryStore.KeepAfter))
                _chat.Send($"keep:{_often.Id}", string.Format(Texts.MemoryOften, _often.Text, _often.Id));
            _styles.LearnFromLetters();
            _code.Clean();
            _news.Keep(DateTime.UtcNow);
            _profile.Keep();
            if (_setup.Data.IsDone && _time.ToLocal(DateTime.UtcNow).Hour is >= 8 and < 20) _profile.AskForTime();
            await Task.Delay(TimeSpan.FromSeconds(_options.MemorySeconds), stoppingToken);
        }
    }
}
