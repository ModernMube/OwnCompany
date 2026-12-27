using System.Net.Sockets;

namespace OwnCompany.Worker.Claude;

/// <summary>
/// Claude Code starts this small process to reach our tools. It only carries lines between stdin/stdout and the worker's socket,
/// so no network port has to be opened. There's no time limit here, a tool may run somebody's tests, that's the worker's business.
/// </summary>
public static class ToolBridge
{
    public static async Task<int> Run(string socketPath, string runId)
    {
        SocketsHttpHandler _handler = new SocketsHttpHandler();
        _handler.ConnectCallback = async (context, token) =>
        {
            Socket _socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await _socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), token);
            return new NetworkStream(_socket, true);
        };
        using (HttpClient _http = new HttpClient(_handler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            while (await Console.In.ReadLineAsync() is { } _line)
            {
                HttpResponseMessage _response = await _http.PostAsync($"http://worker/tools/{runId}", new StringContent(_line));
                _response.EnsureSuccessStatusCode();
                string _answer = await _response.Content.ReadAsStringAsync();
                if (_answer != "") Console.Out.WriteLine(_answer);
            }
        }
        return 0;
    }
}
