using OwnCompany.Core;
using OwnCompany.Worker.Setup;

namespace OwnCompany.Tests;

/// <summary>First start: Claude sign-in, the bot, and what happens when the subscription says stop.</summary>
public class SetupTests
{
    private const string _token = "1:abcdefghijklmnopqrstuvwxyz0123456789";

    [Fact]
    public async Task Bot_answers_only_to_the_one_with_the_code()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ForgetSetup();
            await _office.StartWorker();

            await _client.ConnectBot("nem token");
            Assert.Equal((TelegramState.Missing, Worker.Texts.BadToken), await _telegram(_client));
            await _client.ConnectBot(_token + "refused");
            Assert.Equal((TelegramState.Missing, Worker.Texts.TokenRefused), await _telegram(_client));

            await _client.ConnectBot(_token);
            await _until(_client, s => s.Telegram.PairCode != null, "code");
            TelegramStatus _waiting = (await _client.Setup(false)).Telegram;
            Assert.Equal((TelegramState.WaitingForOwner, "szintia_bot"), (_waiting.State, _waiting.BotName));

            _office.Telegram.Write(666, "/start");
            _office.Telegram.Write(666, "/start rossz");
            _office.Telegram.Write(Office.Owner, "/start " + _waiting.PairCode);
            await _until(_client, s => s.Telegram.State == TelegramState.Connected, "pairing");

            _office.Claude.Script.Enqueue(FakeClaude.Says("Szia!"));
            _office.Telegram.Write(666, "én is itt vagyok");
            _office.Telegram.Write(Office.Owner, "szia");
            await Office.Until(() => _office.Telegram.Sent.Contains("Szia!"), "answer through the built-in relay");
            Assert.DoesNotContain(666, _office.Telegram.SentTo);
            Assert.Single(_office.Work.Finished(10));

            await _office.StopWorker();
            await _office.StartWorker();
            _office.Claude.Script.Enqueue(FakeClaude.Says("Megint itt."));
            _office.Telegram.Write(Office.Owner, "ott vagy?");
            await Office.Until(() => _office.Telegram.Sent.Contains("Megint itt."), "answer after a restart");
        }
    }

    [Fact]
    public async Task Secret_file_is_for_the_owner_only()
    {
        await using (Office _office = new Office())
        {
            Worker.WorkerOptions _options = _office.Options;
            _options.KeychainName = "";
            Secrets _secrets = new Secrets(_options);
            Assert.Null(_secrets.Read("telegram"));
            _secrets.Save("telegram", _token);
            Assert.Equal(_token, _secrets.Read("telegram"));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_options.DataFolder, "telegram.secret")));
        }
    }

    [Fact]
    public async Task Nobody_works_without_a_subscription_and_sign_in_fixes_it()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ClaudePlan = "none";
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "szia");
            await Office.Until(() => _office.Telegram.Sent.Contains(Worker.Texts.SignInNeeded), "sign-in notice");
            Assert.Empty(_office.Claude.Requests);
            Assert.Equal((WorkStatus.New, 0), (_office.Work.Get(1)!.Status, _office.Work.Get(1)!.Attempts));

            _office.ClaudePlan = "free";
            Assert.Equal(ClaudeState.NoSubscription, (await _client.Setup(true)).Claude.State);
            await _client.SignInToClaude();
            Assert.Equal(ClaudeState.SigningIn, (await _client.Setup(true)).Claude.State);
            await _until(_client, s => s.Claude.State == ClaudeState.Ready, "signed in");
            Assert.Equal("pro", (await _client.Setup(true)).Claude.Plan);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Used_up_plan_pauses_the_work_and_never_goes_on_for_money(bool wouldCharge)
    {
        await using (Office _office = new Office())
        {
            long _reset = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds();
            _office.Claude.Script.Enqueue(FakeClaude.Limit(_reset, wouldCharge));
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "szia");
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith("Elértük a Claude-előfizetésed keretét")), "limit notice");
            Assert.Equal((WorkStatus.New, 0), (_office.Work.Get(1)!.Status, _office.Work.Get(1)!.Attempts));
            Assert.Single(_office.Claude.Requests);
        }
    }

    private static async Task<(TelegramState, string?)> _telegram(CompanyClient client)
    {
        TelegramStatus _status = (await client.Setup(false)).Telegram;
        return (_status.State, _status.Error);
    }

    private static async Task _until(CompanyClient client, Func<SetupStatus, bool> condition, string what)
    {
        for (int i = 0; i < 150; i++)
        {
            if (condition(await client.Setup(true))) return;
            await Task.Delay(100);
        }
        Assert.Fail("Timed out waiting for: " + what);
    }
}
