using System.Text.RegularExpressions;
using PeerSharp.Core;

namespace Peerfluence.Core.Services;

/// <summary>
/// The folder a torrent gets of its own. Its name is chosen by whoever made the torrent, so it is not
/// to be trusted as a path: the engine checks a torrent's files against the folder it is given, and a
/// name that moves the folder would take those checks along with it.
/// </summary>
public static partial class TorrentFolder
{
    private const string Fallback = "torrent";

    /// <summary>A folder directly inside <paramref name="root"/>, whatever the name says.</summary>
    public static string Within(string root, string torrentName) =>
        Path.Combine(root, FolderName(torrentName));

    /// <summary>
    /// Where a torrent goes when <paramref name="root"/> is the folder it was put in: a folder of its
    /// own there if it has several files, and <paramref name="root"/> itself if it has one.
    /// </summary>
    /// <remarks>
    /// The layout a Transmission client expects, which finds a download at the folder it is in joined
    /// with its name. A single file's name is the file, so that is the file itself. Given a folder of
    /// its own as well, a single file sat at root/name/name: a client was told it was in root, and
    /// found a folder where it looked for the file.
    /// </remarks>
    public static string For(string root, TorrentFile torrentFile)
    {
        ArgumentNullException.ThrowIfNull(torrentFile);
        return torrentFile.FileCount > 1 ? Within(root, torrentFile.Name) : root;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is already the torrent's own folder, as <see cref="Within"/>
    /// would name it, rather than a folder it shares with other downloads.
    /// </summary>
    /// <remarks>
    /// The engine puts a torrent's files directly in its path. A torrent whose path is not its own
    /// folder has its files loose among whatever else is there, and is reported to Transmission
    /// clients as sitting in that path rather than in its parent.
    ///
    /// <para>
    /// Read from the name alone, so a shared folder that happens to have the torrent's name passes.
    /// That is harmless for reporting where it is - the parent joined with the name is that same
    /// folder - but not a reason to leave files where they are: moving a magnet into its own folder
    /// does not ask this.
    /// </para>
    /// </remarks>
    public static bool IsOwnFolder(string? path, string torrentName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var last = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.Equals(last, FolderName(torrentName), StringComparison.OrdinalIgnoreCase);
    }

    private static string FolderName(string torrentName)
    {
        // Both separators and every character Windows refuses, on every system: a download folder can
        // be on a shared drive, and the same torrent should land in the same place.
        char[] characters = torrentName.ToCharArray();
        for (int i = 0; i < characters.Length; i++)
        {
            if (characters[i] is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(characters[i]))
            {
                characters[i] = '_';
            }
        }

        // Windows drops trailing dots and spaces, so "name." is "name", and ".." has no name at all.
        string name = new string(characters).Trim().TrimEnd('.', ' ');
        if (name.Length == 0)
        {
            return Fallback;
        }

        return WindowsDeviceName().IsMatch(name) ? "_" + name : name;
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsDeviceName();
}
