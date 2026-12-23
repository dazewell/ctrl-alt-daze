using System.Collections.Concurrent;
using System.Diagnostics;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Providers.Process;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Android;

/// <summary>What one adb.exe call printed.</summary>
public sealed record AdbResult(int ExitCode, string Output, string LastError);

/// <summary>adb.exe behind a seam, so the steps are tested without a device (D-032).</summary>
public interface IAdb
{
    Task<AdbResult> RunAsync(string adb, IReadOnlyList<string> args, CancellationToken cancellationToken);
}

/// <summary>The real adb.exe, run hidden; a missing adb fails the step in plain words.</summary>
public sealed class AdbProcess : IAdb
{
    public async Task<AdbResult> RunAsync(string adb, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(adb);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        try
        {
            var (exitCode, lastError, output) = await ProcessRunner.RunAsync(start, null, keepOutput: true, cancellationToken, outputLimit: 65536).ConfigureAwait(false);
            return new AdbResult(exitCode, output, lastError);
        }
        catch (StepFailedException e) when (e.InnerException is System.ComponentModel.Win32Exception)
        {
            throw new StepFailedException(adb == AndroidRemote.DefaultAdb
                ? "adb isn't installed or isn't on PATH. Install Android platform-tools, or set adb: in the Android device's library entry."
                : $"Couldn't start {adb}: {e.InnerException.Message}");
        }
    }
}

