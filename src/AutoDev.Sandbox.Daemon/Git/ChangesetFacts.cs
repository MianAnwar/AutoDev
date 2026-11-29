using System.Globalization;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Git;

/// <summary>One entry of <c>git diff --raw -z</c>.</summary>
public sealed record RawEntry(string OldMode, string NewMode, string OldBlob, string NewBlob, char Status, string Path, string? OldPath);

/// <summary>
/// Parses the per-file facts that <c>ValidateChangeset</c> re-checks on the exact artifact (spec Section 5.3: symlinks,
/// gitlinks, mode changes, binary and LFS files, sizes) from <c>git diff --raw -z</c> and <c>--numstat -z</c>.
/// </summary>
public static class ChangesetFacts
{
    /// <summary>The mode of a symlink.</summary>
    public const string SymlinkMode = "120000";

    /// <summary>The mode of a gitlink (submodule commit).</summary>
    public const string GitlinkMode = "160000";

    /// <summary>The first line of a Git LFS pointer file.</summary>
    public const string LfsPointerPrefix = "version https://git-lfs.github.com/spec/v1";

    /// <summary>Parses <c>git diff --raw -z --no-abbrev</c> output.</summary>
    public static IReadOnlyList<RawEntry> ParseRaw(string output)
    {
        string[] fields = output.Split('\0');
        var entries = new List<RawEntry>();
        int i = 0;
        while (i < fields.Length && fields[i].StartsWith(':'))
        {
            string[] header = fields[i][1..].Split(' ');
            if (header.Length < 5) throw new FormatException("Unexpected raw diff header");
            char status = header[4][0];
            bool twoPaths = status is 'R' or 'C';
            string first = fields[i + 1];
            string? second = twoPaths ? fields[i + 2] : null;
            entries.Add(new RawEntry(header[0], header[1], header[2], header[3], status, twoPaths ? second! : first, twoPaths ? first : null));
            i += twoPaths ? 3 : 2;
        }
        return entries;
    }

    /// <summary>Parses <c>git diff --numstat -z</c> output into (added, removed, binary) by new path.</summary>
    public static IReadOnlyDictionary<string, (int Added, int Removed, bool Binary)> ParseNumstat(string output)
    {
        string[] fields = output.Split('\0');
        var stats = new Dictionary<string, (int, int, bool)>(StringComparer.Ordinal);
        int i = 0;
        while (i < fields.Length && fields[i].Length > 0)
        {
            string[] parts = fields[i].Split('\t');
            if (parts.Length < 3) throw new FormatException("Unexpected numstat line");
            bool binary = parts[0] == "-";
            int added = binary ? 0 : int.Parse(parts[0], CultureInfo.InvariantCulture);
            int removed = binary ? 0 : int.Parse(parts[1], CultureInfo.InvariantCulture);
            // A rename has an empty path field followed by the old and new paths.
            if (parts[2].Length == 0)
            {
                stats[fields[i + 2]] = (added, removed, binary);
                i += 3;
            }
            else
            {
                stats[parts[2]] = (added, removed, binary);
                i += 1;
            }
        }
        return stats;
    }

    /// <summary>Builds the proto facts for one raw entry.</summary>
    /// <param name="newSize">Size of the new blob (0 when deleted).</param>
    /// <param name="newHead">The first bytes of the new blob when it is small, for LFS pointer detection.</param>
    public static ChangedFile ToChangedFile(RawEntry entry, (int Added, int Removed, bool Binary) stat, long newSize, string? newHead) => new()
    {
        Path = entry.Path,
        OldPath = entry.OldPath ?? "",
        Kind = entry.Status switch
        {
            'A' or 'C' => FileChangeKind.Added,
            'D' => FileChangeKind.Deleted,
            'R' => FileChangeKind.Renamed,
            _ => FileChangeKind.Modified,
        },
        AddedLines = stat.Added,
        RemovedLines = stat.Removed,
        OldMode = entry.OldMode,
        NewMode = entry.NewMode,
        Binary = stat.Binary,
        Symlink = entry.OldMode == SymlinkMode || entry.NewMode == SymlinkMode,
        Gitlink = entry.OldMode == GitlinkMode || entry.NewMode == GitlinkMode,
        LfsPointer = newHead is not null && newHead.StartsWith(LfsPointerPrefix, StringComparison.Ordinal),
        SizeBytes = newSize,
    };
}
