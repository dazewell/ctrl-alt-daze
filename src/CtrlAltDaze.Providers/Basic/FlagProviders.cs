using System.Collections.Concurrent;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Basic;

/// <summary>
/// Named on/off flags shared by all flows while the engine runs (D-029: in memory, unset = off), and after a restart for one whose
/// Set flag says so (D-181). Names ignore case, like the rest of the user-facing names.
/// </summary>
public sealed class FlagStore(KeptFile? file = null)
{
    private readonly Lock _writes = new();
    private readonly ConcurrentDictionary<string, bool> _flags = new(StringComparer.OrdinalIgnoreCase);

    public bool Get(string name) => _flags.TryGetValue(name, out var value) ? value : file?.Read(KeptFile.Flags, name) == On;

    private const string On = "on", Off = "off";

    /// <summary>Sets the flag; one that is kept stays kept (an Ask's answer, <c>cad flag</c>: they don't say).</summary>
    public void Set(string name, bool value) => Exchange(name, value, null, out _);

    /// <summary>Sets the flag and returns what it was: two steps setting it at once can't both see the old state.</summary>
    /// <param name="keep">Keep it after a restart; null = as it is now.</param>
    /// <param name="problem">It is set, but couldn't be kept: why.</param>
    public bool Exchange(string name, bool value, bool? keep, out string? problem)
    {
        lock (_writes)
        {
            var was = Get(name);
            _flags[name] = value;
            problem = keep ?? file?.Read(KeptFile.Flags, name) is not null ? file?.Write(KeptFile.Flags, name, value ? On : Off)
                : file?.Write(KeptFile.Flags, name, null);
            return was;
        }
    }
}

/// <summary><c>flag.set</c>: turns a flag on or off.</summary>
public sealed class FlagSetProvider(FlagStore flags) : IStepProvider
{
    public string Id => "flag.set";

    /// <summary>The store this sets, for steps that remember an answer in a flag (<c>prompt.ask</c>).</summary>
    public FlagStore Flags => flags;

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = context.RequiredText("name");
        var keep = context.Boolean("remember", fallback: false);
        if (keep)
            KeptFile.RefusePrivateName(context);
        var was = flags.Exchange(name, context.Boolean("value", fallback: true), keep, out var problem);
        context.SetValue(StepReports.Previous, StepReports.YesNo(was));
        if (problem is not null)
            throw new StepFailedException($"Flag \"{name}\" is set, but not for after a restart: {problem}.");
        return Task.CompletedTask;
    }
}

/// <summary><c>flag.check</c>: fails when the flag isn't as expected, so a <c>when: failure</c> branch can follow.</summary>
public sealed class FlagCheckProvider(FlagStore flags) : IStepProvider
{
    public string Id => "flag.check";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var name = context.RequiredText("name");
        var expected = context.Boolean("value", fallback: true);
        context.SetValue("result", $"Flag \"{name}\" is {(flags.Get(name) ? "on" : "off")}");
        return flags.Get(name) == expected
            ? Task.CompletedTask
            : Task.FromException(new CheckNotMetException($"Flag \"{name}\" is {(expected ? "off" : "on")}."));
    }
}
