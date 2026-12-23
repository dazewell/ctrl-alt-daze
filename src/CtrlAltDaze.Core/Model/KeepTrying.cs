using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>"Keep trying for" (<c>retry.for</c>, D-188): a step is started again until it works or the time for all its tries is over.</summary>
public static class KeepTrying
{
    /// <summary>The least pause between tries, and the usual one: a step that fails at once must not spin.</summary>
    public static readonly TimeSpan LeastPause = TimeSpan.FromSeconds(1);

    /// <summary>Steps that do something each time they run, where doing it twice shows: a message sent, a key pressed, play turned to pause.</summary>
    private static readonly HashSet<string> OnceEach = new(StringComparer.Ordinal)
    {
        ProviderCatalog.TelegramSendId, "audio.media", "android.input", "android.keys", "android.media", "android.changeVolume", "pc.keys", ProviderCatalog.PowerControlId,
    };

    /// <summary>
    /// A try that ran out of time may have worked all the same, and another would do it a second time. Such a step is only started again
    /// after a clear failure. A web request counts unless it only reads.
    /// </summary>
    public static bool MayDoTwice(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return OnceEach.Contains(step.Step)
            || step.Step == "http.request" && step.With.TryGetValue("method", out var method) && method is ScalarParam { Text: var verb } && verb.Trim() != "GET";
    }
}