/// <summary>
/// One Android device over adb, ported from scd's AndroidModule: connect (with retries, since a sleeping device answers late),
/// then one chained <c>adb shell</c> call per step, so key presses don't pay a round trip each.
/// </summary>
public sealed class AndroidRemote(IAdb adb, TimeProvider time)
{
    public const string DefaultAdb = "adb";
    private const int ConnectAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    public async Task ShellAsync(AndroidDevice device, IReadOnlyList<string> commands, CancellationToken cancellationToken, string what = "the keys")
    {
        var (exe, serial) = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var result = await adb.RunAsync(exe, ["-s", serial, "shell", string.Join(" && ", commands)], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new StepFailedException($"The Android device refused {what}: {Reason(result)}");
    }

    private async Task<(string Exe, string Serial)> OpenAsync(AndroidDevice device, CancellationToken cancellationToken)
    {
        var exe = device.Adb ?? DefaultAdb;
        await ConnectAsync(exe, device.Serial, cancellationToken).ConfigureAwait(false);
        // The timeout may have fired while connect drained its output: the lock is gone, so send nothing.
        cancellationToken.ThrowIfCancellationRequested();
        return (exe, device.Serial);
    }

    /// <summary>Android's volume streams by the step's choice word (<c>AudioManager.STREAM_*</c>).</summary>
    public static int VolumeStream(string name) => name switch
    {
        "system" => 1,
        "ring" => 2,
        "media" => 3,
        "alarm" => 4,
        "notification" => 5,
        _ => throw new StepFailedException($"\"{name}\" isn't a volume (media, ring, alarm, notification or system)."),
    };

    private static readonly string[] VolumeTools = ["cmd media_session volume", "media volume"];

    /// <summary>
    /// Sets a stream to a percent of the device's own range (D-105): read "[min..max]" with <c>--get</c>, then <c>--set</c>.
    /// <c>cmd media_session</c> (Android 8+) first, the older <c>media volume</c> as the fallback; neither = a plain sentence.
    /// </summary>
    /// <returns>The percent it was at before, read from the same answer; null when the device didn't say.</returns>
    public async Task<int?> SetVolumeAsync(AndroidDevice device, int stream, int percent, CancellationToken cancellationToken)
    {
        var (exe, serial) = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var reason = "";
        foreach (var tool in VolumeTools)
        {
            var read = await adb.RunAsync(exe, ["-s", serial, "shell", $"{tool} --stream {stream} --get"], cancellationToken).ConfigureAwait(false);
            if (!Worked(read) || !TryParseRange(read.Output + "\n" + read.LastError, out var min, out var max))
            {
                reason = Reason(read);
                continue;
            }
            var level = min + (int)Math.Round(Math.Clamp(percent, 0, 100) / 100.0 * (max - min), MidpointRounding.AwayFromZero);
            var write = await adb.RunAsync(exe, ["-s", serial, "shell", $"{tool} --stream {stream} --set {level}"], cancellationToken).ConfigureAwait(false);
            if (Worked(write))
                return VolumeIn(read.Output + "\n" + read.LastError) is { } was ? Percent(was, min, max) : null;
            reason = Reason(write);
        }
        throw new StepFailedException($"This Android device can't set its volume over adb (it needs Android 8 or newer, with media control allowed): {reason}");
    }

    private static int Percent(int level, int min, int max) => (int)Math.Round(100.0 * (Math.Clamp(level, min, max) - min) / (max - min), MidpointRounding.AwayFromZero);

    /// <summary>"volume is 7 in range [0..15]" → 7.</summary>
    internal static int? VolumeIn(string text)
    {
        const string Is = "volume is ";
        var at = text.IndexOf(Is, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return null;
        var digits = string.Concat(text[(at + Is.Length)..].TakeWhile(char.IsAsciiDigit));
        return int.TryParse(digits, out var level) ? level : null;
    }

    /// <summary>The brightness now in percent (0 to 255 on the device); null when it doesn't say.</summary>
    public async Task<int?> BrightnessAsync(AndroidDevice device, CancellationToken cancellationToken)
    {
        var (exe, serial) = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var read = await adb.RunAsync(exe, ["-s", serial, "shell", "settings get system screen_brightness"], cancellationToken).ConfigureAwait(false);
        return read.ExitCode == 0 && int.TryParse(read.Output.Trim(), out var level) && level is >= 0 and <= 255 ? Percent(level, 0, 255) : null;
    }

    /// <summary>Mute or unmute the media volume: an adjustment that is the same every time, unlike the mute key (a toggle).</summary>
    public async Task MuteAsync(AndroidDevice device, bool muted, CancellationToken cancellationToken)
    {
        var (exe, serial) = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var reason = "";
        // AOSP's media_session --adj only knows raise/same/lower (it prints "Error:" and exits 0 for mute), so the audio service comes first.
        foreach (var command in (string[])[$"cmd audio {(muted ? "adj-mute" : "adj-unmute")} 3", $"cmd media_session volume --stream 3 --adj {(muted ? "mute" : "unmute")}"])
        {
            var result = await adb.RunAsync(exe, ["-s", serial, "shell", command], cancellationToken).ConfigureAwait(false);
            if (Worked(result))
                return;
            reason = Reason(result);
        }
        throw new StepFailedException($"This Android device can't {(muted ? "mute" : "unmute")} over adb (this Android version has no command for it; the Mute key is a toggle, so Send keys can do it once): {reason}");
    }

    /// <summary>Opens a web or app address in the device's default app (<c>am start -a VIEW -d</c>); <c>am</c> exits 0 on "Error".</summary>
    public async Task OpenAddressAsync(AndroidDevice device, string address, CancellationToken cancellationToken)
    {
        var url = address.Trim();
        if (!IsAddress(url))
            throw new StepFailedException($"\"{address}\" isn't an address with a scheme (like https://example.com).");
        var (exe, serial) = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var result = await adb.RunAsync(exe, ["-s", serial, "shell", $"am start -a android.intent.action.VIEW -d '{url}'"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new StepFailedException($"The Android device refused to open {url}: {Reason(result)}");
        if (HasErrorLine(result))
            throw new StepFailedException($"No app on the Android device \"{device.Key}\" opens {url}.");
    }

    /// <summary>
    /// Switches a TV to its HDMI port or tuner (D-166): <c>dumpsys tv_input</c> gives the TV's id for that hardware, then the
    /// passthrough address its Live TV app opens (<c>TvContract.buildChannelUriForPassthroughInput</c>). Already on it = done.
    /// </summary>
    public async Task SwitchInputAsync(AndroidDevice device, string input, CancellationToken cancellationToken)
    {
        var name = InputName(input) ?? throw new StepFailedException($"\"{input}\" isn't a TV input (hdmi1 to hdmi4, or tuner).");
        var (exe, serial) = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var dump = await adb.RunAsync(exe, ["-s", serial, "shell", "dumpsys tv_input"], cancellationToken).ConfigureAwait(false);
        if (dump.ExitCode != 0)
            throw new StepFailedException($"The Android device refused to list its inputs: {Reason(dump)}");
        var inputs = TvInputs(dump.Output);
        if (inputs.Count == 0)
            throw new StepFailedException($"\"{device.Key}\" lists no HDMI inputs over adb: switching inputs works on TVs with Android TV or Google TV.");
        if (!inputs.TryGetValue(input, out var id))
            throw new StepFailedException($"\"{device.Key}\" has no {name}. It has: {string.Join(", ", inputs.Keys.Order(StringComparer.Ordinal).Select(k => InputName(k)))}.");
        // EscapeDataString leaves only unreserved characters and %XX, so the address is safe inside single quotes.
        var url = "content://android.media.tv/passthrough/" + Uri.EscapeDataString(id);
        var result = await adb.RunAsync(exe, ["-s", serial, "shell", $"am start -a android.intent.action.VIEW -d '{url}'"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new StepFailedException($"The Android device refused to switch to {name}: {Reason(result)}");
        if (HasErrorLine(result))
            throw new StepFailedException($"No app on \"{device.Key}\" switches its inputs (the TV's own Live TV or inputs app).");
    }

    /// <summary>"hdmi2" → "HDMI 2", "tuner" → "TV tuner"; anything else → null.</summary>
    public static string? InputName(string input) => input switch
    {
        "tuner" => "TV tuner",
        ['h', 'd', 'm', 'i', >= '1' and <= '9'] => "HDMI " + input[4],
        _ => null,
    };

    /// <summary>
    /// The TV's inputs by step choice word, from <c>dumpsys tv_input</c>: each <c>TvInputHardwareInfo {id=15, type=9, hdmi_port=1, …}</c>
    /// (type 9 = HDMI, 2 = tuner) joined to its input id under <c>mHardwareInputIdMap:</c> (<c>15: com.tcl.tvinput/.TvPassThroughService/HW15</c>).
    /// </summary>
    internal static Dictionary<string, string> TvInputs(string dump)
    {
        var lines = dump.Split('\n', StringSplitOptions.TrimEntries);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var at = Array.FindIndex(lines, l => l.StartsWith("mHardwareInputIdMap", StringComparison.Ordinal));
        for (var i = at + 1; at >= 0 && i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0 || !lines[i][..colon].All(char.IsAsciiDigit))
                break;
            ids.TryAdd(lines[i][..colon], lines[i][(colon + 2)..].Trim());
        }
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        const string Info = "TvInputHardwareInfo {";
        for (var start = dump.IndexOf(Info, StringComparison.Ordinal); start >= 0; start = dump.IndexOf(Info, start + 1, StringComparison.Ordinal))
        {
            var end = dump.IndexOf('}', start);
            if (end < 0)
                break;
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in dump[(start + Info.Length)..end].Split(',', StringSplitOptions.TrimEntries))
                if (pair.Split('=', 2) is [var key, var value])
                    fields.TryAdd(key, value);
            if (!fields.TryGetValue("id", out var hardware) || !ids.TryGetValue(hardware, out var id))
                continue;
            var word = fields.GetValueOrDefault("type") switch
            {
                "9" when fields.TryGetValue("hdmi_port", out var port) && InputName("hdmi" + port) is not null => "hdmi" + port,
                "2" => "tuner",
                _ => null,
            };
            if (word is not null)
                inputs.TryAdd(word, id);
        }
        return inputs;
    }

    /// <summary>"scheme://rest" with no spaces, quotes or control characters: it goes inside single quotes in a shell command.</summary>
    internal static bool IsAddress(string url)
    {
        var colon = url.IndexOf("://", StringComparison.Ordinal);
        return colon > 0 && colon + 3 < url.Length
            && url[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.')
            && url.All(c => c > ' ' && c != '\'' && c != '\u007f');
    }

    /// <summary>adb exits 0 for a shell command the device doesn't know; its text says so.</summary>
    internal static bool Worked(AdbResult result) =>
        result.ExitCode == 0 && !(result.Output + result.LastError).Contains("Unknown command", StringComparison.OrdinalIgnoreCase)
        && !(result.Output + result.LastError).Contains("Exception", StringComparison.Ordinal)
        && !(result.Output + result.LastError).Contains("not found", StringComparison.OrdinalIgnoreCase)
        && !HasErrorLine(result);

    /// <summary>A line that starts with "Error" (am and cmd print these and still exit 0); "Error" inside an address doesn't count.</summary>
    internal static bool HasErrorLine(AdbResult result) =>
        (result.Output + "\n" + result.LastError).Split('\n').Any(l => l.TrimStart().StartsWith("Error", StringComparison.Ordinal));

    /// <summary>"volume is 7 in range [0..15]" → 0 and 15.</summary>
    internal static bool TryParseRange(string text, out int min, out int max)
    {
        min = max = 0;
        var open = text.IndexOf('[', StringComparison.Ordinal);
        var dots = open < 0 ? -1 : text.IndexOf("..", open, StringComparison.Ordinal);
        var close = dots < 0 ? -1 : text.IndexOf(']', dots);
        return close > 0
            && int.TryParse(text.AsSpan(open + 1, dots - open - 1).Trim(), out min)
            && int.TryParse(text.AsSpan(dots + 2, close - dots - 2).Trim(), out max)
            && max > min;
    }

    /// <summary>
    /// Opens an app by package id (D-094, D-165): for the phone launcher, then the TV one, the package manager names the
    /// launcher activity and <c>am start -n</c> opens it, as a launcher does. <c>am start -p</c> alone adds
    /// CATEGORY_DEFAULT and so misses apps whose launcher filter lacks it (Spotify on Android TV); it stays the fallback
    /// when the device can't resolve. <c>am</c> exits 0 when nothing could start, so its "Error" answer decides.
    /// </summary>
    public async Task StartAppAsync(AndroidDevice device, string package, CancellationToken cancellationToken)
    {
        if (!AndroidAppList.IsPackage(package))
            throw new StepFailedException($"\"{package}\" isn't an app's package name (like com.spotify.music).");
        var exe = device.Adb ?? DefaultAdb;
        var serial = device.Serial;
        await ConnectAsync(exe, serial, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var category in (string[])["LAUNCHER", "LEANBACK_LAUNCHER"])
        {
            var intent = $"-a android.intent.action.MAIN -c android.intent.category.{category}";
            var resolved = await adb.RunAsync(exe,
                ["-s", serial, "shell", $"cmd package resolve-activity --brief {intent} {package}"],
                cancellationToken).ConfigureAwait(false);
            var component = resolved.ExitCode == 0 ? LauncherComponent(resolved.Output, package) : null;
            var target = component is null ? $"-p {package}" : $"-n '{component}'";
            var result = await adb.RunAsync(exe,
                ["-s", serial, "shell", $"am start {intent} {target}"],
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new StepFailedException($"The Android device refused to start {package}: {Reason(result)}");
            if (!(result.Output + result.LastError).Contains("Error", StringComparison.Ordinal))
                return;
        }
        throw new StepFailedException($"{package} isn't installed on the Android device \"{device.Key}\", or it has no icon to open.");
    }

    /// <summary>
    /// The "pkg/.Activity" line of <c>cmd package resolve-activity --brief</c>, or null ("No activity found", an old
    /// device without the command, or anything that isn't plainly this package's component and so not safe in a shell).
    /// </summary>
    internal static string? LauncherComponent(string output, string package)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
            return null;
        var line = lines[^1];
        if (!line.StartsWith(package + "/", StringComparison.Ordinal) || line.Length == package.Length + 1)
            return null;
        foreach (var c in line.AsSpan(package.Length + 1))
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '$'))
                return null;
        return line;
    }

    /// <summary>
    /// Ends an app by package id: <c>am force-stop</c>. It exits 0 for an app that isn't running or isn't installed, so
    /// "not running" is success, as for Close program.
    /// </summary>
    public async Task StopAppAsync(AndroidDevice device, string package, CancellationToken cancellationToken)
    {
        if (!AndroidAppList.IsPackage(package))
            throw new StepFailedException($"\"{package}\" isn't an app's package name (like com.spotify.music).");
        var exe = device.Adb ?? DefaultAdb;
        var serial = device.Serial;
        await ConnectAsync(exe, serial, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await adb.RunAsync(exe, ["-s", serial, "shell", $"am force-stop {package}"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new StepFailedException($"The Android device refused to stop {package}: {Reason(result)}");
    }

    /// <summary>How long a device that adb calls connected gets to answer; one that is there needs a fraction of a second.</summary>
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(5);

    /// <summary>A device that answered this recently isn't asked again, so a run of steps pays for one question.</summary>
    private static readonly TimeSpan TrustFor = TimeSpan.FromSeconds(30);

    /// <summary>When a device last answered, by serial; wall-clock time, so a sleep of the PC counts.</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _answered = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Connects, up to three tries. adb goes on saying "already connected" for a link that died (the phone slept, Wi-Fi changed), so then the
    /// device is asked to answer; one that doesn't has its own link dropped, never another device's, and is connected anew (D-187).
    /// </summary>
    /// <param name="alwaysAsk">Ask even when it answered a moment ago (the Connect step).</param>
    public async Task ConnectAsync(string exe, string serial, CancellationToken cancellationToken, bool alwaysAsk = false)
    {
        string reason = "";
        for (var attempt = 1; attempt <= ConnectAttempts; attempt++)
        {
            var result = await adb.RunAsync(exe, ["connect", serial], cancellationToken).ConfigureAwait(false);
            // adb connect exits 0 even when it fails; only its answer tells ("connected to", "already connected to").
            if (result.ExitCode == 0 && result.Output.Contains("connected to", StringComparison.OrdinalIgnoreCase)
                && !result.Output.Contains("failed", StringComparison.OrdinalIgnoreCase))
            {
                var old = result.Output.Contains("already connected", StringComparison.OrdinalIgnoreCase);
                if (old && !alwaysAsk && AnsweredLately(serial))
                    return; // keeps the time of that answer: only a new one counts
                var silent = old
                    ? await SilenceAsync(exe, serial, cancellationToken).ConfigureAwait(false) : null;
                if (silent is null)
                {
                    _answered[serial] = time.GetUtcNow();
                    return;
                }
                _answered.TryRemove(serial, out _);
                reason = silent;
                await adb.RunAsync(exe, ["disconnect", serial], cancellationToken).ConfigureAwait(false);
                if (attempt == 1)
                    continue; // the link was the problem: connect anew at once
            }
            else
                reason = Reason(result);
            if (attempt < ConnectAttempts)
                await Task.Delay(RetryDelay, time, cancellationToken).ConfigureAwait(false);
        }
        var hint = reason.Contains("authenticat", StringComparison.OrdinalIgnoreCase) || reason.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
            ? "Accept the debugging prompt on the device, or pair it again."
            : "Is it on, with network debugging turned on?";
        throw new StepFailedException($"Couldn't reach the Android device at {serial} ({reason}). {hint}");
    }

    private bool AnsweredLately(string serial) =>
        _answered.TryGetValue(serial, out var at) && time.GetUtcNow() - at is var ago && ago >= TimeSpan.Zero && ago < TrustFor;

    /// <summary>Null when the device answers a command that does nothing; else why not.</summary>
    private async Task<string?> SilenceAsync(string exe, string serial, CancellationToken cancellationToken)
    {
        using var late = new CancellationTokenSource(AnswerTime, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, late.Token);
        try
        {
            var result = await adb.RunAsync(exe, ["-s", serial, "shell", "echo ok"], either.Token).ConfigureAwait(false);
            // The runner drains a stopped adb's output and returns, so a late answer is no answer either.
            cancellationToken.ThrowIfCancellationRequested();
            return result.ExitCode == 0 && !late.IsCancellationRequested ? null : late.IsCancellationRequested ? NoAnswer : Reason(result);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return NoAnswer;
        }
    }

    private const string NoAnswer = "it was connected but doesn't answer";

    /// <summary>The <c>android.connect</c> step (D-096): just the connect, with its retries; "already connected" counts once the device answers.</summary>
    public Task ConnectAsync(AndroidDevice device, CancellationToken cancellationToken) =>
        ConnectAsync(device.Adb ?? DefaultAdb, device.Serial, cancellationToken, alwaysAsk: true);

    /// <summary>
    /// The <c>android.check</c> step: asks the adb server that is already running, never starts one (a quiet PC stays
    /// quiet, D-077). No adb process means nothing is connected, so "is not connected" holds without a call.
    /// </summary>
    public async Task<bool> IsConnectedAsync(AndroidDevice device, IProcesses processes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!processes.IsRunning("adb"))
            return false;
        var result = await adb.RunAsync(device.Adb ?? DefaultAdb, ["devices"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new StepFailedException($"adb couldn't list the devices: {Reason(result)}");
        return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split(['\t', ' '], 2, StringSplitOptions.RemoveEmptyEntries))
            .Any(p => p.Length == 2 && string.Equals(p[0], device.Serial, StringComparison.OrdinalIgnoreCase) && p[1].Trim() == "device");
    }

    internal static string Reason(AdbResult result)
    {
        var text = result.LastError.Length > 0 ? result.LastError : result.Output;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return line ?? $"adb exit code {result.ExitCode}";
    }

    /// <summary>"home" → "KEYCODE_HOME"; letters, digits and _ only, since the keys go into a shell command.</summary>
    public static string KeyCode(string key)
    {
        if (AndroidKeys.Code(key) is { } code)
            return code;
        var name = key.Trim().ToUpperInvariant();
        if (name.Length == 0 || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')))
            throw new StepFailedException($"\"{key}\" isn't an Android key name (like home, back, dpad_down).");
        return name.StartsWith("KEYCODE_", StringComparison.Ordinal) ? name : "KEYCODE_" + name;
    }

    public static string KeyEvent(string key) => "input keyevent " + KeyCode(key);
}

internal static class AndroidSteps
{
    public static AndroidDevice Device(this StepContext context)
    {
        var key = context.RequiredText("device");
        return context.Library.Android.FirstOrDefault(d => d.Key == key)
            ?? throw new StepFailedException(Library.Missing(LibraryKind.Android, key));
    }
}

/// <summary><c>android.input</c> ("Play sequence", D-156): the keys of a sequence saved with the device, in order, in one adb call.</summary>
public sealed class AndroidInputProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.input";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var device = context.Device();
        var name = context.RequiredText("input");
        if (!device.Sequences.TryGetValue(name, out var keys))
        {
            var known = device.Sequences.Count == 0 ? "none saved yet" : string.Join(", ", device.Sequences.Keys);
            throw new StepFailedException($"The Android device \"{device.Key}\" has no sequence called \"{name}\" ({known}).");
        }
        if (keys.Count == 0)
            throw new StepFailedException($"The sequence \"{name}\" of \"{device.Key}\" has no keys yet. Add them in the Library.");
        return remote.ShellAsync(device, Commands(keys), cancellationToken);
    }

    public static IReadOnlyList<string> Commands(IEnumerable<string> keys) => [.. keys.Select(AndroidRemote.KeyEvent)];
}

/// <summary><c>android.keys</c>: the keys in order, in one adb call.</summary>
public sealed class AndroidKeysProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.keys";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var device = context.Device();
        var keys = context.TextList("keys");
        if (keys.Count == 0)
            throw new StepFailedException("Say which keys to send.");
        return remote.ShellAsync(device, [.. keys.Select(AndroidRemote.KeyEvent)], cancellationToken);
    }
}

/// <summary><c>android.sleep</c>: the device (and, over HDMI-CEC, usually the screen it drives) goes to sleep.</summary>
public sealed class AndroidSleepProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.sleep";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.ShellAsync(context.Device(), [AndroidRemote.KeyEvent("sleep")], cancellationToken);
}

/// <summary><c>android.start</c>: opens the app (package id) on the device (D-094).</summary>
public sealed class AndroidStartProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.start";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var package = context.RequiredText("app").Trim();
        return remote.StartAppAsync(context.Device(), package, cancellationToken);
    }
}

