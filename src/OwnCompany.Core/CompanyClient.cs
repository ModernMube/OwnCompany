using System.Net.Http.Json;
using System.Net.Sockets;

namespace OwnCompany.Core;

/// <summary>Talks to the worker over its socket file. Only this user can open it, so there's no port and no password.</summary>
public class CompanyClient : IDisposable
{
    private readonly HttpClient _http;

    public CompanyClient(string socketPath)
    {
        SocketsHttpHandler _handler = new SocketsHttpHandler();
        _handler.ConnectCallback = async (context, token) =>
        {
            Socket _socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await _socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), token);
                return new NetworkStream(_socket, true);
            }
            catch
            {
                _socket.Dispose();
                throw;
            }
        };
        _http = new HttpClient(_handler);
        _http.BaseAddress = new Uri("http://worker");
        _http.Timeout = TimeSpan.FromSeconds(10);
    }

    /// <summary>Open tasks, and the last few hundred finished ones if asked for.</summary>
    public async Task<List<WorkItem>> Work(bool withFinished)
        => (await _http.GetFromJsonAsync<List<WorkItem>>($"/work?finished={withFinished}"))!;

    public async Task<WorkDetails?> Details(long id)
    {
        HttpResponseMessage _response = await _http.GetAsync($"/work/{id}");
        return _response.IsSuccessStatusCode ? await _response.Content.ReadFromJsonAsync<WorkDetails>() : null;
    }

    public async Task<List<StaffStatus>> Staff() => (await _http.GetFromJsonAsync<List<StaffStatus>>("/staff"))!;

    /// <summary>Older ones don't even know the question.</summary>
    public async Task<bool> IsWorkerOld()
    {
        HttpResponseMessage _response = await _http.GetAsync("/version");
        if (_response.StatusCode == System.Net.HttpStatusCode.NotFound) return true;
        return await _response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<int>() < CompanyPaths.ApiVersion;
    }

    public async Task<QuotaStatus> Quota() => (await _http.GetFromJsonAsync<QuotaStatus>("/quota"))!;

    public async Task<StaffProfile> Profile(string id) => (await _http.GetFromJsonAsync<StaffProfile>("/staff/" + id))!;

    public Task<byte[]> Face(string id) => _http.GetByteArrayAsync($"/staff/{id}/face");

    /// <summary>Returns what's wrong with it, null if it went through.</summary>
    public async Task<string?> EditProfile(string id, StaffEdit edit)
    {
        HttpResponseMessage _response = await _http.PutAsJsonAsync("/staff/" + id, edit);
        if (_response.StatusCode == System.Net.HttpStatusCode.BadRequest) return await _response.Content.ReadFromJsonAsync<string>();
        _response.EnsureSuccessStatusCode();
        return null;
    }

    public async Task Request(OwnerRequest request) => (await _http.PostAsJsonAsync("/work", request)).EnsureSuccessStatusCode();

    /// <summary>These four say false when the task has moved on in the meantime.</summary>
    public async Task<bool> Accept(long id) => _done(await _http.PostAsync($"/work/{id}/accept", null));

    public async Task<bool> Answer(long id, string text) => _done(await _http.PostAsJsonAsync($"/work/{id}/answer", new OwnerAnswer(text)));

    public async Task<bool> Cancel(long id) => _done(await _http.PostAsync($"/work/{id}/cancel", null));

    public async Task<bool> Edit(long id, WorkEdit edit) => _done(await _http.PutAsJsonAsync($"/work/{id}", edit));

    /// <summary>With fresh=false the Claude part can be a minute old.</summary>
    public async Task<SetupStatus> Setup(bool fresh) => (await _http.GetFromJsonAsync<SetupStatus>($"/setup?fresh={fresh}"))!;

    public async Task SignInToClaude() => (await _http.PostAsync("/setup/claude", null)).EnsureSuccessStatusCode();

    public async Task ConnectBot(string token) => (await _http.PostAsJsonAsync("/setup/telegram", new BotToken(token))).EnsureSuccessStatusCode();

    public async Task SetGoogleClient(string json) => (await _http.PostAsJsonAsync("/setup/gmail", new GoogleClientFile(json))).EnsureSuccessStatusCode();

    /// <summary>Gives back Google's page, that's where the owner has to say yes.</summary>
    public async Task<string> SignInToGmail()
        => (await (await _http.PostAsync("/setup/gmail/signin", null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<string>())!;

    public async Task ForgetGmail() => (await _http.PostAsync("/setup/gmail/forget", null)).EnsureSuccessStatusCode();

    /// <summary>Newest first. Search looks into the letters too.</summary>
    public async Task<List<RegistryEntry>> Registry(string search, LetterKind? kind)
        => (await _http.GetFromJsonAsync<List<RegistryEntry>>($"/registry?search={Uri.EscapeDataString(search)}&kind={kind}"))!;

    public async Task<Letter?> Letter(long id)
    {
        HttpResponseMessage _response = await _http.GetAsync($"/registry/{id}");
        return _response.IsSuccessStatusCode ? await _response.Content.ReadFromJsonAsync<Letter>() : null;
    }

    /// <summary>The whole mail as it came, attachments included.</summary>
    public Task<byte[]> LetterFile(long id) => _http.GetByteArrayAsync($"/registry/{id}/file");

    public async Task SetLetterKind(long id, LetterKind kind) => (await _http.PutAsJsonAsync($"/registry/{id}/kind", new LetterKindEdit(kind))).EnsureSuccessStatusCode();

    public async Task CheckMail() => (await _http.PostAsync("/mail/check", null)).EnsureSuccessStatusCode();

    public async Task FinishSetup() => (await _http.PostAsync("/setup/done", null)).EnsureSuccessStatusCode();

    public async Task StopWorker() => (await _http.PostAsync("/stop", null)).EnsureSuccessStatusCode();

    public void Dispose() => _http.Dispose();

    private static bool _done(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }
}
