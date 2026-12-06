using System.Net;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>
/// A made-up server hub, info pages and GitHub, answered from tables, so no test reaches the network.
/// Every server is at the address <c>ss14://&lt;key&gt;.example.org</c>.
/// </summary>
internal sealed class FakeServers
{
    public static readonly string A = new('a', 40);
    public static readonly string B = new('b', 40);
    public static readonly string C = new('c', 40);
    public static readonly string D = new('d', 40);
    public static readonly string E = new('e', 40);
    public static readonly string F = new('f', 40);

    /// <summary>The hub's list: key, name, players, tags, inferred tags; most-played first as the hub sorts nothing itself.</summary>
    public static readonly (string Key, string Name, int Players, string Tags, string Inferred)[] Listed =
    [
        ("quiet", "Quiet Corner", 2, "[\"lang:en\"]", "[]"),
        ("same", "Bar Same Build", 30, "[\"lang:en\",\"rp:med\"]", "[]"),
        ("other", "Bar Other Build", 25, "[\"18+:false\"]", "[]"),
        ("fresh", "Ward Not Downloaded", 20, "[]", "[]"),
        ("folder", "Wizards Folder", 15, "[]", "[]"),
        ("mystery", "Mystery Fork", 12, "[]", "[]"),
        ("marines", "Marines", 10, "[]", "[]"),
        ("odd", "Odd Version", 8, "[]", "[]"),
        ("club", "Night Bar [18+]", 6, "[\"lang:en\"]", "[\"18+\"]"),
        ("velvet", "Velvet Room", 5, "[\"18+\",\"erp\"]", "[]"),
        ("down", "Offline Server", 3, "[]", "[]"),
    ];

    /// <summary>What each server's info page says: fork_id and version (null for no page).</summary>
    public Dictionary<string, (string Fork, string Version)?> Builds { get; } = new()
    {
        ["quiet"] = ("delta-v", A),
        ["same"] = ("delta-v", A),
        ["other"] = ("delta-v", B),
        ["fresh"] = ("Trauma", C),
        ["folder"] = ("wizards", D),
        ["mystery"] = ("hardlight", E),
        ["marines"] = ("rmc14", F),
        ["odd"] = ("delta-v", "2.0.1"),
        ["club"] = ("delta-v", A),
        ["velvet"] = ("delta-v", A),
        ["down"] = null,
    };

    /// <summary>Answers a GitHub comparison, given the copy's commit and the server's; null for 404.</summary>
    public Func<string, string, string?>? Compare { get; set; }

    /// <summary>Whether the hub answers with an error, as when it is down.</summary>
    public bool HubDown { get; set; }

    public StubHttp Handler { get; }

    public FakeServers()
    {
        Handler = new StubHttp(Answer);
    }

    public HttpClient Client => new(Handler);

    public static string Address(string key) => $"ss14://{key}.example.org";

    public IEnumerable<Uri> Requests
    {
        get
        {
            lock (Handler.Requests)
                return Handler.Requests.ToList();
        }
    }

    public int HubRequests => Requests.Count(u => u.Host == "hub.spacestation14.com");

    public int InfoRequests(string key) => Requests.Count(u => u.Host == $"{key}.example.org");

    public int CompareRequests => Requests.Count(u => u.Host == "api.github.com");

    public string HubJson() =>
        "[" + string.Join(",", Listed.Select(s =>
            $$"""{"address":"{{Address(s.Key)}}/","statusData":{"name":"{{s.Name}}","players":{{s.Players}},"soft_max_players":40,"tags":{{s.Tags}}},"inferredTags":{{s.Inferred}}}""")) + "]";

    private HttpResponseMessage? Answer(HttpRequestMessage request)
    {
        var uri = request.RequestUri!;
        if (uri.Host == "hub.spacestation14.com")
            return HubDown ? StubHttp.Json("{}", HttpStatusCode.ServiceUnavailable) : StubHttp.Json(HubJson());
        if (uri.Host == "api.github.com")
        {
            // .../compare/<local>...<server>?per_page=1
            var pair = uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf('/') + 1)..].Split("...");
            return Compare?.Invoke(pair[0], pair[1]) is { } json ? StubHttp.Json(json) : StubHttp.Json("""{"message":"Not Found"}""", HttpStatusCode.NotFound);
        }
        var key = uri.Host.Split('.')[0];
        return Builds.GetValueOrDefault(key) is { } build
            ? StubHttp.Json(System.Text.Json.JsonSerializer.Serialize(new { build = new { fork_id = build.Fork, version = build.Version, engine_version = "270.0.0" } }))
            : null;
    }

    /// <summary>A session over the test forks (and the real known forks' ids) that asks these fake servers.</summary>
    public EditorSession Session(MemoryForkStore? downloads = null) =>
        new(new Paperdoll.Core.Store.SourcedForkStore(downloads ?? new MemoryForkStore())) { ServerHttp = Client };
}