/// <summary><c>android.stop</c>: force-stops the app (package id) on the device; not running counts as done.</summary>
public sealed class AndroidStopProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.stop";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.StopAppAsync(context.Device(), context.RequiredText("app").Trim(), cancellationToken);
}

/// <summary><c>android.connect</c>: <c>adb connect</c> to the library device, so later steps (or other tools) find it (D-096).</summary>
public sealed class AndroidConnectProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.connect";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.ConnectAsync(context.Device(), cancellationToken);
}

/// <summary><c>android.check</c> (D-081): fails unless the device is (or, with <c>is: disconnected</c>, isn't) connected to the adb that is already running.</summary>
public sealed class AndroidCheckProvider(AndroidRemote remote, IProcesses processes) : IStepProvider
{
    public string Id => "android.check";

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var device = context.Device();
        var wanted = context.Text("is") != "disconnected";
        var connected = await remote.IsConnectedAsync(device, processes, cancellationToken).ConfigureAwait(false);
        context.SetValue("result", connected ? $"{device.Key} is connected" : $"{device.Key} isn't connected");
        if (connected != wanted)
            throw new CheckNotMetException(connected ? $"The Android device {device.Key} is connected." : $"The Android device {device.Key} isn't connected.");
        context.SetSummary(connected ? $"{device.Key} is connected" : $"{device.Key} isn't connected");
    }
}

