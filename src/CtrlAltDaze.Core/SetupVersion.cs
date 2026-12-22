using System.Globalization;

namespace CtrlAltDaze.Core;

/// <summary>
/// Keeps the user's config from before a breaking version (D-183): on the first start of a new major version, config.yaml is copied
/// byte for byte to <c>backups\before-v2.yaml</c>. The config itself is never touched: what still loads keeps running. The engine,
/// editor and CLI call <see cref="KeepEarlier()"/> right after <see cref="OldSetup.CopyFolders()"/>.
/// </summary>
public static class SetupVersion
{
    /// <summary>The major version whose configs this build writes: raise it with a breaking release (D-170).</summary>
    public const int Current = 2;

    /// <summary>In %LOCALAPPDATA%: the major version that last started here. No file = version 1, which didn't write one.</summary>
    internal const string MarkerFile = "setup-version.txt";

    private const string Prefix = "before-v", Suffix = ".yaml";

    /// <summary>A line for the log, or null when there was nothing to keep.</summary>
    public static string? KeepEarlier() =>
        KeepEarlier(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// The marker is written last, so a copy that failed is tried again on the next start. A copy that is already there
    /// stays: the first one is the earliest. Never throws (fail-soft).
    /// </summary>
    internal static string? KeepEarlier(string roaming, string local)
    {
        try
        {
            var marker = Path.Combine(local, AppInfo.FolderName, MarkerFile);
            if (Read(marker) >= Current)
                return null;
            var config = Path.Combine(roaming, AppInfo.FolderName, "config.yaml");
            var copy = Path.Combine(roaming, AppInfo.FolderName, "backups", FileNameFor(Current));
            var kept = File.Exists(config) && !File.Exists(copy) && Copy(config, copy);
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, Current.ToString(CultureInfo.InvariantCulture));
            return kept ? $"setup: first start of version {Current}, the config from before is kept in {copy}" : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return $"setup: couldn't keep a copy of the config from before version {Current}, trying again on the next start: {e.Message}";
        }
    }

    public static string FileNameFor(int version) => Prefix + version.ToString(CultureInfo.InvariantCulture) + Suffix;

    /// <summary>2 for <c>before-v2.yaml</c>; null for any other file.</summary>
    public static int? VersionOf(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return fileName.Length > Prefix.Length + Suffix.Length && fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(fileName.AsSpan(Prefix.Length, fileName.Length - Prefix.Length - Suffix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            ? version : null;
    }

    private static int Read(string marker) =>
        File.Exists(marker) && int.TryParse(File.ReadAllText(marker).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : 1;

    // Through a temporary file, so half a copy never looks like a whole one. The engine and the editor may start together:
    // each has its own temporary file, and the second to finish leaves the first one's copy.
    private static bool Copy(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        var partial = $"{to}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(from, partial);
            File.Move(partial, to, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(to))
        {
            return false;
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
