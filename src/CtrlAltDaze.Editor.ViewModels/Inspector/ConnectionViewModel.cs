using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// One drawn edge at the selected step, in the inspector's Connections list: "Runs after Connect" or "Show a message
/// runs after this", with its condition as a ComboBox (UX §5.4), so a fallback never needs the edge's context menu.
/// </summary>
public sealed partial class ConnectionViewModel : ObservableObject
{
    /// <summary>What a link can wait for, for any step.</summary>
    public static IReadOnlyList<string> Conditions { get; } = [LineWords.WhenItWorks, LineWords.OnlyIfFails, LineWords.Always];

    private readonly IReadOnlyList<LinkOption> _options;
    private readonly Action<ConnectionViewModel, LinkOption> _changed;
    private bool _loading = true;

    /// <param name="from">The step the link leaves.</param>
    /// <param name="to">The step it leads to.</param>
    /// <param name="text">"Runs after Connect".</param>
    /// <param name="when">What it waits for.</param>
    /// <param name="answers">The answers it is for (D-173).</param>
    /// <param name="choices">The answers <paramref name="from"/> can give; empty = it doesn't ask.</param>
    /// <param name="branches">Some link from there names an answer, so a plain one is for the others.</param>
    /// <param name="evenIfFails">Its step still ignores failures (D-185): a row of its own, until another is picked.</param>
    /// <param name="changed">A row was picked.</param>
    internal ConnectionViewModel(string from, string to, string text, EdgeWhen when, IReadOnlyList<string> answers, IReadOnlyList<StepAnswer> choices, bool branches, bool evenIfFails,
        Action<ConnectionViewModel, LinkOption> changed)
    {
        From = from;
        To = to;
        Text = text;
        _changed = changed;
        List<LinkOption> options = choices.Count == 0 ? [new(Conditions[0], EdgeWhen.Success, [])]
            : [new(branches ? AnswerWords.Other : AnswerWords.Any, EdgeWhen.Success, []), .. choices.Select(c => new LinkOption(c.Text, EdgeWhen.Success, [c.Value]))];
        if (answers.Count > 1) // set in the link's menu on the canvas; here it stays as one row until another is picked
            options.Insert(1, new(AnswerWords.Join(answers, choices), EdgeWhen.Success, answers));
        options.AddRange([new(Conditions[1], EdgeWhen.Failure, []), new(Conditions[2], EdgeWhen.Always, [])]);
        if (evenIfFails)
            options.Insert(0, new(LineWords.EvenIfFails, EdgeWhen.Success, []));
        _options = options;
        Options = [.. options.Select(o => o.Text)];
        WhenIndex = options.FindIndex(o => o.When == when && o.Answers.Count == answers.Count && o.Answers.Zip(answers, StepAnswers.Same).All(same => same));
        _loading = false;
    }

    public string From { get; }

    public string To { get; }

    /// <summary>"Runs after Connect" (into this step) or "Show a message runs after this" (out of it).</summary>
    public string Text { get; }

    /// <summary>The ComboBox's items, in <see cref="WhenIndex"/> order: "When it works" (or the answers), "Only if it fails", "Always".</summary>
    public IReadOnlyList<string> Options { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial int WhenIndex { get; set; }

    public string AutomationName => $"{Text}: {Options[Math.Clamp(WhenIndex, 0, Options.Count - 1)]}";

    partial void OnWhenIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            _changed(this, _options[value]);
    }
}

/// <summary>One thing a link can wait for.</summary>
internal sealed record LinkOption(string Text, EdgeWhen When, IReadOnlyList<string> Answers);
