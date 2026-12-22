using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace CtrlAltDaze.Core.Updates;

/// <summary>The updater the editor's Updates card and <c>cad update</c> drive; Velopack for real, a fake in tests.</summary>
public interface IUpdateClient
{
    /// <summary>False outside a Velopack install (a Debug build or a published folder): nothing to update.</summary>
    bool IsInstalled { get; }

    /// <summary>The version this copy is, when installed.</summary>
    string? CurrentVersion { get; }

    /// <summary>Which releases <see cref="FindAsync"/> looks at (D-108). Set it before checking.</summary>
    UpdateChannel Channel { get; set; }

    /// <summary>Whether breaking releases are held back (D-170). Set it before checking.</summary>
    MajorUpdates Major { get; set; }

    /// <summary>A downloaded update newer than this copy, if any; it applies the next time the engine starts. Never a held-back one.</summary>
    string? PendingVersion { get; }

    /// <summary>The newest breaking release the last check held back to be asked about; null when there is none, or on another choice than Ask.</summary>
    string? MajorOffer { get; }

    /// <summary>The newest release if it's newer than this copy, else null. Remembers it for <see cref="DownloadAsync"/>.</summary>
    Task<string?> FindAsync(CancellationToken cancellationToken);

    /// <summary>The user said yes: the newest breaking release, whatever <see cref="Major"/> says, else null. Remembers it for <see cref="DownloadAsync"/>.</summary>
    Task<string?> FindMajorAsync(CancellationToken cancellationToken);

    /// <summary>Downloads what <see cref="FindAsync"/> or <see cref="FindMajorAsync"/> found; <paramref name="progress"/> gets 0 to 100.</summary>
    Task DownloadAsync(Action<int>? progress, CancellationToken cancellationToken);

    /// <summary>Starts the updater, which waits for this process to exit, applies the update and starts the engine.</summary>
    void ApplyAfterExit();
}

/// <summary>
/// Velopack against this repo's GitHub Releases (D-015, OSD D-029/D-030), no token: stable releases, or also release
/// candidates on <see cref="UpdateChannel.ReleaseCandidates"/> (D-108). The engine,
/// the editor and <c>cad</c> all sit in the install's <c>current</c> folder, so each finds the same install.
/// </summary>
public sealed class VelopackUpdateClient : IUpdateClient
{
    public const string RepoUrl = "https://github.com/dazewell/ctrl-alt-daze";

    /// <summary>A local feed folder (vpk pack output) in place of GitHub, for testing updates (build skill).</summary>
    public const string SourceOverrideVariable = "CTRLALTDAZE_UPDATE_SOURCE";

    /// <summary>The page that says what a release changes.</summary>
    public static string ReleasePage(string version) => $"{RepoUrl}/releases/tag/v{version}";

    private readonly Func<UpdateChannel, MajorGate, UpdateManager> _factory;
    private MajorGate _gate;
    private UpdateManager _manager;
    private UpdateChannel _channel;
    private UpdateInfo? _found;
    private VelopackAsset? _downloaded;

    public VelopackUpdateClient(UpdateChannel channel = UpdateChannel.Stable, MajorUpdates major = MajorUpdates.Ask) : this(channel, CreateManager, major)
    {
    }

    internal VelopackUpdateClient(UpdateChannel channel, Func<UpdateChannel, MajorGate, UpdateManager> factory, MajorUpdates major = MajorUpdates.Ask)
    {
        _factory = factory;
        _channel = channel;
        Major = major;
        (_manager, _gate) = Build(channel);
    }

    private (UpdateManager, MajorGate) Build(UpdateChannel channel)
    {
        var gate = new MajorGate();
        var manager = _factory(channel, gate);
        gate.CurrentMajor = manager.IsInstalled ? manager.CurrentVersion?.Major : null;
        return (manager, gate);
    }

    public MajorUpdates Major { get; set; }

