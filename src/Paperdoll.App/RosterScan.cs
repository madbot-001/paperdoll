using Paperdoll.Core;
using Paperdoll.Core.Profiles;

namespace Paperdoll.App;

/// <summary>One .yml file in the roster folder: a character read from it, or why it could not be.</summary>
/// <param name="Name">The character's name, blank when the file gives none.</param>
/// <param name="Species">The species id as written.</param>
/// <param name="Text">The file's text, kept until the roster has fitted the character to the fork.</param>
/// <param name="Error">Why the file is not a character; null for one.</param>
public sealed record RosterEntry(string Path, DateTime Modified, string? Name, string? Species, bool OldModel, string? Text, string? Error)
{
    public string FileName => System.IO.Path.GetFileName(Path);

    public bool IsCharacter => Error == null;
}

/// <summary>What a scan found: the files that could be listed, and how many were left out.</summary>
/// <param name="Oversized">Files over the size a character may be, left unread.</param>
/// <param name="Beyond">Files past <see cref="RosterScan.MaxFiles"/>, left out.</param>
/// <param name="Error">Why the folder could not be listed; null when it could.</param>
public sealed record RosterScanResult(IReadOnlyList<RosterEntry> Entries, int Oversized, int Beyond, string? Error);

/// <summary>
/// Reads a folder of character files for the roster, and copies one. Only the folder the user
/// chose is read, and only its top-level .yml files; nothing is sent anywhere.
/// </summary>
public static class RosterScan
{
    /// <summary>The most files listed; a folder of more is cut here, and says so.</summary>
    public const int MaxFiles = 2000;

    // Paperdoll's own working copies, which are not characters to keep in a roster.
    private static readonly string[] OwnCopies = ["autosave.yml", "autosave.prev.yml", "autosave.unreadable.yml"];

    /// <summary>Whether the file is a candidate: a .yml that is not hidden and not one of Paperdoll's own copies.</summary>
    public static bool IsCandidate(string fileName) =>
        fileName.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
        && !fileName.StartsWith('.')
        && !OwnCopies.Contains(fileName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists and reads the folder's character files, never throwing for a file that cannot be read.</summary>
    public static async Task<RosterScanResult> ScanAsync(string folder, CancellationToken ct = default)
    {
        List<FileInfo> files;
        try
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Directory };
            files = new DirectoryInfo(folder).EnumerateFiles("*", options).Where(f => IsCandidate(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new RosterScanResult([], 0, 0, e.Message);
        }

        var entries = new List<RosterEntry>();
        var oversized = 0;
        foreach (var info in files)
        {
            ct.ThrowIfCancellationRequested();
            if (entries.Count >= MaxFiles)
                break;
            // Refused by its size alone, so a huge file is never read.
            if (info.Length > CharacterFile.MaxLength)
            {
                oversized++;
                continue;
            }
            entries.Add(await ReadAsync(info, ct));
        }
        return new RosterScanResult(entries, oversized, Math.Max(0, files.Count - entries.Count - oversized), null);
    }

    private static async Task<RosterEntry> ReadAsync(FileInfo info, CancellationToken ct)
    {
        var modified = info.LastWriteTime;
        try
        {
            var text = await CharacterFile.ReadTextAsync(info.FullName, ct);
            var file = CharacterFile.Parse(text);
            return new RosterEntry(info.FullName, modified, file.Name?.Trim(), file.Species, file.IsOldModel, text, null);
        }
        // Whatever is wrong with this one file, the rest are still listed.
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new RosterEntry(info.FullName, modified, null, null, false, null, e.Message);
        }
    }

    /// <summary>The first free name for a copy beside the file: "Name (copy).yml", then "Name (copy 2).yml", and so on.</summary>
    public static string CopyPath(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var stem = Path.GetFileNameWithoutExtension(path);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(folder, $"{stem} (copy{(n == 1 ? "" : " " + n)}).yml");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    /// <summary>
    /// Copies a character file beside itself under a new name and returns the copy's path. The
    /// original is only read, and never written over; an existing file is never replaced.
    /// </summary>
    public static string Duplicate(string path)
    {
        var data = ReadBytes(path);
        while (true)
        {
            var copy = CopyPath(path);
            try
            {
                // The name is taken first, so another program cannot slip a file in under it.
                new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None).Dispose();
            }
            catch (IOException) when (File.Exists(copy))
            {
                continue;
            }
            try
            {
                SafeFile.WriteAllBytes(copy, data);
            }
            catch
            {
                try
                {
                    File.Delete(copy);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
                throw;
            }
            return copy;
        }
    }

    // The file's bytes, read no further than a character file may run.
    private static byte[] ReadBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[CharacterFile.MaxLength + 1];
        var read = 0;
        int got;
        while (read < buffer.Length && (got = stream.Read(buffer, read, buffer.Length - read)) > 0)
            read += got;
        if (read > CharacterFile.MaxLength)
            throw new FormatException($"Not a character export: it is over {CharacterFile.MaxLength / 1_000_000} MB.");
        return buffer[..read];
    }
}
