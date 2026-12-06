using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Store;

namespace Paperdoll.Core.Servers;

/// <summary>Why a server's build cannot be matched.</summary>
public enum ServerMatchProblem
{
    None,

    /// <summary>The server runs a fork Paperdoll does not know, or names none.</summary>
    UnknownFork,

    /// <summary>The fork is one Paperdoll cannot edit yet.</summary>
    NotEditable,

    /// <summary>The fork is read from a game folder as it is on disk, which cannot be moved to another version.</summary>
    GameFolder,

    /// <summary>The server's version is not a git commit, which is all Paperdoll can fetch.</summary>
    NotACommit,

    /// <summary>The fork is a copy of a launcher build that is not the server's version, and a copy cannot be moved.</summary>
    LauncherBuild,
}

/// <summary>How the copy of the fork that is held compares with the server's build.</summary>
public enum LocalCopy
{
    /// <summary>No copy is held (or a launcher copy that cannot be read).</summary>
    None,

    /// <summary>The copy is at the server's commit.</summary>
    SameBuild,

    /// <summary>The copy is at another version.</summary>
    OtherBuild,
}

/// <summary>What matching a server would do, worked out before anything is fetched.</summary>
/// <param name="Fork">The fork the server runs, when Paperdoll knows it.</param>
/// <param name="Reason">Why it cannot be matched, in words to show, or null when it can.</param>
/// <param name="LocalVersion">The version the store gives the fork now, or null when it holds none.</param>
/// <param name="LocalCommit">The commit that version is of, or null when it names none.</param>
public sealed record ServerMatchCheck(ForkInfo? Fork, ServerMatchProblem Problem, string? Reason, LocalCopy Copy, string? LocalVersion, string? LocalCommit)
{
    public bool CanMatch => Problem == ServerMatchProblem.None;
}

/// <summary>
/// The rules for matching a server, in one place: <see cref="Editing.EditorSession.SyncToServerAsync"/>
/// refuses what this refuses, and the Forks window disables Match for the same reasons.
/// </summary>
public static class ServerMatch
{
    /// <param name="sourceOf">Where a fork's files come from.</param>
    /// <param name="versions">The version the store gives each fork it holds, by fork id.</param>
    /// <param name="findFork">Which fork a server's <c>fork_id</c> names; the known forks unless given.</param>
    public static ServerMatchCheck Check(ServerBuild build, Func<string, ForkSource> sourceOf, IReadOnlyDictionary<string, string> versions,
        Func<string, ForkInfo?>? findFork = null)
    {
        if ((findFork ?? KnownForks.FindByServerForkId)(build.ForkId ?? "") is not { } fork)
            return new(null, ServerMatchProblem.UnknownFork, $"This server runs {build.ForkId ?? "a fork it does not name"}, which Paperdoll does not know.", LocalCopy.None, null, null);

        var local = versions.GetValueOrDefault(fork.Id);
        var localCommit = local == null ? null : ForkVersions.Commit(local);
        var copy = local == null ? LocalCopy.None
            : build.IsCommit && string.Equals(localCommit, build.Version, StringComparison.OrdinalIgnoreCase) ? LocalCopy.SameBuild : LocalCopy.OtherBuild;
        ServerMatchCheck Refuse(ServerMatchProblem problem, string reason) => new(fork, problem, reason, copy, local, localCommit);

        if (!new ForkStatus(fork, null).Editable)
            return Refuse(ServerMatchProblem.NotEditable, $"This server runs {fork.Name}, which Paperdoll cannot edit yet.");
        var source = sourceOf(fork.Id);
        if (source.Kind == ForkSourceKind.Folder)
            return Refuse(ServerMatchProblem.GameFolder, $"{fork.Name} is read from a game folder as it is on disk, so it cannot be moved to the server's version. To match this server, switch {fork.Name} back to Download on the Forks tab.");
        if (!build.IsCommit)
            return Refuse(ServerMatchProblem.NotACommit, $"This server gives its version as {build.Version ?? "nothing"}, not a git commit, so it cannot be matched.");
        // A launcher copy stays as it is: it matches a server on the same commit and nothing else.
        if (source.Kind == ForkSourceKind.Launcher && copy != LocalCopy.SameBuild)
        {
            var shown = local != null ? ForkVersions.Short(local) : "build";
            return Refuse(ServerMatchProblem.LauncherBuild,
                $"{fork.Name} is a copy of the SS14 launcher's {shown}, not of the server's version {build.Version![..8]}. Join that server once with the launcher, then choose Update for {fork.Name} on the Forks tab to copy its build; or switch {fork.Name} to Download.");
        }
        return new(fork, ServerMatchProblem.None, null, copy, local, localCommit);
    }
}