    public string? MajorOffer => Major == MajorUpdates.Ask ? _gate.Newest?.ToString() : null;

    public UpdateChannel Channel
    {
        get => _channel;
        set
        {
            if (value == _channel)
                return;
            (_manager, _gate) = Build(value);
            _channel = value;
            _found = null;
            _foundBy = null;
            _downloaded = null;
        }
    }

    public bool IsInstalled => _manager.IsInstalled;

    public string? CurrentVersion => _manager.IsInstalled ? _manager.CurrentVersion?.ToString() : null;

    public string? PendingVersion => Pending?.Version.ToString();

    // A breaking release can be on disk without a yes: downloaded under "Install automatically" before the choice changed,
    // or its install failed. It then waits for the user, not for the next start.
    private VelopackAsset? Pending =>
        _manager.UpdatePendingRestart is { } waiting && (Major == MajorUpdates.Install || !_gate.IsMajor(waiting.Version)) ? waiting : null;

    // The manager that found the update downloads it: a channel switch mid-check must not mix an RC found by the old
    // manager with the new one (and a result that arrives after the switch is dropped).
    private UpdateManager? _foundBy;

    public async Task<string?> FindAsync(CancellationToken cancellationToken)
    {
        var manager = _manager;
        _gate.Open = Major == MajorUpdates.Install;
        _downloaded = null;
        var found = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(manager, _manager))
            return null;
        // The choice changed while the feed loaded: a breaking release let through under the old one doesn't count.
        if (found is not null && Major != MajorUpdates.Install && _gate.IsMajor(found.TargetFullRelease.Version))
            found = null;
        var version = found?.TargetFullRelease.Version.ToString();
        // Already downloaded and waiting for a restart: nothing new unless strictly newer (the daily check mustn't fetch it
        // again, and a feed that regressed or a channel switch must not replace the waiting update with an older one).
        if (found is not null && Pending is { } waiting && found.TargetFullRelease.Version <= waiting.Version)
            found = null;
        _found = found;
        _foundBy = found is null ? null : manager;
        return _found is null ? null : version;
    }

    public async Task<string?> FindMajorAsync(CancellationToken cancellationToken)
    {
        var (manager, gate) = (_manager, _gate);
        gate.Open = true;
        var found = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(manager, _manager))
            return null;
        // One already downloaded is found again: DownloadUpdatesAsync then has nothing to do.
        _found = found is not null && gate.IsMajor(found.TargetFullRelease.Version) ? found : null;
        _foundBy = _found is null ? null : manager;
        return _found?.TargetFullRelease.Version.ToString();
    }

    public async Task DownloadAsync(Action<int>? progress, CancellationToken cancellationToken)
    {
        if (_found is not { } found || _foundBy is not { } manager)
            throw new InvalidOperationException("Nothing found to download.");
        await manager.DownloadUpdatesAsync(found, progress, cancellationToken).ConfigureAwait(false);
        if (ReferenceEquals(manager, _manager))
            _downloaded = found.TargetFullRelease;
    }

    /// <summary>At engine start: looks again and downloads a release newer than the downloaded one; any failure keeps it.</summary>
    public async Task<string?> RefreshBeforeApplyAsync(CancellationToken cancellationToken)
    {
        try
        {
            // FindAsync skips the version already waiting, so a result means something newer than the download.
            if (await FindAsync(cancellationToken).ConfigureAwait(false) is not null)
                await DownloadAsync(null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Offline, rate limit, timeout: the version already downloaded still installs.
        }
        return PendingVersion;
    }

    // Started from the editor, which doesn't know the engine's args: the updater starts the engine on the default config.
    // Always a named release: Velopack's "newest on disk" could be a breaking one nobody agreed to.
    public void ApplyAfterExit() =>
        _manager.WaitExitThenApplyUpdates(ToApply ?? throw new InvalidOperationException("Nothing downloaded to install."),
            silent: true, restart: true, restartArgs: []);

    /// <summary>What <see cref="ApplyAfterExit"/> installs: this client's own download, else the one already waiting.</summary>
    internal VelopackAsset? ToApply => _downloaded ?? Pending;

    /// <summary>
    /// At engine start: hands a downloaded update to the updater and returns true, and the caller exits; the updater
    /// applies it and starts the engine again. Skipped right after such a restart, so a failed apply can't loop.
    /// </summary>
    /// <param name="args">This start's arguments (a config path), handed to the restarted engine.</param>
    /// <param name="channelFile">The channel file next to a custom config (as the editor uses); null = the per-user default.</param>
    public static bool ApplyPendingAtStart(bool restartedByUpdater, string[] args, string? channelFile = null)
    {
        if (restartedByUpdater)
            return false;
        var manager = CreateManager(UpdateChannel.Stable, new MajorGate());
        if (!manager.IsInstalled || manager.UpdatePendingRestart is null)
            return false;
        var store = new UpdateChannelStore(channelFile ?? UpdateChannelStore.DefaultPath);
        var client = new VelopackUpdateClient(store.Load(), store.LoadMajor());
        // Only a breaking release waits, and the user hasn't agreed to it (D-170): start as usual.
        if (client.Pending is not { } waiting)
            return false;
        // A newer release may be out since the download (D-109): look once more, briefly, and fetch it. Any failure
        // (offline, slow) keeps the downloaded one.
        using (var limit = new CancellationTokenSource(RefreshAtStartLimit))
        {
            try { client.RefreshBeforeApplyAsync(limit.Token).GetAwaiter().GetResult(); }
            catch (Exception e) when (e is not OutOfMemoryException) { }
        }
        var target = client.Pending ?? waiting;
        client._manager.WaitExitThenApplyUpdates(target, silent: true, restart: true, restartArgs: args);
        return true;
    }

    private static readonly TimeSpan RefreshAtStartLimit = TimeSpan.FromSeconds(30);

    /// <summary>True when version <paramref name="candidate"/> is strictly newer than <paramref name="than"/> (semver, so an RC is older than its release).</summary>
    public static bool IsNewer(string candidate, string than) =>
        SemanticVersion.TryParse(candidate, out var a) && SemanticVersion.TryParse(than, out var b) && a > b;

    /// <summary>True when this process runs from a Velopack install.</summary>
    public static bool IsInstalledCopy() => CreateManager(UpdateChannel.Stable, new MajorGate()).IsInstalled;

    /// <summary>Velopack sets it when its updater starts the app; read it before <c>VelopackApp.Run()</c>, which clears it.</summary>
    public static bool RestartedByUpdater() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VELOPACK_RESTART"));

    /// <summary>
    /// The Velopack channel we pack with (pack.ps1 <c>--channel</c>, release.yml): our feed is <c>releases.x64.json</c>.
    /// Not Velopack's default "win": the old app (D-152) reads <c>releases.win.json</c> through GitHub's redirect and
    /// would take a newer package of any id, installing this app into its own folder (D-154).
    /// </summary>
    public const string PackChannel = "x64";

    private static UpdateManager CreateManager(UpdateChannel channel, MajorGate gate)
    {
        // UpdateManager needs the locator VelopackApp.Run() sets; the engine ran it for its hooks, the editor and cad
        // haven't. Not the main exe, so no hook ever reaches them; no auto-apply (only the engine applies, D-043).
        if (!VelopackLocator.IsCurrentSet)
            VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        IUpdateSource source = Environment.GetEnvironmentVariable(SourceOverrideVariable) is { Length: > 0 } feed
            ? new SimpleFileSource(new DirectoryInfo(feed))
            : new GithubSource(RepoUrl, accessToken: null, prerelease: channel.IncludesPreReleases());
        return new UpdateManager(gate.Wrap(source), new UpdateOptions { ExplicitChannel = PackChannel });
    }
}
