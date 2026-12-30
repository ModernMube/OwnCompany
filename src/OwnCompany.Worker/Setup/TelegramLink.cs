using System.Security.Cryptography;
using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Relay;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace OwnCompany.Worker.Setup;

/// <summary>
/// Gets the bot going from this machine: checks the token, finds out who the owner is, then runs a relay in here.
/// With a VPS set it stays out of the way, a bot can only be read from one place.
/// </summary>
public class TelegramLink : BackgroundService
{
    private readonly WorkerOptions _options;
    private readonly Secrets _secrets;
    private readonly SetupStore _setup;
    private readonly Agents.StaffFiles _staff;
    private readonly Agents.OwnerProfile _profile;
    private readonly ILoggerFactory _logs;
    private readonly ILogger _log;
    private CancellationTokenSource _change = new CancellationTokenSource();
    private string? _code;
    private string? _error;

    public TelegramLink(WorkerOptions options, Secrets secrets, SetupStore setup, Agents.StaffFiles staff, Agents.OwnerProfile profile, ILoggerFactory logs)
    {
        _options = options;
        _secrets = secrets;
        _setup = setup;
        _staff = staff;
        _profile = profile;
        _logs = logs;
        _log = logs.CreateLogger<TelegramLink>();
    }

    private bool _isOnVps => _options.Relay.SshHost != "";

    public TelegramStatus Status
    {
        get
        {
            SetupData _data = _setup.Data;
            if (_isOnVps) return new TelegramStatus(TelegramState.OnVps);
            if (_data.BotName == null) return new TelegramStatus(TelegramState.Missing, Error: _error);
            if (_data.OwnerId == 0) return new TelegramStatus(TelegramState.WaitingForOwner, _data.BotName, _code, _error);
            return new TelegramStatus(TelegramState.Connected, _data.BotName, Error: _error);
        }
    }

    /// <summary>Takes a new token. The old one stays if this one is no good.</summary>
    public async Task Connect(string token)
    {
        if (!Regex.IsMatch(token, @"^\d+:[A-Za-z0-9_-]{30,}$")) { _error = Texts.BadToken; return; }
        try
        {
            User _bot = await _client(token).GetMe();
            _secrets.Save("telegram", token);
            _code = null;
            _error = null;
            _setup.Change(s => s with { OwnerId = 0, BotName = _bot.Username });
            Interlocked.Exchange(ref _change, new CancellationTokenSource()).Cancel();
        }
        catch (ApiRequestException)
        {
            _error = Texts.TokenRefused;
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException)
        {
            _error = string.Format(Texts.TelegramDown, ex.Message);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_isOnVps) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            using (CancellationTokenSource _until = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _change.Token))
            {
                try
                {
                    string? _token = _setup.Data.BotName == null ? null : _secrets.Read("telegram");
                    if (_token == null) await Task.Delay(Timeout.Infinite, _until.Token);
                    else if (_setup.Data.OwnerId == 0) await _findOwner(_token, _until.Token);
                    else await _runRelay(_token, _setup.Data.OwnerId, _until.Token);
                }
                catch (OperationCanceledException) when (_until.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    _log.LogWarning("Telegram link is down, trying again soon: {Error}", ex.Message);
                    _error = string.Format(Texts.TelegramDown, ex.Message);
                    await Task.Delay(5000, stoppingToken).ContinueWith(t => { });
                }
            }
        }
    }

    /// <summary>Whoever sends the code from the setup screen is the owner. Anybody else who finds the bot is ignored.</summary>
    private async Task _findOwner(string token, CancellationToken until)
    {
        TelegramBotClient _bot = _client(token);
        _code ??= RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10);
        int? _offset = null;
        while (true)
        {
            Update[] _updates = await _bot.GetUpdates(_offset, timeout: 20, allowedUpdates: new[] { UpdateType.Message }, cancellationToken: until);
            _error = null;
            foreach (Update _update in _updates)
            {
                _offset = _update.Id + 1;
                if (_update.Message is not { Chat.Type: ChatType.Private, From: { } _from } _message) continue;
                if (_message.Text?.Trim() != _code && _message.Text?.Trim() != "/start " + _code) continue;

                await _bot.GetUpdates(_offset, timeout: 0, cancellationToken: until);
                _setup.Change(s => s with { OwnerId = _from.Id });
                _code = null;
                _log.LogInformation("The owner is paired with the bot");
                await _bot.SendMessage(_message.Chat.Id, string.Format(Texts.Paired, _staff.NameOf(Staff.Szintia)), cancellationToken: until);
                _profile.AskForTime();
                return;
            }
        }
    }

    private async Task _runRelay(string token, long owner, CancellationToken until)
    {
        List<string> _args = new List<string>
        {
            "--Relay:BotToken=" + token, "--Relay:OwnerChatId=" + owner, "--Relay:Port=" + _options.Relay.LocalPort,
            "--Relay:DbPath=" + Path.Combine(_options.DataFolder, $"relay-{token.Split(':')[0]}.db"),
        };
        if (_options.TelegramApiUrl != null) _args.Add("--Relay:TelegramApiUrl=" + _options.TelegramApiUrl);

        await using (WebApplication _relay = RelayApp.Build(_args.ToArray(), _logs))
        {
            await _relay.StartAsync(until);
            _error = null;
            await Task.Delay(Timeout.Infinite, until).ContinueWith(t => { });
            await _relay.StopAsync();
        }
    }

    private TelegramBotClient _client(string token) => new TelegramBotClient(new TelegramBotClientOptions(token, _options.TelegramApiUrl));
}
