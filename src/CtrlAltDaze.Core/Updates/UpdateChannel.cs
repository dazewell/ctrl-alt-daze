using CtrlAltDaze.Core.Backup;

namespace CtrlAltDaze.Core.Updates;

/// <summary>Which releases this PC follows (D-108): only stable ones, or release candidates first.</summary>
public enum UpdateChannel { Stable, ReleaseCandidates }

public static class UpdateChannels
{
    /// <summary>What the editor and <c>cad</c> call it, in plain words.</summary>
    public static string Label(this UpdateChannel channel) => channel == UpdateChannel.ReleaseCandidates ? "Release candidates" : "Stable";

    /// <summary>The word <c>cad update --channel</c> and the settings file use.</summary>
    public static string Word(this UpdateChannel channel) => channel == UpdateChannel.ReleaseCandidates ? "rc" : "stable";

    /// <summary>Case-insensitive <c>stable</c> or <c>rc</c>; anything else is null.</summary>
    public static UpdateChannel? FromWord(string? word) => word?.Trim().ToLowerInvariant() switch
    {
        "stable" => UpdateChannel.Stable,
        "rc" => UpdateChannel.ReleaseCandidates,
        _ => null,
    };

    /// <summary>The GitHub source lists a pre-release (a tag like v0.52.0-rc.1) only when asked; a stable release of the same or a higher number still wins by version order.</summary>
    public static bool IncludesPreReleases(this UpdateChannel channel) => channel == UpdateChannel.ReleaseCandidates;
}

/// <summary>
/// The per-user update choices: <c>channel=stable</c> (D-108) and <c>major=ask</c> (D-170), a line each, in
/// <c>%LOCALAPPDATA%\CtrlAltDaze\update-channel.txt</c>. Not in
/// config.yaml, so a restore, a hot reload or a copied config never changes what this PC follows. Anything unreadable is Stable and Ask.
/// </summary>
public sealed class UpdateChannelStore(string filePath, IBackupFiles? files = null)
{
    private readonly IBackupFiles _files = files ?? new PhysicalBackupFiles();

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.FolderName, "update-channel.txt");

    public string FilePath { get; } = filePath;

    public static UpdateChannel Parse(string? text) => Find(text, "channel", UpdateChannels.FromWord) ?? UpdateChannel.Stable;

    public static MajorUpdates ParseMajor(string? text) => Find(text, "major", MajorUpdatesWords.FromWord) ?? MajorUpdates.Ask;

    private static T? Find<T>(string? text, string key, Func<string?, T?> fromWord) where T : struct
    {
        foreach (var line in (text ?? "").Split('\n'))
        {
            var i = line.IndexOf('=', StringComparison.Ordinal);
            if (i > 0 && line[..i].Trim().Equals(key, StringComparison.OrdinalIgnoreCase) && fromWord(line[(i + 1)..]) is { } value)
                return value;
        }
        return null;
    }

    public static string ToText(UpdateChannel channel, MajorUpdates major) => $"channel={channel.Word()}\nmajor={major.Word()}\n";

    public UpdateChannel Load()
    {
        try { return Parse(ReadText()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return UpdateChannel.Stable; }
    }

    public MajorUpdates LoadMajor()
    {
        try { return ParseMajor(ReadText()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return MajorUpdates.Ask; }
    }

    /// <summary>Whether a major update found earlier still is one to ask about: the choice is Ask, and Stable doesn't get a release candidate.</summary>
    public bool StillOffers(string version) =>
        LoadMajor() == MajorUpdates.Ask && (Load().IncludesPreReleases() || !version.Contains('-', StringComparison.Ordinal));

    private string? ReadText() => _files.TryReadAll(FilePath) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;

    /// <exception cref="IOException">Or <see cref="UnauthorizedAccessException"/>: the old choice stays.</exception>
    public void Save(UpdateChannel channel) => Write(channel, ParseMajor(ReadText()));

    /// <exception cref="IOException">Or <see cref="UnauthorizedAccessException"/>: the old choice stays.</exception>
    public void SaveMajor(MajorUpdates major) => Write(Parse(ReadText()), major);

    private void Write(UpdateChannel channel, MajorUpdates major) =>
        _files.ReplaceAtomic(FilePath, System.Text.Encoding.UTF8.GetBytes(ToText(channel, major)));
}
