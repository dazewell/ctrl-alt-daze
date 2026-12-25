using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>How often a Run flow step runs its flow, as people choose it. Read from the step's settings, never stored (D-198).</summary>
public enum OftenKind
{
    Once,

    /// <summary>For each item of a list (<see cref="FlowEach"/>).</summary>
    Each,

    /// <summary>A number of times (<see cref="FlowRepeat"/>).</summary>
    Repeat,

    /// <summary>After a while, without waiting for it (<see cref="LaterTime"/>).</summary>
    Later,
}

/// <summary>The settings behind "How often" of a <c>flow.run</c>: which choice they make, and what another choice makes of them. Pure.</summary>
public static class FlowOften
{
    public const string WaitParam = "wait";

    /// <summary>What a choice starts with, so that it does something at once.</summary>
    public const string FirstRounds = "3", FirstTime = "30m";

    private static readonly OftenKind[] Kinds = [OftenKind.Each, OftenKind.Repeat, OftenKind.Later];

    /// <summary>Every setting some choice uses.</summary>
    public static IReadOnlySet<string> Settings { get; } = new HashSet<string>(Kinds.SelectMany(SettingsOf).Append(WaitParam), StringComparer.Ordinal);

    /// <summary>The settings that show with <paramref name="kind"/>, the main one first.</summary>
    public static IReadOnlyList<string> SettingsOf(OftenKind kind) => kind switch
    {
        OftenKind.Each => [FlowEach.Param, FlowEach.StopAtParam, FlowRepeat.PauseParam],
        OftenKind.Repeat => [FlowRepeat.RepeatParam, FlowRepeat.UntilParam, FlowRepeat.PauseParam],
        OftenKind.Later => [LaterTime.Param, LaterTime.WarnParam],
        _ => [WaitParam],
    };

    /// <summary>The choices the step's settings make, the main one first; none = once. More than one is a mistake the check reports.</summary>
    public static IReadOnlyList<OftenKind> SetIn(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        List<OftenKind> set = [];
        if (FlowEach.IsOn(step))
            set.Add(OftenKind.Each);
        if (FlowRepeat.Repeats(step))
            set.Add(OftenKind.Repeat);
        // Only a call that doesn't wait can start later, so that decides which of the two was meant.
        if (Text(step, LaterTime.Param).Length > 0)
            set.Insert(FlowOutputs.Waits(step) ? set.Count : 0, OftenKind.Later);
        return set;
    }

    public static OftenKind Of(StepNode step) => SetIn(step) is [var main, ..] ? main : OftenKind.Once;

    /// <summary>"Wait for it to finish" says the opposite of what <paramref name="kind"/> needs.</summary>
    public static bool WaitIsWrong(StepNode step, OftenKind kind) => kind != OftenKind.Once && FlowOutputs.Waits(step) == (kind == OftenKind.Later);

    /// <summary>
    /// The step with <paramref name="to"/> chosen, and only the settings that belong to it. One that was chosen before comes back as it
    /// was left; a new one takes what is known of its settings, and a first value where it can't do without.
    /// </summary>
    /// <param name="left">The step as it was when each choice was left.</param>
    public static StepNode Switch(StepNode step, OftenKind to, IReadOnlyDictionary<OftenKind, StepNode> left, Configuration config)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(config);
        var others = step.With.Where(e => !Settings.Contains(e.Key));
        if (left.TryGetValue(to, out var before))
        {
            var back = step with { With = new([.. others, .. before.With.Where(e => Settings.Contains(e.Key))]) };
            if (!FlowEach.IsOn(back))
                return InspectorViewModel.PassItem(back, config);
            // The inputs may have changed since, and so may the flow: only what the item was in, is free and is still asked for gets it again.
            var there = before with { With = new([.. back.With.Where(e => e.Key != FlowInputs.Param), .. before.With.Where(e => e.Key == FlowInputs.Param)]) };
            var kept = InspectorViewModel.KeepPassedInputs(there, before, config);
            var again = WithItem(back, kept);
            return ReferenceEquals(kept, there) ? again : InspectorViewModel.PassItem(again, config);
        }
        var known = SettingsOf(to).Select(name => (Name: name, Value: new[] { step }.Concat(left.Values).Select(s => s.With.TryGetValue(name, out var v) ? v : null).FirstOrDefault(v => v is not null)))
            .Where(s => s.Value is not null).Select(s => KeyValuePair.Create(s.Name, s.Value!));
        var next = step with { With = new([.. others, .. known]) };
        if (to == OftenKind.Later) // the others wait, which is the default; Once waits or not, as it did
            next = InspectorViewModel.WithParam(next, WaitParam, "false");
        if (to == OftenKind.Repeat && !FlowRepeat.Repeats(next))
            next = InspectorViewModel.WithParam(next, FlowRepeat.RepeatParam, FirstRounds);
        if (to == OftenKind.Later && Text(next, LaterTime.Param).Length == 0)
            next = InspectorViewModel.WithParam(next, LaterTime.Param, FirstTime);
        return InspectorViewModel.PassItem(next, config);
    }

    /// <summary>A setting as written, trimmed; "" when it isn't there.</summary>
    internal static string Text(StepNode step, string name) => step.With.TryGetValue(name, out var value) && value is ScalarParam { Text: var text } ? text.Trim() : "";

    private static StepNode WithItem(StepNode step, StepNode before)
    {
        var given = FlowInputs.Given(step);
        var free = FlowInputs.Given(before).Where(i => FlowEach.Uses(i.Value) && !given.ContainsKey(i.Key)).Select(i => KeyValuePair.Create(i.Key, (ParamValue)i.Value)).ToList();
        if (free.Count == 0)
            return step;
        var entries = step.With.TryGetValue(FlowInputs.Param, out var value) && value is MapParam map ? map.Entries.ToList() : [];
        return InspectorViewModel.WithParam(step, FlowInputs.Param, new MapParam(new([.. entries, .. free])));
    }
}
