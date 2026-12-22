using Paperdoll.Core.Servers;

namespace Paperdoll.Core.Tests;

/// <summary>
/// The client over a real connection. Beside the other tests, on a busy computer, an answer can wait
/// longer than the client does, so this runs alone.
/// </summary>
[Collection(nameof(RunsAlone))]
public class ServerRedirectTests
{
    // A web server on this computer that answers every request the same way and counts them.
    private sealed class LocalServer : IDisposable
    {
        private readonly System.Net.HttpListener _listener = new();
        private int _requests;

        public LocalServer(string host, Action<System.Net.HttpListenerResponse> answer)
        {
            using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
            {
                probe.Start();
                Address = $"{host}:{((System.Net.IPEndPoint)probe.LocalEndpoint).Port}";
            }
            _listener.Prefixes.Add($"http://{Address}/");
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    Interlocked.Increment(ref _requests);
                    answer(context.Response);
                    context.Response.Close();
                }
            });
        }

        public string Address { get; }
        public int Requests => Volatile.Read(ref _requests);

        public void Dispose() => _listener.Close();
    }

    [Fact]
    public async Task A_server_cannot_send_Paperdoll_to_another_address()
    {
        using var elsewhere = new LocalServer("localhost", r => r.StatusCode = 200);
        using var picked = new LocalServer("127.0.0.1", r => r.Redirect($"http://{elsewhere.Address}/admin"));
        using var http = GameServers.NewClient();

        await Assert.ThrowsAsync<HttpRequestException>(() => new GameServers(http).BuildAsync(picked.Address, TestContext.Current.CancellationToken));

        Assert.Equal(1, picked.Requests);
        Assert.Equal(0, elsewhere.Requests);
    }
}
