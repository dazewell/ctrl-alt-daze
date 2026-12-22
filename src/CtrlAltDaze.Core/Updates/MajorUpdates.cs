using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace CtrlAltDaze.Core.Updates;

/// <summary>What happens when a breaking release (a higher first number, D-170) is out. In the drop-down's order.</summary>
public enum MajorUpdates
{
    /// <summary>Offered, never installed without a yes.</summary>
    Ask,

    /// <summary>Like any other update.</summary>
    Install,

    /// <summary>Not offered: this PC stays on its major version and still gets that version's updates.</summary>
    Skip,
}

public static class MajorUpdatesWords
{
    /// <summary>What the editor and <c>cad</c> call it, in plain words.</summary>
    public static string Label(this MajorUpdates choice) => choice switch
    {
        MajorUpdates.Install => "Install automatically",
        MajorUpdates.Skip => "Don't offer them",
        _ => "Ask me first",
    };

    /// <summary>The word <c>cad update --major</c> and the settings file use.</summary>
    public static string Word(this MajorUpdates choice) => choice switch
    {
        MajorUpdates.Install => "auto",
        MajorUpdates.Skip => "off",
        _ => "ask",
    };

    /// <summary>Case-insensitive <c>ask</c>, <c>auto</c> or <c>off</c>; anything else is null.</summary>
    public static MajorUpdates? FromWord(string? word) => word?.Trim().ToLowerInvariant() switch
    {
        "ask" => MajorUpdates.Ask,
        "auto" => MajorUpdates.Install,
        "off" => MajorUpdates.Skip,
        _ => null,
    };
}

/// <summary>
/// Hides breaking releases from Velopack until they are allowed (D-170). Velopack only ever takes the newest release of a
/// feed, so the feed itself is cut to the installed major version: the newest 1.x is still found while 2.x is out. The
/// first number is the mark, so a later 2.1 is held as well, even when 2.0 has left the feed.
/// </summary>
internal sealed class MajorGate
{
    /// <summary>The installed major version; null (not installed) hides nothing.</summary>
    public int? CurrentMajor { get; set; }

    /// <summary>True lets breaking releases through.</summary>
    public bool Open { get; set; }

    /// <summary>The newest breaking release the last check saw, let through or not.</summary>
    public SemanticVersion? Newest { get; private set; }

    public bool IsMajor(SemanticVersion version) => version.Major > CurrentMajor;

    public IUpdateSource Wrap(IUpdateSource inner) => new Source(this, inner);

    private VelopackAssetFeed Filter(VelopackAssetFeed feed)
    {
        Newest = feed.Assets.Where(a => a.Type == VelopackAssetType.Full && IsMajor(a.Version)).Select(a => a.Version).Max();
        // The same asset objects: GitHub's source downloads only what it listed itself.
        return Open ? feed : new VelopackAssetFeed { Assets = [.. feed.Assets.Where(a => !IsMajor(a.Version))] };
    }

    private sealed class Source(MajorGate gate, IUpdateSource inner) : IUpdateSource
    {
        public async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalFullRelease = null) =>
            gate.Filter(await inner.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalFullRelease).ConfigureAwait(false));

        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) =>
            inner.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken);
    }
}
