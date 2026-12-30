using System.Net.Http.Json;
using System.Net.Sockets;

namespace OwnCompany.Core;

/// <summary>Talks to the worker over its socket file. Only this user can open it, so there's no port and no password.</summary>
public class CompanyClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly HttpClient _patient;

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
        _patient = new HttpClient(_handler, false);
        _patient.BaseAddress = _http.BaseAddress;
        _patient.Timeout = TimeSpan.FromMinutes(10);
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
        => await _problem(await _http.PutAsJsonAsync("/staff/" + id, edit));

    public async Task Request(OwnerRequest request) => (await _http.PostAsJsonAsync("/work", request)).EnsureSuccessStatusCode();

    /// <summary>One of the files the colleagues made for this task. Problem says why there's none.</summary>
    public async Task<(byte[]? content, string? problem)> WorkFile(long id, string name)
    {
        HttpResponseMessage _response = await _patient.GetAsync($"/work/{id}/file?name={Uri.EscapeDataString(name)}");
        if (_response.StatusCode == System.Net.HttpStatusCode.BadRequest) return (null, await _response.Content.ReadFromJsonAsync<string>());
        return (await _response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync(), null);
    }

    /// <summary>These four say false when the task has moved on in the meantime.</summary>
    public async Task<bool> Accept(long id) => _done(await _http.PostAsync($"/work/{id}/accept", null));

    public async Task<bool> Answer(long id, string text) => _done(await _http.PostAsJsonAsync($"/work/{id}/answer", new OwnerAnswer(text)));

    /// <summary>For a task that's being worked on. Ádám stops whoever works on it for nothing.</summary>
    public async Task<bool> Change(long id, string text) => _done(await _http.PostAsJsonAsync($"/work/{id}/change", new OwnerAnswer(text)));

    public async Task<bool> Cancel(long id) => _done(await _http.PostAsync($"/work/{id}/cancel", null));

    public async Task<bool> Edit(long id, WorkEdit edit) => _done(await _http.PutAsJsonAsync($"/work/{id}", edit));

    /// <summary>Makes a letter out of what's on the desk, the owner goes on with it from there.</summary>
    public async Task<bool> StartLetter(long id) => _done(await _http.PostAsync($"/work/{id}/letter", null));

    public async Task<bool> SaveLetter(long id, LetterEdit letter) => _done(await _http.PutAsJsonAsync($"/work/{id}/letter", letter));

    /// <summary>The owner's approval, the worker sends it from here on. Returns what's wrong with it, null if nothing.</summary>
    public async Task<string?> SendLetter(long id, LetterEdit letter)
    {
        HttpResponseMessage _response = await _http.PostAsJsonAsync($"/work/{id}/send", letter);
        if (_response.StatusCode == System.Net.HttpStatusCode.BadRequest) return await _response.Content.ReadFromJsonAsync<string>();
        _done(_response);
        return null;
    }

    /// <summary>With fresh=false the Claude part can be a minute old.</summary>
    public async Task<SetupStatus> Setup(bool fresh) => (await _http.GetFromJsonAsync<SetupStatus>($"/setup?fresh={fresh}"))!;

    public async Task SignInToClaude() => (await _http.PostAsync("/setup/claude", null)).EnsureSuccessStatusCode();

    public async Task ConnectBot(string token) => (await _http.PostAsJsonAsync("/setup/telegram", new BotToken(token))).EnsureSuccessStatusCode();

    public async Task SetGoogleClient(string json) => (await _http.PostAsJsonAsync("/setup/gmail", new GoogleClientFile(json))).EnsureSuccessStatusCode();

    /// <summary>Gives back Google's page, that's where the owner has to say yes.</summary>
    public async Task<string> SignInToGmail()
        => (await (await _http.PostAsync("/setup/gmail/signin", null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<string>())!;

    public async Task ForgetGmail() => (await _http.PostAsync("/setup/gmail/forget", null)).EnsureSuccessStatusCode();

    /// <summary>Tries it out, and keeps it if it works. How it went is in the setup status.</summary>
    public async Task ConnectNas(NasLogin login) => (await _patient.PostAsJsonAsync("/setup/nas", login)).EnsureSuccessStatusCode();

    public async Task ForgetNas() => (await _http.PostAsync("/setup/nas/forget", null)).EnsureSuccessStatusCode();

    /// <summary>Newest first. Search looks into the documents too, null means any.</summary>
    public async Task<List<RegistryEntry>> Registry(string search, LetterKind? kind = null, DocumentType? type = null,
        DocumentStatus? status = null, DocumentDirection? direction = null)
    {
        string _url = "/registry?search=" + Uri.EscapeDataString(search);
        if (kind != null) _url += "&kind=" + kind;
        if (type != null) _url += "&type=" + type;
        if (status != null) _url += "&status=" + status;
        if (direction != null) _url += "&direction=" + direction;
        return (await _http.GetFromJsonAsync<List<RegistryEntry>>(_url))!;
    }

    public async Task<Document?> Document(long id)
    {
        HttpResponseMessage _response = await _http.GetAsync($"/registry/{id}");
        return _response.IsSuccessStatusCode ? await _response.Content.ReadFromJsonAsync<Document>() : null;
    }

    /// <summary>With forTask it's going to be attached to a new task, so Brigi doesn't put it on the desk as something to deal with.</summary>
    public async Task<TakenFile> HandIn(string name, Stream content, bool forTask = false)
    {
        string _url = $"/registry/files?name={Uri.EscapeDataString(name)}&forTask={forTask}";
        HttpResponseMessage _response = await _patient.PostAsync(_url, new StreamContent(content));
        return (await _response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<TakenFile>())!;
    }

    /// <summary>Gets a copy into today's folder, from the NAS if it's there.</summary>
    public async Task<FetchedCopy> Fetch(long id)
    {
        HttpResponseMessage _response = await _patient.PostAsync($"/registry/{id}/fetch", null);
        return (await _response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<FetchedCopy>())!;
    }

    public async Task GiveTask(long id, DocumentTask task) => (await _http.PostAsJsonAsync($"/registry/{id}/task", task)).EnsureSuccessStatusCode();

    public async Task<bool> CloseDocument(long id) => _done(await _http.PostAsync($"/registry/{id}/close", null));

    public async Task<bool> ReopenDocument(long id) => _done(await _http.PostAsync($"/registry/{id}/reopen", null));

    /// <summary>Out of the book for good, with its files. Returns why it can't be done, null if it went.</summary>
    public async Task<string?> RemoveDocument(long id) => await _problem(await _patient.DeleteAsync($"/registry/{id}"));

    /// <summary>What happens to a copy the owner changed: gets a number of its own, or goes.</summary>
    public async Task<bool> SettleCopy(long workId, bool keep) => _done(await _patient.PostAsync($"/work/{workId}/copy?keep={keep}", null));

    public async Task SetLetterKind(long id, LetterKind kind) => (await _http.PutAsJsonAsync($"/registry/{id}/kind", new LetterKindEdit(kind))).EnsureSuccessStatusCode();

    public async Task CheckMail() => (await _http.PostAsync("/mail/check", null)).EnsureSuccessStatusCode();

    public async Task FinishSetup() => (await _http.PostAsync("/setup/done", null)).EnsureSuccessStatusCode();

    public async Task StopWorker() => (await _http.PostAsync("/stop", null)).EnsureSuccessStatusCode();

    public async Task<List<MemoryEntry>> Memory() => (await _http.GetFromJsonAsync<List<MemoryEntry>>("/memory"))!;

    /// <summary>Without an id it's a new one. These all return what's wrong, or null.</summary>
    public async Task<string?> Remember(long? id, MemoryEdit edit)
        => await _problem(id == null ? await _http.PostAsJsonAsync("/memory", edit) : await _http.PutAsJsonAsync($"/memory/{id}", edit));

    public async Task<string?> KeepMemory(long id) => await _problem(await _http.PostAsync($"/memory/{id}/keep", null));

    public async Task<string?> Forget(long id) => await _problem(await _http.PostAsync($"/memory/{id}/forget", null));

    public async Task<string?> RestoreMemory(long id) => await _problem(await _http.PostAsync($"/memory/{id}/restore", null));

    public async Task<List<Bill>> Bills() => (await _http.GetFromJsonAsync<List<Bill>>("/bills"))!;

    /// <summary>Without an id it's a new one.</summary>
    public async Task<string?> SaveBill(long? id, BillEdit edit)
        => await _problem(id == null ? await _http.PostAsJsonAsync("/bills", edit) : await _http.PutAsJsonAsync($"/bills/{id}", edit));

    public async Task<bool> MoveBill(long id, BillMove move) => _done(await _http.PostAsJsonAsync($"/bills/{id}/state", move));

    /// <summary>The code goes into the owner's repository as a new branch, and the task is closed.</summary>
    public async Task<string?> TakeCode(long workId) => await _problem(await _patient.PostAsync($"/work/{workId}/code", null));

    public async Task<string?> SetProject(string path, string check) => await _problem(await _http.PostAsJsonAsync("/setup/projects", new CodeProject("", path, check)));

    public async Task ForgetProject(string name) => (await _http.PostAsync("/setup/projects/forget?name=" + Uri.EscapeDataString(name), null)).EnsureSuccessStatusCode();

    /// <summary>Lets Szintia send letters by herself, within these limits. Returns what's wrong with it, or null.</summary>
    public async Task<string?> GiveMandate(MandateEdit edit) => await _problem(await _http.PostAsJsonAsync("/setup/mandate", edit));

    public async Task RevokeMandate() => (await _http.PostAsync("/setup/mandate/revoke", null)).EnsureSuccessStatusCode();

    public async Task<string?> LearnFromMail() => await _problem(await _http.PostAsync("/style/mail", null));

    public async Task<string?> LearnFromCode(string folder) => await _problem(await _http.PostAsJsonAsync("/style/code", new CodeFolder(folder)));

    private static async Task<string?> _problem(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) return await response.Content.ReadFromJsonAsync<string>();
        response.EnsureSuccessStatusCode();
        return null;
    }

    public void Dispose()
    {
        _patient.Dispose();
        _http.Dispose();
    }

    private static bool _done(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }
}
