using System.Text.Json;
using Paperdoll.Core.Servers;

namespace Paperdoll.Core.Tests;

public class GameServersTests
{
    [Theory]
    [InlineData("ss14://play.example.org", "http://play.example.org:1212/info")]
    [InlineData("ss14://play.example.org:1300/", "http://play.example.org:1300/info")]
    [InlineData("ss14s://play.example.org/server-2/", "https://play.example.org/server-2/info")]
    [InlineData("ss14s://play.example.org:4430", "https://play.example.org:4430/info")]
    [InlineData("192.0.2.5", "http://192.0.2.5:1212/info")]
    [InlineData("192.0.2.5:1215", "http://192.0.2.5:1215/info")]
    public void Addresses_turn_into_info_pages_as_the_launcher_reads_them(string address, string expected)
    {
        Assert.Equal(new Uri(expected), GameServers.InfoUri(address));
    }

    [Fact]
    public void Other_schemes_are_refused()
    {
        Assert.Throws<FormatException>(() => GameServers.InfoUri("https://play.example.org"));
    }

    [Fact]
    public void A_servers_build_says_its_fork_and_commit()
    {
        using var doc = JsonDocument.Parse("""
            {"connect_address":"","build":{"engine_version":"260.0.0","fork_id":"delta-v",
             "version":"b712672c5f8734c2f0b5fd2c0e2a1a7f7c7e1b2a","download_url":"https://example.org/client.zip"}}
            """);

        var build = GameServers.ReadBuild(doc.RootElement);

        Assert.Equal("delta-v", build.ForkId);
        Assert.True(build.IsCommit);
        Assert.False(new ServerBuild("x", "EF7FF844F6B46B1592AECCD59A47E414317CA20262A158C0A1780481FD0E2AC8", null).IsCommit);
        Assert.False(GameServers.ReadBuild(JsonDocument.Parse("{}").RootElement).IsCommit);
    }

    [Fact]
    public void The_hub_list_is_read_busiest_first()
    {
        using var doc = JsonDocument.Parse("""
            [{"address":"ss14://quiet.example.org","statusData":{"name":"Quiet","players":2,"soft_max_players":40}},
             {"address":"ss14s://busy.example.org","statusData":{"name":"Busy","players":80}},
             {"address":"ss14://broken.example.org","statusData":null}]
            """);

        var servers = GameServers.ReadHub(doc.RootElement);

        Assert.Equal(["Busy", "Quiet"], servers.Select(s => s.Name));
        Assert.Equal(40, servers[1].MaxPlayers);
    }

    // Each way the hub marks a server 18+ or not, with different player counts to keep the order checked.
    private const string TaggedHub = """
        [{"address":"ss14://tagged.example.org","statusData":{"name":"Tagged","players":10,"tags":["rp:med","18+"]},"inferredTags":[]},
         {"address":"ss14://yes.example.org","statusData":{"name":"Says yes","players":30,"tags":["18+:yes","lang:en"]},"inferredTags":[]},
         {"address":"ss14://named.example.org","statusData":{"name":"[18+] Named","players":20,"tags":["lang:en"]},"inferredTags":["18+","rp:low"]},
         {"address":"ss14://upper.example.org","statusData":{"name":"Upper case","players":5,"tags":["18+:TRUE"]},"inferredTags":[]},
         {"address":"ss14://no.example.org","statusData":{"name":"Says no","players":40,"tags":["18+:false","rp:high"]},"inferredTags":[]},
         {"address":"ss14://none.example.org","statusData":{"name":"No tags","players":1},"inferredTags":[]},
         {"address":"ss14://odd.example.org","statusData":{"name":"Odd tags","players":2,"tags":[5,null,"18+:no"]},"inferredTags":"18+"}]
        """;

    [Fact]
    public void Servers_the_hub_tags_18_plus_are_marked_in_every_way_it_says_so_and_the_order_is_kept()
    {
        using var doc = JsonDocument.Parse(TaggedHub);

        var servers = GameServers.ReadHub(doc.RootElement);

        Assert.Equal(["Says no", "Says yes", "[18+] Named", "Tagged", "Upper case", "Odd tags", "No tags"], servers.Select(s => s.Name));
        Assert.Equal(["Says yes", "[18+] Named", "Tagged", "Upper case"], servers.Where(s => s.Adult).Select(s => s.Name));
        Assert.Equal(["Says no", "Odd tags", "No tags"], servers.Where(s => !s.Adult).Select(s => s.Name));
    }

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

    [Fact]
    public async Task A_server_may_send_Paperdoll_to_another_page_of_its_own()
    {
        var stub = new StubHttp(request => request.RequestUri!.AbsolutePath == "/info"
            ? new HttpResponseMessage(System.Net.HttpStatusCode.PermanentRedirect) { Headers = { Location = new Uri("/new/info", UriKind.Relative) } }
            : StubHttp.Json("""{"build":{"fork_id":"delta-v"}}"""));
        using var http = GameServers.NewClient(stub);

        Assert.Equal("delta-v", (await new GameServers(http).BuildAsync("ss14s://play.example.org", TestContext.Current.CancellationToken)).ForkId);
        Assert.Equal(["https://play.example.org/info", "https://play.example.org/new/info"], stub.Requests.Select(r => r.AbsoluteUri));
    }

    [Fact]
    public async Task A_server_sending_Paperdoll_round_in_circles_is_given_up_on()
    {
        var stub = new StubHttp(_ => new HttpResponseMessage(System.Net.HttpStatusCode.Found) { Headers = { Location = new Uri("/info", UriKind.Relative) } });
        using var http = GameServers.NewClient(stub);

        await Assert.ThrowsAsync<HttpRequestException>(() => new GameServers(http).BuildAsync("ss14s://play.example.org", TestContext.Current.CancellationToken));
        Assert.InRange(stub.Requests.Count, 2, 10);
    }

    [Fact]
    public async Task An_answer_too_large_to_be_a_servers_page_is_refused()
    {
        var stub = new StubHttp(_ => new HttpResponseMessage { Content = new ByteArrayContent(new byte[GameServers.MaxReplyBytes + 1]) });
        using var http = GameServers.NewClient(stub);

        await Assert.ThrowsAsync<HttpRequestException>(() => new GameServers(http).BuildAsync("ss14s://play.example.org", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Sessions_reach_servers_through_the_guarded_client()
    {
        await using var session = TestForks.Session();

        Assert.Equal(GameServers.MaxReplyBytes, session.ServerHttp.MaxResponseContentBufferSize);
    }
}
