using System.Net;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Store;

namespace Paperdoll.Core.Tests;

/// <summary>Asking GitHub how far apart two commits of a fork are, which is only ever a hint.</summary>
public sealed class CompareCommitsTests
{
    private static readonly ForkInfo Fork = new("a", "Fork A", "owner/a", "main", AppearanceModel.New, false, []);
    private static readonly string Local = new('a', 40);
    private static readonly string Server = new('b', 40);

    private static GitHubForkStore Store(StubHttp http, string? token = null, TimeSpan? timeout = null) =>
        new("unused", new HttpClient(http), token) { CompareTimeout = timeout ?? TimeSpan.FromSeconds(5) };

    private static StubHttp Answering(string json, HttpStatusCode status = HttpStatusCode.OK) => new(_ => StubHttp.Json(json, status));

    [Theory]
    [InlineData("ahead", 3, 0)]
    [InlineData("behind", 0, 2)]
    [InlineData("diverged", 4, 7)]
    [InlineData("identical", 0, 0)]
    public async Task The_counts_and_status_are_read_from_the_comparison(string status, int ahead, int behind)
    {
        var http = Answering($$"""{"status":"{{status}}","ahead_by":{{ahead}},"behind_by":{{behind}},"total_commits":{{ahead}},"commits":[{"sha":"x"}],"files":[]}""");

        var distance = await Store(http).CompareCommitsAsync(Fork, Local, Server, TestContext.Current.CancellationToken);

        Assert.Equal(new CommitDistance(status, ahead, behind), distance);
    }

    [Fact]
    public async Task The_request_names_the_copy_first_the_server_second_asks_for_one_commit_and_carries_the_token()
    {
        string? auth = null;
        var http = new StubHttp(request =>
        {
            auth = request.Headers.Authorization?.ToString();
            return StubHttp.Json("""{"status":"ahead","ahead_by":1,"behind_by":0}""");
        });

        await Store(http, token: "t0ken").CompareCommitsAsync(Fork, Local, Server, TestContext.Current.CancellationToken);

        Assert.Equal(new Uri($"https://api.github.com/repos/owner/a/compare/{Local}...{Server}?per_page=1"), Assert.Single(http.Requests));
        Assert.Equal("Bearer t0ken", auth);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_refusal_or_missing_commit_gives_nothing_not_an_error(HttpStatusCode status)
    {
        var http = Answering("""{"message":"no"}""", status);

        Assert.Null(await Store(http).CompareCommitsAsync(Fork, Local, Server, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("""{"status":"ahead"}""")]
    [InlineData("""{"status":"ahead","ahead_by":"many","behind_by":0}""")]
    public async Task An_answer_that_is_not_a_comparison_gives_nothing(string body)
    {
        Assert.Null(await Store(Answering(body)).CompareCommitsAsync(Fork, Local, Server, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Being_offline_gives_nothing()
    {
        var http = new StubHttp(_ => throw new HttpRequestException("No such host is known."));

        Assert.Null(await Store(http).CompareCommitsAsync(Fork, Local, Server, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_slow_answer_is_given_up_on_after_the_timeout_but_cancelling_still_stops_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var slow = new StubHttp(_ => StubHttp.Json("{}")) { Hold = new TaskCompletionSource() };
        Assert.Null(await Store(slow, timeout: TimeSpan.FromMilliseconds(50)).CompareCommitsAsync(Fork, Local, Server, ct));

        using var cancel = new CancellationTokenSource();
        var waiting = Store(slow).CompareCommitsAsync(Fork, Local, Server, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
}
