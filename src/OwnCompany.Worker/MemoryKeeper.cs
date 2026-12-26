using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker;

/// <summary>Tidies the memory: what ran out goes, what's needed again and again is offered to be kept. Takes no tokens.</summary>
public class MemoryKeeper : BackgroundService
{
    private readonly MemoryStore _memory;
    private readonly StyleBook _styles;
    private readonly OwnerChat _chat;
    private readonly WorkerOptions _options;

    public MemoryKeeper(MemoryStore memory, StyleBook styles, OwnerChat chat, WorkerOptions options)
    {
        _memory = memory;
        _styles = styles;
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
            await Task.Delay(TimeSpan.FromSeconds(_options.MemorySeconds), stoppingToken);
        }
    }
}
