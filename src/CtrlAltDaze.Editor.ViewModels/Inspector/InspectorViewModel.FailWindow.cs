using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// The "If it fails" window (D-194): how often it tries, how long a try takes and what happens then, with a sentence that says it all.
public sealed partial class InspectorViewModel
{
    private const string TimeHelp = "Type a time like 10 s, 2 min or 1h30m, up to 24 hours.";
    private const string NeedsLimit = "Give a time or a number of tries.";

    private SettingBoxViewModel? _forBox, _pauseBox, _triesBox, _timeoutBox;
    private StepSettings? _settings; // the selected step's, in effect
    private bool _hasLimit; // of one try

    /// <summary>The open window; null when none is.</summary>
    [ObservableProperty]
    public partial PanelWindowViewModel? Window { get; private set; }

    /// <summary>"Keep trying": the step is started again after a failure. On fills "for up to 1 min"; off leaves one try.</summary>
    public bool KeepsTryingOn
    {
        get => _settings?.TriesAgain == true;
        set
        {
            if (_loading || value == KeepsTryingOn || !CanEdit)
                return;
            foreach (var box in (SettingBoxViewModel[])[ForBox, PauseBox, TriesBox])
                box.Clear();
            if (value)
                KeepTryingFor = 60;
            else
                EditStep(s => s with
                {
                    RetryFor = TypeDefault(s.Step)?.RetryFor is { } all && all > TimeSpan.Zero ? TimeSpan.Zero : null,
                    RetryCount = TypeDefault(s.Step)?.RetryCount > 0 ? 0 : null,
                    RetryDelay = null,
                });
        }
    }

    /// <summary>"For up to": the time for all tries (<c>retry.for</c>).</summary>
    public SettingBoxViewModel ForBox => _forBox ??= new("For up to", "The time for all tries together. " + TimeHelp, text =>
    {
        if (text.Length == 0)
        {
            if (Retries <= 0)
                return NeedsLimit;
            KeepTryingFor = 0;
        }
        else if (!SettingBoxViewModel.ReadTime(text, out var time) || time <= TimeSpan.Zero)
            return TimeHelp;
        else
            KeepTryingFor = time.TotalSeconds;
        _triesBox?.Retry();
        return null;
    }, () =>
    {
        ResetKeepTryingFor();
        _triesBox?.Retry();
    });

    /// <summary>"Wait between tries" (<c>retry.delay</c>).</summary>
    public SettingBoxViewModel PauseBox => _pauseBox ??= new("Wait between tries", TimeHelp, text =>
    {
        if (text.Length == 0)
            ResetRetryDelay();
        else if (!SettingBoxViewModel.ReadTime(text, out var time))
            return TimeHelp;
        else
            RetryDelay = time.TotalSeconds;
        return null;
    }, () => ResetRetryDelay());

    /// <summary>"At most": all tries, the first one too, so one more than the file's <c>retry.count</c>. Empty = any number.</summary>
    public SettingBoxViewModel TriesBox => _triesBox ??= new("At most", "How many tries in all, the first one too.", text =>
    {
        if (text.Length == 0)
        {
            if (KeepTryingFor <= 0)
                return NeedsLimit;
            Retries = 0;
        }
        else if (!SettingBoxViewModel.ReadCount(text, out var count) || count is < 2 or > MaxRetries + 1)
            return $"Type a number from 2 to {MaxRetries + 1}, or nothing for any number of tries.";
        else
            Retries = count - 1;
        _forBox?.Retry();
        return null;
    }, () =>
    {
        ResetRetries();
        _forBox?.Retry();
    });

    /// <summary>"One try can take up to" (<c>timeout</c>).</summary>
    public SettingBoxViewModel TimeoutBox => _timeoutBox ??= new("One try can take up to", TimeHelp, text =>
    {
        if (text.Length == 0)
            ResetTimeout();
        else if (!SettingBoxViewModel.ReadTime(text, out var time) || time <= TimeSpan.Zero)
            return TimeHelp;
        else
            Timeout = time.TotalSeconds;
        return null;
    }, () => ResetTimeout());

    /// <summary>The tries to scale; null = nothing to draw.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTries))]
    public partial TryStrip? Tries { get; private set; }

    public bool HasTries => Tries is not null;

    /// <summary>"Then stop the flow": where the strip ends.</summary>
    [ObservableProperty]
    public partial string TriesEnd { get; private set; } = "";

    /// <summary>"Now: Show message", or that nothing is there yet.</summary>
    [ObservableProperty]
    public partial string FallbackNote { get; private set; } = "";

    /// <summary>"Also use this for all Connect steps": done with Done.</summary>
    [ObservableProperty]
    public partial bool AlsoForAll { get; set; }

