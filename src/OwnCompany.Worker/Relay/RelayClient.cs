using System.Net.Http.Json;
using OwnCompany.Core;

namespace OwnCompany.Worker.Relay;

/// <summary>The four things we ask from the VPS, over the tunnel's local end.</summary>
public class RelayClient
{
    private readonly HttpClient _http;

    public RelayClient(WorkerOptions options)
    {
        _http = new HttpClient();
        _http.BaseAddress = new Uri($"http://127.0.0.1:{options.Relay.LocalPort}");
        _http.Timeout = TimeSpan.FromSeconds(40);
    }

    /// <summary>Waits up to 25 seconds for something to arrive.</summary>
    public async Task<List<RelayMessage>> WaitForMessages(CancellationToken token)
        => await _http.GetFromJsonAsync<List<RelayMessage>>("/inbox?wait=25", token) ?? new List<RelayMessage>();

    public async Task Acknowledge(long[] messageIds, CancellationToken token)
        => (await _http.PostAsJsonAsync("/inbox/ack", new AckRequest(messageIds), token)).EnsureSuccessStatusCode();

    public async Task Send(OutgoingText text, CancellationToken token)
        => (await _http.PostAsJsonAsync("/outbox", text, token)).EnsureSuccessStatusCode();

    /// <summary>Hands over the coming reminders, gets back the keys already sent.</summary>
    public async Task<string[]> SyncReminders(List<RelayReminder> reminders, CancellationToken token)
    {
        HttpResponseMessage _response = await _http.PutAsJsonAsync("/reminders", reminders, token);
        _response.EnsureSuccessStatusCode();
        return (await _response.Content.ReadFromJsonAsync<ReminderReport>(token))!.SentKeys;
    }
}