/// <summary><c>android.wake</c>: wakes the device (the pair of Sleep); a device that is awake stays awake.</summary>
public sealed class AndroidWakeProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.wake";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.ShellAsync(context.Device(), [AndroidRemote.KeyEvent("wakeup")], cancellationToken, "to wake");
}

/// <summary><c>android.media</c>: one playback key (D-105), sent to whatever app is playing.</summary>
public sealed class AndroidMediaProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.media";

    /// <summary>The step's choice words and the keys they send.</summary>
    public static readonly IReadOnlyDictionary<string, string> Keys = new Dictionary<string, string>
    {
        ["playPause"] = "media_play_pause", ["play"] = "media_play", ["pause"] = "media_pause", ["stop"] = "media_stop",
        ["next"] = "media_next", ["previous"] = "media_previous", ["fastForward"] = "media_fast_forward", ["rewind"] = "media_rewind",
    };

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var action = context.RequiredText("action");
        if (!Keys.TryGetValue(action, out var key))
            throw new StepFailedException($"\"{action}\" isn't a playback action (play, pause, playPause, stop, next, previous, fastForward, rewind).");
        return remote.ShellAsync(context.Device(), [AndroidRemote.KeyEvent(key)], cancellationToken, "the playback key");
    }
}

/// <summary><c>android.setVolume</c>: a stream to a percent of the device's own range (D-105).</summary>
public sealed class AndroidSetVolumeProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.setVolume";

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var percent = context.WholeNumber("percent", -1);
        if (percent is < 0 or > 100)
            throw new StepFailedException("Volume must be between 0 and 100 %.");
        if (await remote.SetVolumeAsync(context.Device(), AndroidRemote.VolumeStream(context.Text("stream") ?? "media"), percent, cancellationToken)
                .ConfigureAwait(false) is { } before)
            context.SetNumber(StepReports.Previous, before);
    }
}

