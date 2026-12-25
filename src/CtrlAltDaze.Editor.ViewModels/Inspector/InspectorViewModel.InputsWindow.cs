using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// The flow's Inputs and "Values it gives back" (D-194, D-197): a row of the panel each, and its window.
public sealed partial class InspectorViewModel
{
    private PanelRowViewModel? _flowWindow; // whose window is open: InputsRow, OutputsRow, or null
    private int _selectedInputAt;

    public PanelRowViewModel InputsRow { get; } = new("\uE9D5", "Inputs");

    public PanelRowViewModel OutputsRow { get; } = new("\uE943", "Values it gives back");

    /// <summary>The input whose settings show beside the list.</summary>
    [ObservableProperty]
    public partial FlowInputViewModel? SelectedInput { get; set; }

    partial void OnSelectedInputChanged(FlowInputViewModel? value)
    {
        if (value is not null)
            _selectedInputAt = Inputs.IndexOf(value);
        SayInputs();
    }

    public PanelWindowViewModel? OpenInputs()
    {
        if (OpenFlowWindow(InputsRow) is not { } window)
            return null;
        InputTip = null;
        SelectedInput = Inputs.FirstOrDefault(i => i.HasError) ?? Inputs.FirstOrDefault();
        SayInputs();
        return window;
    }

    public PanelWindowViewModel? OpenOutputs()
    {
        if (OpenFlowWindow(OutputsRow) is not { } window)
            return null;
        OutputTip = null;
        SayOutputs();
        return window;
    }

    private PanelWindowViewModel? OpenFlowWindow(PanelRowViewModel row)
    {
        if (Window is not null || Mode != InspectorMode.Flow || Flow is not { } flow || !_canvas.BeginWindow())
            return null;
        _flowWindow = row;
        _libraryNote = "";
        return Window = new(_canvas, row.Glyph, row.Title, flow.Name, () => true, () => false, _ =>
        {
            Window = null;
            _flowWindow = null;
        });
    }

    private void LoadInputRows(Flow flow)
    {
        var library = _session.Current.Library;
        foreach (var row in Inputs)
        {
            var input = flow.Inputs[row.Name];
            var kind = FlowInputViewModel.KindNames[row.KindIndex];
            row.Summary = input.Ask ? $"{kind}, asks" : DefaultWords(library, input) is { Length: > 0 } usual ? $"{kind} · {usual}" : kind;
        }
        InputsRow.Show(HasInputs ? string.Join(" · ", flow.Inputs.Values.Select(i => Describe(library, i))) : "None", !HasInputs, ProblemsFrom($"flows.{flow.Id}.", "inputs"));
        if (SelectedInput is null || !Inputs.Contains(SelectedInput))
            SelectedInput = Inputs.Count == 0 ? null : Inputs[Math.Clamp(_selectedInputAt, 0, Inputs.Count - 1)]; // the one that took its place
        SayInputs();
    }

    /// <summary>"How long: asks, 1 hour if nobody answers", "Headphones: Technics".</summary>
    private static string Describe(Library library, FlowInput input)
    {
        var usual = DefaultWords(library, input);
        return !input.Ask ? usual.Length == 0 ? input.Label : $"{input.Label}: {usual}"
            : $"{input.Label}: asks" + (input.OnTimeout == Prompts.UseDefault && usual.Length > 0 ? $", {usual} if nobody answers" : "");
    }

    /// <summary>The default as people read it: a device's name, an answer's words, or the text.</summary>
    private static string DefaultWords(Library library, FlowInput input) => input.Default.Length == 0 ? ""
        : input.Kind is { } kind ? LibraryDevices.NameOf(library, kind, input.Default)
        : input.Choices.Select(StepAnswers.Parse).FirstOrDefault(a => StepAnswers.Same(a.Value, input.Default))?.Text ?? input.Default;

    private void SayInputs()
    {
        if (_flowWindow != InputsRow || Window is not { } window)
            return;
        if (SelectedInput is not { } row || Flow is not { } flow || !flow.Inputs.TryGetValue(row.Name, out var input))
        {
            window.Say("Takes nothing from outside.", WithLibraryNote("Add an input to let another flow pick a device or a text when it runs this one, or to be asked when it runs."));
            return;
        }
        var usual = DefaultWords(_session.Current.Library, input);
        var time = RunWords.InFull(input.Timeout ?? Prompts.DefaultTimeout);
        if (!input.Ask)
        {
            window.Say(usual.Length == 0 ? $"Steps get no {input.Label}, unless what runs this flow gives one." : $"Steps get {usual} as “{input.Label}”, unless what runs this flow gives another one.",
                WithLibraryNote(""));
            return;
        }
        var asks = $"When this flow runs it asks for “{input.Label}”" + (input.IsText ? $" with {Count(input.Choices.Count, "answer")}" : "");
        var other = usual.Length == 0 ? "the default" : usual;
        window.Say(input.OnTimeout switch
        {
            Prompts.UseDefault => $"{asks}, and uses {other} if nobody answers for {time}.",
            Prompts.Stop => $"{asks}, and stops if nobody answers for {time}.",
            _ => asks + ".",
        }, WithLibraryNote(input.OnTimeout.Length > 0 ? "" : $"If nobody answers for {time}: it uses {other} when you started it, and stops when a schedule or an event did."));
    }

    private void SayOutputs()
    {
        if (_flowWindow == OutputsRow && Window is { } window)
            window.Say(HasOutputs ? $"Gives back {string.Join(", ", Outputs.Select(o => o.Name))}." : "Gives nothing back.", AddOutputHelp);
    }
}
