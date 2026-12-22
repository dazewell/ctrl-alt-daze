using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core;
using CtrlAltDaze.Core.Updates;

namespace CtrlAltDaze.Editor.ViewModels;

/// <summary>
/// About › Updates (D-043): what the installed copy knows, "Check for updates" (finds and downloads a newer release)
/// and "Restart now" once one is downloaded. The engine checks daily on its own; this card is for doing it now.
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    private readonly IUpdateClient? _client;
    private readonly Action<Action> _post;
    private bool _checking;

    private readonly UpdateChannelStore? _store;
    private readonly Func<Task<bool>>? _backUp;

    /// <param name="client">Null outside an install (Debug, a published folder).</param>
    /// <param name="store">The per-user channel file (D-108); null keeps the choice in memory only (tests).</param>
    /// <param name="backUp">Saves a copy of the flows before a major update (D-170); false = it failed, and nothing is installed.</param>
    public UpdatesViewModel(IUpdateClient? client, Action<Action> post, UpdateChannelStore? store = null, Func<Task<bool>>? backUp = null)
    {
        _client = client is { IsInstalled: true } ? client : null;
        _post = post;
        _store = store;
        _backUp = backUp;
        if (store is not null)
            (_channelIndex, _majorIndex) = ((int)store.Load(), (int)store.LoadMajor());
        if (_client is not null)
        {
            _client.Channel = (UpdateChannel)_channelIndex;
            _client.Major = (MajorUpdates)_majorIndex;
        }
        _offered = _client?.PendingVersion;
        Show(_offered is { } pending ? Ready(pending) : Idle());
    }

    public string ChannelNote { get; } = "Release candidates come first and may have rough edges. Going back to Stable keeps the version you have until a newer stable one is out.";

    private int _channelIndex;

    /// <summary>0 = Stable, 1 = Release candidates (<see cref="UpdateChannel"/>'s order). Saved at once; the next check uses it.</summary>
    public int ChannelIndex
    {
        get => _channelIndex;
        set
        {
            if (value is < 0 or > 1 || value == _channelIndex || RefusedWhileBusy())
                return;
            var channel = (UpdateChannel)value;
            try
            {
                _store?.Save(channel);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The old choice stays; the combo box is put back by the property change below.
                OnPropertyChanged();
                Show(($"Couldn't save the update channel: {e.Message}", _client is not null, false));
                return;
            }
            _channelIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ChannelLabel));
            if (_client is null)
                return;
            _client.Channel = channel;
            MajorVersion = null; // the next check says what this channel has
            // A download already waiting still installs; otherwise the old "up to date" no longer answers for the new channel.
            if (!CanRestart && !_checking)
                Show(Idle());
        }
    }

    public string MajorNote { get; } = "A major update, like version 2 after version 1, can change how flows work, so yours may need setting up again.";

    private int _majorIndex;

    /// <summary>0 = Ask me first, 1 = Install automatically, 2 = Don't offer them (<see cref="MajorUpdates"/>'s order, D-170). Saved at once.</summary>
    public int MajorIndex
    {
        get => _majorIndex;
        set
        {
            if (value is < 0 or > 2 || value == _majorIndex || RefusedWhileBusy())
                return;
            var major = (MajorUpdates)value;
            try
            {
                _store?.SaveMajor(major);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                OnPropertyChanged();
                Show(($"Couldn't save the choice for major updates: {e.Message}", _client is not null, false));
                return;
            }
            _majorIndex = value;
            OnPropertyChanged();
            if (_client is null)
                return;
            _client.Major = major;
            MajorVersion = _client.MajorOffer;
            // What was found or downloaded under the old choice may be a major update: only what still installs stays offered.
            _offered = _client.PendingVersion;
            Show(_offered is { } pending ? Ready(pending) : Idle());
        }
    }

    /// <summary>False while a check or an install runs: it must end under the choices it started with.</summary>
    [ObservableProperty]
    public partial bool CanChoose { get; private set; } = true;

    private bool RefusedWhileBusy([System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (!_checking)
            return false;
        OnPropertyChanged(property); // puts the drop-down back
        return true;
    }

    /// <summary><c>cad update</c> may have changed the choices since this window opened; what was agreed to there counts here too.</summary>
    private void ReloadChoices()
    {
        if (_store is null || _client is null)
            return;
        var (channel, major) = (_store.Load(), _store.LoadMajor());
        (_client.Channel, _client.Major) = (channel, major);
        (_channelIndex, _majorIndex) = ((int)channel, (int)major);
        OnPropertyChanged(nameof(ChannelIndex));
        OnPropertyChanged(nameof(ChannelLabel));
        OnPropertyChanged(nameof(MajorIndex));
    }

    /// <summary>The major update waiting for a yes, or null (D-170). It has its own card and button; Install never takes it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMajorOffer), nameof(MajorTitle), nameof(MajorPage))]
    public partial string? MajorVersion { get; private set; }

    public bool HasMajorOffer => MajorVersion is not null;

    public string MajorTitle => $"Version {MajorVersion} is out";

    /// <summary>What the release says it changes.</summary>
    public Uri MajorPage => new(MajorVersion is { } version ? VelopackUpdateClient.ReleasePage(version) : VelopackUpdateClient.RepoUrl);

    /// <summary>The channel's name in the card's status line.</summary>
    public string ChannelLabel => ((UpdateChannel)_channelIndex).Label();

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanCheck { get; private set; }

    /// <summary>True when Install is offered: a release was found, or one is already downloaded.</summary>
    [ObservableProperty]
    public partial bool CanRestart { get; private set; }

    // The version the card last showed as installable; Install compares what it finds at click time against it.
    private string? _offered;

    /// <summary>Looks only: names the newest release, downloads nothing. Safe to press any time.</summary>
    public async Task CheckAsync()
    {
        if (_client is null || _checking)
            return;
        Begin("Checking for updates…");
        try
        {
            var found = await _client.FindAsync(CancellationToken.None).ConfigureAwait(false);
            PostOffer(_client.MajorOffer);
            Post(StateFor(found));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Network, GitHub's rate limit: the engine's daily check tries again too.
            Post(_client.PendingVersion is { } pending ? Ready(pending) : ($"Couldn't check: {e.Message}", true, false));
        }
        finally
        {
            End();
        }
    }

    private (string, bool, bool) StateFor(string? found)
    {
        if (found is not null)
        {
            _offered = found;
            return ($"Version {found} is available. Install downloads it and restarts {AppInfo.ProductName}.", true, true);
        }
        if (_client?.PendingVersion is { } pending)
        {
            _offered = pending;
            return Ready(pending);
        }
        _offered = null;
        // With a major update on its own card right below, a bare "Up to date" would contradict it.
        return (_client is { MajorOffer: not null, CurrentVersion: { } current }
            ? $"Up to date for version {current.Split('.')[0]} ({current})."
            : $"Up to date ({_client?.CurrentVersion}).", true, false);
    }

    /// <summary>
    /// Install: looks for the newest release right now, downloads it (progress in Status) and hands it to the updater, which
    /// waits for the editor to exit, closes the engine, applies and starts it again. True when it did: the caller closes the
    /// editor. If a newer release than the one shown has appeared, it stops first and says so, so the click that follows
    /// installs the newer one knowingly. False (reason in Status) otherwise.
    /// </summary>
    public async Task<bool> RestartAsync()
    {
        if (_client is null || !CanRestart || _checking)
            return false;
        var shown = _offered;
        Begin("Looking for the newest version…");
        try
        {
            string? found = null;
            try
            {
                found = await _client.FindAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Offline: a download that already finished still installs; otherwise say why and stay put.
                if (_client.PendingVersion is null)
                {
                    Post(($"Couldn't check: {e.Message}", true, shown is not null));
                    return false;
                }
            }
            if (found is not null && shown is not null && VelopackUpdateClient.IsNewer(found, shown))
            {
                _offered = found;
                Post(($"Version {found} is out, newer than version {shown}. Install now installs version {found}, not {shown}.", true, true));
                return false;
            }
            if (found is null && _client.PendingVersion is null)
            {
                // The offered release is gone (pulled, or the channel changed): nothing to install.
                Post(StateFor(null));
                return false;
            }
            if (found is not null)
            {
                Post(($"Downloading version {found}…", false, false));
                await _client.DownloadAsync(percent => Post(($"Downloading version {found}… {percent} %", false, false)), CancellationToken.None).ConfigureAwait(false);
            }
            _client.ApplyAfterExit();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Download failed, or Update.exe is missing or blocked: stay open; a downloaded update still applies at the next engine start.
            Post(($"Couldn't install: {e.Message}", true, true));
            return false;
        }
        finally
        {
            End();
        }
    }

    /// <summary>
    /// The major update's own Install, after the user confirmed: finds it again, saves a copy of the flows, downloads and hands it
    /// to the updater like <see cref="RestartAsync"/>. A newer one than the one shown is named first and waits for the next click.
    /// </summary>
    /// <param name="shown">The version the user said yes to; the card may name another by now.</param>
    public async Task<bool> InstallMajorAsync(string shown)
    {
        if (_client is null || !HasMajorOffer || _checking)
            return false;
        Begin($"Looking for version {shown}…");
        try
        {
            var found = await _client.FindMajorAsync(CancellationToken.None).ConfigureAwait(false);
            if (found != shown)
            {
                PostOffer(found);
                Post((found is null ? $"Version {shown} is no longer available."
                    : $"Version {found} is out now, not {shown}. Install now installs version {found}.", true, _offered is not null));
                return false;
            }
            if (_backUp is not null && !await _backUp().ConfigureAwait(false))
            {
                Post(($"Couldn't save a backup of your flows, so version {found} wasn't installed. To install without one, turn automatic backups off in Settings.",
                    true, _offered is not null));
                return false;
            }
            Post(($"Downloading version {found}…", false, false));
            await _client.DownloadAsync(percent => Post(($"Downloading version {found}… {percent} %", false, false)), CancellationToken.None).ConfigureAwait(false);
            _client.ApplyAfterExit();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Post(($"Couldn't install version {shown}: {e.Message}", true, _offered is not null));
            return false;
        }
        finally
        {
            End();
        }
    }

    private void Begin(string status)
    {
        _checking = true;
        CanChoose = false;
        ReloadChoices();
        Show((status, false, false));
    }

    private void End()
    {
        _checking = false;
        _post(() => CanChoose = !_checking);
    }

    private void PostOffer(string? version) => _post(() => MajorVersion = version);

    private (string, bool, bool) Idle() => _client is null
        ? ("This copy isn't installed, so it doesn't update.", false, false)
        : ($"Version {_client.CurrentVersion}, {ChannelLabel}. {AppInfo.ProductName} checks once a day.", true, false);

    private static (string, bool, bool) Ready(string version) =>
        ($"Version {version} is downloaded. Install restarts {AppInfo.ProductName} into it; it also installs by itself the next time {AppInfo.ProductName} starts.", true, true);

    private void Post((string Status, bool CanCheck, bool CanRestart) state) => _post(() => Show(state));

    private void Show((string Status, bool CanCheck, bool CanRestart) state)
    {
        Status = state.Status;
        CanCheck = state.CanCheck;
        CanRestart = state.CanRestart;
    }
}
