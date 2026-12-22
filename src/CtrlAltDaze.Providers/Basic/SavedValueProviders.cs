using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Basic;

/// <summary>Named texts shared by all flows (D-181), like <see cref="FlagStore"/>: in memory, on disk only when the step that saved it says so. Names ignore case.</summary>
public sealed class SavedValueStore(KeptFile? file = null)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string Text, bool Private)> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What is saved, or null.</summary>
    public (string Text, bool Private)? Get(string name)
    {
        lock (_lock)
        {
            if (_values.TryGetValue(name, out var value))
                return value.Text.Length == 0 ? null : value;
            return file?.Read(KeptFile.Values, name) is { Length: > 0 } kept ? (kept, false) : null;
        }
    }

    /// <summary>Saves the text (empty = forget it) and returns what was there. <paramref name="problem"/>: it is saved, but not for after a restart.</summary>
    public (string Text, bool Private)? Exchange(string name, string text, bool isPrivate, bool keep, out string? problem)
    {
        lock (_lock)
        {
            var was = Get(name);
            _values[name] = (text, isPrivate);
            problem = file?.Write(KeptFile.Values, name, keep && !isPrivate && text.Length > 0 ? text : null);
            return was;
        }
    }
}

/// <summary><c>value.save</c>: saves a text under a name. A private one (D-014) is never written to disk.</summary>
public sealed class SaveValueProvider(SavedValueStore store) : IStepProvider
{
    public string Id => ProviderCatalog.SaveValueId;

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = context.RequiredText("name").Trim();
        var text = RunValues.Cut((context.Text("value") ?? "").Trim());
        var (isPrivate, keep) = (context.IsPrivate("value"), context.Boolean("remember", fallback: false));
        if (keep)
            KeptFile.RefusePrivateName(context);
        if (isPrivate && keep)
            throw new StepFailedException("This value may be private, so it isn't written to disk. Turn off \"Keep after a restart\".");
        var was = store.Exchange(name, text, isPrivate, keep, out var problem);
        context.SetValue(StepReports.Previous, was?.Text ?? "");
        if (was is { Private: true })
            context.MarkPrivate(StepReports.Previous);
        if (problem is not null)
            throw new StepFailedException($"\"{name}\" is saved, but not for after a restart: {problem}.");
        context.SetSummary(text.Length == 0 ? $"Forgot \"{name}\"" : $"Saved \"{name}\"");
        return Task.CompletedTask;
    }
}

/// <summary><c>value.saved</c>: gives what was saved under a name, else the step's own default. Never fails for want of one.</summary>
public sealed class SavedValueProvider(SavedValueStore store) : IStepProvider
{
    public string Id => ProviderCatalog.SavedValueId;

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = context.RequiredText("name").Trim();
        var saved = store.Get(name);
        if (saved is { Private: true } || saved is null && context.IsPrivate("default"))
            context.MarkPrivate("value");
        context.SetValue("value", saved?.Text ?? context.Text("default") ?? "");
        if (saved is null)
            context.SetSummary($"Nothing is saved as \"{name}\"");
        return Task.CompletedTask;
    }
}
