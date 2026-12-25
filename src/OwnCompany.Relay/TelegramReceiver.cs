using OwnCompany.Core;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace OwnCompany.Relay;

/// <summary>
/// Long polls Telegram and stores what the owner writes. The offset only moves after the batch is on disk,
/// so a crash in between just means Telegram hands it over again.
/// </summary>
public class TelegramReceiver : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly RelayStore _store;
    private readonly RelayOptions _options;
    private readonly MainMachine _mainMachine;
    private readonly ILogger<TelegramReceiver> _log;
    private int? _offset;

    public TelegramReceiver(ITelegramBotClient bot, RelayStore store, RelayOptions options, MainMachine mainMachine, ILogger<TelegramReceiver> log)
    {
        _bot = bot;
        _store = store;
        _options = options;
        _mainMachine = mainMachine;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Update[] _updates = await _bot.GetUpdates(_offset, timeout: 30,
                    allowedUpdates: new[] { UpdateType.Message }, cancellationToken: stoppingToken);
                _offset = null;
                foreach (Update _update in _updates) _handle(_update.Message);
                if (_updates.Length > 0) _offset = _updates[^1].Id + 1;
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogWarning("Telegram polling failed, trying again soon: {Error}", ex.Message);
                await Task.Delay(5000, stoppingToken);
            }
        }
    }

    private void _handle(Message? message)
    {
        if (message == null) return;

        if (message.Chat.Type != ChatType.Private || message.Chat.Id != _options.OwnerChatId || message.From?.Id != _options.OwnerChatId)
        {
            _log.LogWarning("Dropped a message from chat {ChatId}, not the owner", message.Chat.Id);
            return;
        }

        if (string.IsNullOrWhiteSpace(message.Text))
        {
            _store.QueueText($"notext:{message.Id}", Texts.TextOnly);
            return;
        }

        bool _isNew = _store.AddIncoming(new RelayMessage(message.Id, message.Chat.Id, message.Text, DateTime.UtcNow));
        if (_isNew && !_mainMachine.IsOnline)
            _store.QueueText($"ack:{message.Id}", string.Format(Texts.Parked, _store.PendingCount()));
    }
}
