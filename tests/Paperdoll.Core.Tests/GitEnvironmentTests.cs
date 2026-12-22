using Paperdoll.Core.Forks;
using Paperdoll.Core.Store;

namespace Paperdoll.Core.Tests;

[CollectionDefinition(nameof(GitEnvironment), DisableParallelization = true)]
public sealed class GitEnvironment;

/// <summary>The store when Paperdoll was started with git's own variables set. They are the whole process's, so nothing runs beside these.</summary>
[Collection(nameof(GitEnvironment))]
public sealed class GitEnvironmentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("paperdoll-test-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("GIT_DIR", "")]
    [InlineData("GIT_OBJECT_DIRECTORY", "objects")]
    [InlineData("GIT_COMMON_DIR", "")]
    public async Task The_store_is_the_only_repository_git_touches(string variable, string inside)
    {
        var ct = TestContext.Current.CancellationToken;
        var fork = new ForkInfo("a", "a", "test/a", "main", AppearanceModel.New, false, []);
        var source = GitForkStoreTests.SourceRepo.Create(_root, "a", new() { ["Resources/Prototypes/a.yml"] = "- type: x\n  id: y\n" });
        var other = GitForkStoreTests.SourceRepo.Create(_root, "other", new() { ["f"] = "1" });
        other.Commit(new() { ["f"] = "2" });
        var dropped = other.DropLastCommit();
        var store = new GitForkStore(Path.Combine(_root, "store.git"));
        string? held;
        Environment.SetEnvironmentVariable(variable, Path.Combine(other.Folder, ".git", inside));
        try
        {
            await store.InitializeAsync(ct);
            await store.SyncAsync(fork, source.Url, ct);
            await store.CleanUpAsync(ct: ct);
            held = await store.CommitOfAsync("a", ct);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        Assert.Equal(source.Head, held);
        Assert.True(File.Exists(Path.Combine(store.Directory, "HEAD")));
        Assert.Equal("commit", GitForkStoreTests.GitIn(other.Folder, "cat-file", "-t", dropped).Trim());
        Assert.NotEmpty(GitForkStoreTests.GitIn(other.Folder, "reflog"));
        Assert.Equal(held, GitForkStoreTests.GitIn(store.Directory, "rev-parse", GitForkStore.RefFor("a")).Trim());
    }
}