    private bool _failShown; // the open window is this one

    /// <summary>Opens the window for the selected step or card; null when it can't be edited now.</summary>
    public PanelWindowViewModel? OpenIfItFails()
    {
        if (Window is not null || !IsNode || NodeId is not { } id || !_canvas.BeginWindow())
            return null;
        PreviewPolicy(null);
        AlsoForAll = false;
        SettingBoxViewModel[] boxes = [ForBox, PauseBox, TriesBox, TimeoutBox];
        foreach (var box in boxes)
        {
            box.Clear();
            box.IsActive = true;
        }
        Window = new(_canvas, FailRow.Glyph, PolicySectionTitle, NameOf(id), () => !boxes.Any(b => b.HasError), () => AlsoForAll, done =>
        {
            Window = null;
            _failShown = false;
            foreach (var box in boxes)
            {
                box.IsActive = false;
                box.PropertyChanged -= OnBoxChanged;
                box.Clear();
            }
            if (done && AlsoForAll)
                ApplyUseForAll();
            AlsoForAll = false;
        });
        foreach (var box in boxes)
            box.PropertyChanged += OnBoxChanged;
        _failShown = true;
        SayTries();
        return Window;

        void OnBoxChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingBoxViewModel.HasError) && Window is { } window)
                window.Say(window.Sentence, window.SentenceNote);
        }
    }

    private void LoadTries(StepNode step, StepSettings effective, StepDefault? typeDefault)
    {
        _settings = effective;
        // A Wait with no limit of its own lasts as long as it says (D-171).
        _hasLimit = step.Step != ProviderCatalog.WaitId || step.Timeout is not null || typeDefault?.Timeout is not null;
        ForBox.Load(effective.RetryFor is { } all ? Duration.Format(all) : "", KeepTryingForIsSet, ResetKeepTryingForTip, "No time limit");
        PauseBox.Load(Duration.Format(TryStrip.PauseOf(effective)), RetryDelayIsSet, ResetRetryDelayTip);
        TriesBox.Load(effective.RetryCount > 0 ? (effective.RetryCount + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
            RetriesIsSet, $"Use the default ({(typeDefault?.RetryCount > 0 ? $"{typeDefault.RetryCount + 1} tries" : "any number")})", "Any number of tries");
        TimeoutBox.Load(_hasLimit ? Duration.Format(effective.Timeout) : "", TimeoutIsSet, _hasLimit ? ResetTimeoutTip : "", "No limit");
        OnPropertyChanged(nameof(KeepsTryingOn));
    }

    /// <summary>What the settings do, in words and to scale; after the flow's lines are known.</summary>
    private void SayTries()
    {
        var settings = IsStep ? _settings : null;
        // A step that may do it twice isn't repeated after a try that took all its time (D-188): drawn that way it would have one.
        var once = settings?.RetryFor is not null && Node is StepNode step && KeepTrying.MayDoTwice(step);
        Tries = settings is null || once ? null : TryStrip.Of(settings, _hasLimit);
        TriesEnd = "Then " + FailAction();
        FallbackNote = _failure?.Unit is { } unit
            && _canvas.Edges.Where(e => e.From == unit && e.When == EdgeWhen.Failure).Select(e => e.To).ToList() is { Count: > 0 } targets
            ? "Now: " + Names(targets) : "Nothing yet. For example: tell me on Telegram.";
        if (!_failShown)
            return; // no window, or another one
        Window?.Say(TriesSentence(settings), Tries is not { } strip ? ""
            : strip.Tries == 1 ? $"There is time for only one try, if it takes its full {RunWords.InFull(settings!.Timeout)}."
            : $"About {strip.Tries} tries, if each one takes its full {RunWords.InFull(settings!.Timeout)}.");
    }

    private string TriesSentence(StepSettings? settings)
    {
        var fails = IsCheck ? "isn't" : "fails";
        if (settings is null)
            return $"If it {fails}, {FailResult()}.";
        if (!settings.TriesAgain)
            return $"Tries once{(_hasLimit ? $", for up to {RunWords.InFull(settings.Timeout)}" : "")}. If it {fails}, {FailResult()}.";
        var pause = TryStrip.PauseOf(settings);
        var still = IsCheck ? "still isn't" : "still fails";
        return (pause > TimeSpan.Zero ? $"Tries again {RunWords.InFull(pause)} after each failure" : "Tries again right after each failure")
            + (settings.RetryFor is { } all ? $", for up to {RunWords.InFull(all)}" : "")
            + (settings.RetryCount > 0 ? $", at most {settings.RetryCount + 1} tries in all" : "")
            + $". If it {still}, {FailResult()}.";
    }
}