/// <summary><c>android.changeVolume</c>: the volume key n times, up or down, in one adb call.</summary>
public sealed class AndroidChangeVolumeProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.changeVolume";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var key = context.RequiredText("direction") switch
        {
            "up" => "volume_up",
            "down" => "volume_down",
            var other => throw new StepFailedException($"\"{other}\" isn't up or down."),
        };
        var times = context.WholeNumber("times", 1);
        if (times is < 1 or > 30)
            throw new StepFailedException("Steps must be between 1 and 30.");
        return remote.ShellAsync(context.Device(), [.. Enumerable.Repeat(AndroidRemote.KeyEvent(key), times)], cancellationToken, "the volume keys");
    }
}

/// <summary><c>android.mute</c>: mute or unmute the media volume; repeating it changes nothing.</summary>
public sealed class AndroidMuteProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.mute";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.MuteAsync(context.Device(), context.Boolean("muted", fallback: true), cancellationToken);
}

/// <summary><c>android.setBrightness</c>: manual brightness, a percent of the 0 to 255 setting.</summary>
public sealed class AndroidSetBrightnessProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.setBrightness";

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var percent = context.WholeNumber("percent", -1);
        if (percent is < 0 or > 100)
            throw new StepFailedException("Brightness must be between 0 and 100 %.");
        var level = (int)Math.Round(percent * 255 / 100.0, MidpointRounding.AwayFromZero);
        var before = await Before.ReadAsync(context, () => remote.BrightnessAsync(context.Device(), cancellationToken), cancellationToken).ConfigureAwait(false);
        await remote.ShellAsync(context.Device(),
            ["settings put system screen_brightness_mode 0", $"settings put system screen_brightness {level}"], cancellationToken, "the brightness").ConfigureAwait(false);
        if (before is { } was)
            context.SetNumber(StepReports.Previous, was);
    }
}

/// <summary><c>android.open</c>: opens an address (web page, video link, app link) in the device's default app.</summary>
public sealed class AndroidOpenProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.open";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.OpenAddressAsync(context.Device(), context.RequiredText("address"), cancellationToken);
}

/// <summary><c>android.switchInput</c>: a TV's HDMI port or tuner, looked up on the TV each time (D-166).</summary>
public sealed class AndroidSwitchInputProvider(AndroidRemote remote) : IStepProvider
{
    public string Id => "android.switchInput";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) =>
        remote.SwitchInputAsync(context.Device(), context.RequiredText("input"), cancellationToken);
}
