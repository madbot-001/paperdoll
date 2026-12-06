using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Servers;
using Paperdoll.Core.Store;

namespace Paperdoll.Core.Tests;

/// <summary>The rules for matching a server, checked before and when it is done.</summary>
public sealed class ServerMatchTests
{
    private static readonly string Server = new('b', 40);
    private static readonly string Copy = new('a', 40);
    private static readonly ForkInfo DeltaV = KnownForks.Find("deltav")!;

    private static ServerBuild Build(string? fork, string? version) => new(fork, version, null);

    private static ServerMatchCheck Check(ServerBuild build, ForkSource? source = null, string? version = null) =>
        ServerMatch.Check(build, _ => source ?? ForkSource.Download, version == null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["deltav"] = version });

    [Fact]
    public void A_known_editable_fork_at_a_commit_can_be_matched_and_the_copy_is_compared()
    {
        var none = Check(Build("delta-v", Server));
        var same = Check(Build("delta-v", Server), version: Server);
        var other = Check(Build("delta-v", Server), version: Copy);

        Assert.All([none, same, other], c => Assert.True(c.CanMatch));
        Assert.All([none, same, other], c => Assert.Equal(DeltaV, c.Fork));
        Assert.Equal([LocalCopy.None, LocalCopy.SameBuild, LocalCopy.OtherBuild], [none.Copy, same.Copy, other.Copy]);
        Assert.Equal(Copy, other.LocalCommit);
        Assert.Null(none.LocalVersion);
    }

    [Theory]
    [InlineData(null, null, ServerMatchProblem.UnknownFork, "This server runs a fork it does not name, which Paperdoll does not know.")]
    [InlineData("hardlight", "b", ServerMatchProblem.UnknownFork, "This server runs hardlight, which Paperdoll does not know.")]
    [InlineData("rmc14", "b", ServerMatchProblem.NotEditable, "This server runs RMC-14, which Paperdoll cannot edit yet.")]
    [InlineData("delta-v", "EF7FF844F6B46B1592AECCD59A47E414317CA20262A158C0A1780481FD0E2AC8", ServerMatchProblem.NotACommit, "This server gives its version as EF7FF844F6B46B1592AECCD59A47E414317CA20262A158C0A1780481FD0E2AC8, not a git commit, so it cannot be matched.")]
    [InlineData("delta-v", null, ServerMatchProblem.NotACommit, "This server gives its version as nothing, not a git commit, so it cannot be matched.")]
    public void A_build_that_cannot_be_matched_says_why(string? fork, string? version, ServerMatchProblem problem, string reason)
    {
        // "b" stands for the server's real commit; the others are given as they are.
        var check = Check(Build(fork, version == "b" ? Server : version));

        Assert.False(check.CanMatch);
        Assert.Equal(problem, check.Problem);
        Assert.Equal(reason, check.Reason);
    }

    [Fact]
    public void A_fork_read_from_a_game_folder_is_refused_whatever_its_version()
    {
        var check = Check(Build("delta-v", Server), ForkSource.FromFolder("/games/dv"), ForkVersions.OfFolder(Server, 1));

        Assert.Equal(ServerMatchProblem.GameFolder, check.Problem);
        Assert.Equal("Delta-V is read from a game folder as it is on disk, so it cannot be moved to the server's version. To match this server, switch Delta-V back to Download on the Forks tab.", check.Reason);
    }

    [Fact]
    public void A_launcher_copy_matches_only_a_server_on_its_own_commit()
    {
        var source = ForkSource.FromLauncher("/launcher");
        var onServers = ForkVersions.OfLauncher(Server, "9f8e7d6c5b4a", 1);
        var onOther = ForkVersions.OfLauncher(Copy, "9f8e7d6c5b4a", 1);
        var withoutCommit = ForkVersions.OfLauncher(null, "9f8e7d6c5b4a", 1);

        var same = Check(Build("delta-v", Server), source, onServers);
        var other = Check(Build("delta-v", Server), source, onOther);
        var unknown = Check(Build("delta-v", Server), source, withoutCommit);

        Assert.True(same.CanMatch);
        Assert.Equal(LocalCopy.SameBuild, same.Copy);
        Assert.Equal(ServerMatchProblem.LauncherBuild, other.Problem);
        Assert.Equal($"Delta-V is a copy of the SS14 launcher's {Copy[..8]} (launcher), not of the server's version {Server[..8]}. Join that server once with the launcher, then choose Update for Delta-V on the Forks tab to copy its build; or switch Delta-V to Download.", other.Reason);
        Assert.Equal(ServerMatchProblem.LauncherBuild, unknown.Problem);
        Assert.Contains("the SS14 launcher's 9f8e7d6c (launcher), not", unknown.Reason);
    }

    // The session around the check: the same rules refuse the match, in the same words, and a copy already at the server's commit is not fetched again.
    private static (EditorSession Session, MemoryForkStore Downloads) NewSession(string? forkId, string? version)
    {
        var downloads = new MemoryForkStore();
        var info = System.Text.Json.JsonSerializer.Serialize(new { build = new { fork_id = forkId, version } });
        var http = new StubHttp(_ => StubHttp.Json(info));
        return (new EditorSession(new SourcedForkStore(downloads)) { ServerHttp = new HttpClient(http) }, downloads);
    }

    [Theory]
    [InlineData("hardlight", "b")]
    [InlineData("rmc14", "b")]
    [InlineData("delta-v", "not-a-commit")]
    public async Task Matching_a_server_refuses_with_the_checks_own_words(string fork, string version)
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, downloads) = NewSession(fork, version == "b" ? Server : version);
        await using var _s = session;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SyncToServerAsync("ss14://play.example.org", ct: ct));
        var check = await session.CheckServerAsync(new ServerBuild(fork, version == "b" ? Server : version, null), ct);

        Assert.False(check.CanMatch);
        Assert.Equal(check.Reason, thrown.Message);
        Assert.Empty(downloads.SyncedToCommits);
    }

    [Fact]
    public async Task Matching_a_server_for_a_fork_read_from_a_folder_refuses_with_the_checks_own_words()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("paperdoll-match-").FullName;
        try
        {
            var folder = TestGameFolders.Write(Directory.CreateDirectory(Path.Combine(root, "dv")).FullName, "b");
            TestGameFolders.Git(folder, "git@github.com:DeltaV-Station/Delta-v.git");
            var (session, downloads) = NewSession("delta-v", Server);
            await using var _s = session;
            await session.UseFolderAsync(DeltaV, folder, ct);

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SyncToServerAsync("ss14://play.example.org", ct: ct));

            Assert.Equal((await session.CheckServerAsync(new ServerBuild("delta-v", Server, null), ct)).Reason, thrown.Message);
            Assert.Contains("switch Delta-V back to Download on the Forks tab", thrown.Message);
            Assert.Empty(downloads.SyncedToCommits);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_copy_already_at_the_servers_commit_is_not_fetched_again_and_another_is_moved()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, downloads) = NewSession("delta-v", Server);
        await using var _s = session;
        await downloads.SyncToCommitAsync(DeltaV, Server, ct);
        downloads.SyncedToCommits.Clear();

        var same = await session.SyncToServerAsync("ss14://play.example.org", ct: ct);

        Assert.Equal((DeltaV, Server, Server), same);
        Assert.Empty(downloads.SyncedToCommits);

        await downloads.SyncToCommitAsync(DeltaV, Copy, ct);
        downloads.SyncedToCommits.Clear();

        var moved = await session.SyncToServerAsync("ss14://play.example.org", ct: ct);

        Assert.Equal((DeltaV, Server, Copy), moved);
        Assert.Equal([Server], downloads.SyncedToCommits);
    }

    [Fact]
    public async Task A_fork_not_downloaded_yet_is_downloaded_at_the_servers_commit()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, downloads) = NewSession("delta-v", Server);
        await using var _s = session;

        var result = await session.SyncToServerAsync("ss14://play.example.org", ct: ct);

        Assert.Equal((DeltaV, Server, (string?)null), result);
        Assert.Equal([Server], downloads.SyncedToCommits);
    }
}
