using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Display;

public enum DisplayTopology
{
    Internal,
    Clone,
    Extend,
    External,
}

/// <summary>
/// One video output: <paramref name="Port"/> as scd named it ("HDMI-1", "DP-3"), the monitor's name.
/// <paramref name="DevicePath"/> is the monitor's, as a <see cref="DisplayLayout"/> lists it ("" when none).
/// </summary>
public sealed record DisplayOutput(string Port, string Monitor, bool Available, bool Active, string DevicePath = "");

/// <summary>The CCD API (QueryDisplayConfig / SetDisplayConfig) behind a seam (D-019).</summary>
public interface IDisplays
{
    IReadOnlyList<DisplayOutput> Outputs();

    /// <summary>The Win+P preset in use now (read-only); null when Windows doesn't say.</summary>
    DisplayTopology? Topology();

    /// <summary>The Win+P presets: Windows keeps each preset's layout in its own database.</summary>
    /// <remarks>The writes check <paramref name="cancellationToken"/> last thing before SetDisplayConfig: a stopped or
    /// timed-out step must not change the screens after the runner released the display lock.</remarks>
    void SetTopology(DisplayTopology topology, CancellationToken cancellationToken);

    /// <summary>Turns on exactly these outputs (by port or monitor name), the rest off; returns the names it didn't find.</summary>
    /// <remarks><paramref name="remember"/> false: Windows doesn't save it for this set of screens, so a restart or a
    /// screen plugged back in returns to the arrangement it saved before (D-161).</remarks>
    IReadOnlyList<string> UseOnly(IReadOnlyList<string> outputs, bool remember, CancellationToken cancellationToken);

    /// <summary>The screens as they are now, for <c>display.layout</c>.</summary>
    DisplayLayout CaptureLayout(string key);

    /// <summary><paramref name="remember"/> as for <see cref="UseOnly"/>.</summary>
    void ApplyLayout(DisplayLayout layout, bool remember, CancellationToken cancellationToken);

    /// <summary>Read-only (D-077): null when the screens on now are what <paramref name="layout"/> describes, else how they differ.</summary>
    string? LayoutDifferences(DisplayLayout layout);
}

/// <summary><c>display.topology</c>: PC screen only / duplicate / extend / second screen only.</summary>
public sealed class DisplayTopologyProvider(IDisplays displays) : IStepProvider
{
    public string Id => "display.topology";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var topology = context.RequiredText("mode") switch
        {
            "internal" => DisplayTopology.Internal,
            "clone" => DisplayTopology.Clone,
            "extend" => DisplayTopology.Extend,
            "external" => DisplayTopology.External,
            var other => throw new StepFailedException($"\"{other}\" isn't a display mode."),
        };
        var before = Before.Read(context, displays.Topology);
        displays.SetTopology(topology, cancellationToken);
        if (before is { } was)
            context.SetValue(StepReports.Previous, context.Descriptor.FindParam("mode")!.CaptionOf(was.ToString().ToLowerInvariant()));
        return Task.CompletedTask;
    }
}

/// <summary><c>display.outputs</c>: only the listed screens on (port scd's DisplayOutputs profiles).</summary>
public sealed class DisplayOutputsProvider(IDisplays displays) : IStepProvider
{
    public string Id => "display.outputs";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var wanted = context.TextList("outputs");
        if (wanted.Count == 0)
            throw new StepFailedException("List at least one screen.");
        var before = Before.Read(context, () => string.Join("\n", displays.Outputs().Where(o => o.Active).Select(o => o.Port)));
        var missing = displays.UseOnly(wanted, context.Boolean("remember", fallback: true), cancellationToken);
        if (before is not null)
            context.SetValue(StepReports.Previous, before);
        return missing.Count == 0
            ? Task.CompletedTask
            : Task.FromException(new StepFailedException($"Not found: {string.Join(", ", missing)}. Connected: {Known(displays)}."));
    }

    private static string Known(IDisplays displays) =>
        string.Join(", ", displays.Outputs().Where(o => o.Available).Select(o => o.Monitor.Length > 0 ? $"{o.Port} ({o.Monitor})" : o.Port));
}

/// <summary><c>display.layout</c>: restores a captured layout (positions, resolutions, which screens are on).</summary>
public sealed class DisplayLayoutProvider(IDisplays displays) : IStepProvider
{
    public string Id => "display.layout";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var key = context.RequiredText("layout");
        var layout = context.Library.Displays.FirstOrDefault(d => d.Key == key)
            ?? throw new StepFailedException(Library.Missing(LibraryKind.Display, key));
        var before = Before.Read(context, () => context.Library.Displays.FirstOrDefault(d => displays.LayoutDifferences(d) is null)?.Key);
        displays.ApplyLayout(layout, context.Boolean("remember", fallback: true), cancellationToken);
        if (before is not null)
            context.SetDevice(StepReports.Previous, before, LibraryKind.Display);
        return Task.CompletedTask;
    }
}

/// <summary>
/// <c>display.check</c> (D-077, D-081): reads the screens and fails when they aren't (or, with <c>is: differs</c>, are) the
/// captured layout. Changes nothing, so it needs no lock beyond the display's own.
/// </summary>
public sealed class DisplayCheckProvider(IDisplays displays) : IStepProvider
{
    public string Id => "display.check";

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var key = context.RequiredText("layout");
        var layout = context.Library.Displays.FirstOrDefault(d => d.Key == key)
            ?? throw new StepFailedException(Library.Missing(LibraryKind.Display, key));
        cancellationToken.ThrowIfCancellationRequested();
        var difference = displays.LayoutDifferences(layout);
        var wantMatch = context.Text("is") != "differs";
        context.SetValue("result", difference ?? $"The screens match {layout.Key}");
        if (wantMatch && difference is not null)
            throw new CheckNotMetException(difference);
        if (!wantMatch && difference is null)
            throw new CheckNotMetException($"The screens already match {layout.Key}.");
        context.SetSummary(difference is null ? $"The screens match {layout.Key}" : difference);
        return Task.CompletedTask;
    }
}
