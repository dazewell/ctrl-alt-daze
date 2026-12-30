using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace CtrlAltDaze.Editor;

/// <summary>
/// <c>--choices-probe &lt;log&gt;</c> (with <c>--config samples/choices.yaml</c>, X-023): selects steps, opens their "If it fails"
/// window (D-194) and logs whether the choices show what the file says, and what Done, Cancel and Undo do. Only a real window can
/// tell: the view model had the right value while no button was checked. <c>scripts/tests/editor-choices.ps1</c> runs it in CI.
/// </summary>
public sealed partial class ShellWindow
{
    private async Task RunChoicesProbeAsync(string logPath)
    {
        using var log = new StreamWriter(logPath, append: false) { AutoFlush = true };
        var failed = false;
        // The log is closed by the time the window goes, and that can fail too.
        Application.Current.UnhandledException += (_, e) => File.AppendAllText(logPath + ".crash", $"crashed: {e.Message}{Environment.NewLine}{e.Exception}{Environment.NewLine}");
        // What a dispatcher callback throws ends the process without that event (a page's constructor, say): the script shows the last ones.
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            try
            {
                File.AppendAllText(logPath + ".thrown", $"thrown: {e.Exception.GetType().Name}: {e.Exception.Message}{Environment.NewLine}{new System.Diagnostics.StackTrace(1)}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // Another thread is writing.
            }
        };
        static Task Settle() => Task.Delay(TimeSpan.FromMilliseconds(700));

        void Check(string what, string group, int want)
        {
            var shown = Shown(group);
            var ok = shown == want.ToString(System.Globalization.CultureInfo.InvariantCulture);
            failed |= !ok;
            log.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: shows [{shown}], wanted [{want}]");
        }

        // The checked buttons of the visible group, by position: "" = none.
        string Shown(string group)
        {
            var buttons = Under<RadioButtons>(InspectorPaneControl).Where(b => b.ActualHeight > 0
                && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == group).ToList();
            if (buttons.Count != 1)
                return $"{buttons.Count} groups";
            var choices = Choices(buttons[0]);
            return choices.Count != 3 ? $"{choices.Count} choices"
                : string.Join(",", Enumerable.Range(0, 3).Where(i => choices[i] is { IsChecked: true, ActualHeight: > 0 }));
        }

        void Say(string what, bool ok)
        {
            failed |= !ok;
            log.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        }

        async Task Click(DependencyObject? inside, string name)
        {
            var button = Under<Button>(inside ?? throw new InvalidOperationException("No window is open: " + name)).First(b => b.Name == name && InView(b));
            new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button).Invoke();
            await Settle();
        }

        ToggleSwitch Switch(string name) => Under<ToggleSwitch>(InspectorPaneControl.OpenWindow!).First(t => t.Name == name && InView(t));

        // "If it fails" (D-191, D-194) in its window: the switch in view, and on or off; else the link of a step that ignores its failure.
        async Task CheckFails(string what, string want)
        {
            await Click(InspectorPaneControl, "FailRowButton");
            var window = InspectorPaneControl.OpenWindow ?? throw new InvalidOperationException("The window didn't open: " + what);
            var switches = Under<ToggleSwitch>(window).Where(t => t.Name == "StopSwitch" && InView(t)).ToList();
            var links = Under<HyperlinkButton>(window).Count(l => l.Name == "CountAsFailureLink" && InView(l));
            var shown = (switches.Count, links) switch
            {
                (1, 0) => switches[0].IsOn ? "on" : "off",
                (0, 1) => "ignored",
                (0, 0) => "nothing",
                _ => $"{switches.Count} switches and {links} links",
            };
            Say($"{what}: shows [{shown}], wanted [{want}]", shown == want);
            await Click(window, "CancelButton");
            Say($"{what}: closed", !InspectorPaneControl.HasWindow);
        }

        // <log>.<name>-dark.png and -light.png beside the log: CI keeps them, so a window can be looked at without a PC at hand.
        async Task Picture(string name)
        {
            DependencyObject? at = InspectorPaneControl.OpenWindow;
            while (at is not null and not ContentDialog)
                at = VisualTreeHelper.GetParent(at);
            if (at is ContentDialog dialog)
                await PictureOf(dialog, name);
        }

        async Task PictureOf(FrameworkElement dialog, string name)
        {
            var theme = dialog.RequestedTheme;
            foreach (var each in new[] { ElementTheme.Dark, ElementTheme.Light })
            {
                dialog.RequestedTheme = each;
                await Settle();
                var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
                await bitmap.RenderAsync(dialog);
                var pixels = await bitmap.GetPixelsAsync();
                using var file = new FileStream($"{logPath}.{name}-{each}.png".ToLowerInvariant(), FileMode.Create, FileAccess.ReadWrite);
                using var stream = file.AsRandomAccessStream();
                var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                    (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(pixels));
                await encoder.FlushAsync();
            }
            dialog.RequestedTheme = theme;
            await Settle();
        }

        async Task<InspectorViewModel> Open(string flow)
        {
            ViewModel.OpenFlow(flow);
            UpdatePages();
            await Settle();
            return ViewModel.Inspector ?? throw new InvalidOperationException("The flow didn't open: " + flow);
        }

        async Task Pick(string id)
        {
            ViewModel.Editor!.Select(id);
            await Settle();
        }

        try
        {
            (string Id, string Want)[] steps = [("anyway", "ignored"), ("skip", "off"), ("stop", "on"), ("long", "ignored"), ("chain", "nothing")];
            const string running = "If it's already running";
            await Settle();
            var panel = await Open("choices");

            foreach (var (id, want) in steps)
            {
                await Pick(id);
                await CheckFails(id, want);
            }

            ViewModel.Editor!.ClearSelection();
            await Settle();
            panel.OptionsRow.IsOpen = true;
            await Settle();
            Check("flow, Other options opened after", running, 2);
            panel = await Open("other");
            panel.OptionsRow.IsOpen = true;
            await Settle();
            Check("another flow", running, 1);
            await Pick("only");
            await CheckFails("another flow's step", "off");
            panel = await Open("choices");
            await Pick("anyway");
            await CheckFails("back in the first flow", "ignored");

            // Several steps: mixed shows none, the same setting shows it.
            ViewModel.Editor!.SelectOnly(["anyway", "long"]);
            await Settle();
            var box = Under<ComboBox>(InspectorPaneControl).FirstOrDefault(b => InView(b)
                && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == panel.ManyPolicyView.Name);
            var alike = box?.SelectedIndex == 2;
            failed |= !alike;
            log.WriteLine($"{(alike ? "ok  " : "FAIL")} two steps alike: shows [{box?.SelectedIndex}], wanted [2]");

            // A choice still writes, and only a choice does.
            var untouched = !ViewModel.Editor!.HasChanges;
            failed |= !untouched;
            log.WriteLine($"{(untouched ? "ok  " : "FAIL")} looking changed nothing");
            await Pick("stop");
            var before = ViewModel.Editor!.Flow;

            // The "Only if" window (D-195): a condition's settings show in it, though their template is the panel's.
            async Task AddCondition()
            {
                await Click(InspectorPaneControl, "OnlyIfRowButton");
                panel.StepConditions.Add(ConditionsViewModel.Search("plugged in")[0]);
                await Settle();
            }
            await AddCondition();
            var pickers = Under<ComboBox>(InspectorPaneControl.OpenWindow!).Where(InView).Select(b => $"{Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b)}={b.SelectedIndex}").ToList();
            Say($"a condition opens with its settings: [{string.Join(", ", pickers)}]", pickers.Count == 2 && pickers[1].EndsWith("=0", StringComparison.Ordinal));
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel took the condition back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo && !InspectorPaneControl.HasWindow);
            await AddCondition();
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say("Done kept the condition", ViewModel.Editor!.Flow?.FindNode("stop") is Core.Model.StepNode { OnlyIf.Count: 1 } && !InspectorPaneControl.HasWindow);
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took the condition back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);
            ViewModel.Editor!.ClearSelection();
            await Settle();
            await Click(InspectorPaneControl, "FlowOnlyIfRowButton");
            Say("the flow's conditions open", InspectorPaneControl.OpenWindow?.ViewModel.Title == "Only run if");

            // Enter in a time box takes what is typed (X-025).
            panel.FlowConditions.Add(ConditionsViewModel.Search("nobody used").First(i => i.Step == "pc.idle"));
            await Settle();
            var time = Under<TextBox>(InspectorPaneControl.OpenWindow!).First(b => InView(b) && b.DataContext is ParamFieldViewModel { ShowsTimeBox: true });
            time.Focus(FocusState.Programmatic);
            time.Text = "7m";
            var took = InspectorPaneControl.TakeTyped();
            await Settle();
            var idle = ViewModel.Editor!.Flow is { OnlyIf: [var first, ..] } ? first.With.GetValueOrDefault("for") as Core.Model.ScalarParam : null;
            Say($"Enter took what was typed: [{idle?.Text}]", took && idle?.Text == "7m" && InspectorPaneControl.HasWindow);
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");

            // "A way to start" (D-194): the tiles, what one picks, a box with the focus as Done is pressed, the row, Remove.
            static string NameOf(DependencyObject o) => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(o);
            async Task Press(DependencyObject inside, string startOfName)
            {
                var button = Under<Button>(inside).First(b => InView(b) && NameOf(b).StartsWith(startOfName, StringComparison.Ordinal));
                new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button).Invoke();
                await Settle();
            }
            string Boxes() => string.Join(", ", Under<ComboBox>(InspectorPaneControl.OpenWindow!).Where(InView).Select(b => $"{NameOf(b)}={b.SelectedIndex}"));
            await Click(InspectorPaneControl, "AddStartButton");
            var tiles = Under<Button>(InspectorPaneControl.OpenWindow!).Count(b => InView(b) && b.Tag is StartChoice);
            Say($"the gallery shows {tiles} tiles and no Done", tiles == StartGallery.Groups.Sum(g => g.Choices.Count) && !Under<Button>(InspectorPaneControl.OpenWindow!).Any(b => b.Name == "DoneButton" && InView(b)));
            await Press(InspectorPaneControl.OpenWindow!, "Every so often");
            Say($"a schedule's settings: [{Boxes()}]", Boxes() == "Starts=1, Unit=1, If the PC was off or asleep at that time=0" && ViewModel.Editor!.Flow?.Triggers.Count == 1);
            await Click(InspectorPaneControl.OpenWindow, "BackButton");
            Say("Back took it out", Equals(ViewModel.Editor!.Flow, before));
            await Press(InspectorPaneControl.OpenWindow!, "A device connects");
            var what = WhenThisRuns.EventChoices.ToList().FindIndex(c => c.Name == "device.added");
            Say($"an event's settings: [{Boxes()}]", Boxes() == $"Starts=3, What happens={what}");
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel added no way to start", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo && !InspectorPaneControl.HasWindow);
            await Click(InspectorPaneControl, "AddStartButton");
            await Press(InspectorPaneControl.OpenWindow!, "A device connects");
            var deviceBox = Under<TextBox>(InspectorPaneControl.OpenWindow!).First(b => b.Name == "DeviceBox" && InView(b));
            deviceBox.Focus(FocusState.Programmatic);
            deviceBox.Text = "Xbox";
            Under<Button>(InspectorPaneControl.OpenWindow!).First(b => b.Name == "DoneButton").Focus(FocusState.Programmatic);
            await Settle();
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say($"Done added it: [{panel.StartRows.FirstOrDefault()?.Title}]", panel.StartRows is [{ Title: "When 'Xbox' is connected" }]);
            await Press(InspectorPaneControl, "When 'Xbox' is connected");
            Say($"its row opens it: [{InspectorPaneControl.OpenWindow?.ViewModel.Title}] [{Boxes()}]", Boxes() == $"Starts=3, What happens={what}");
            await Click(InspectorPaneControl.OpenWindow, "RemoveButton");
            Say("Remove closed the window", !InspectorPaneControl.HasWindow && panel.StartRows.Count == 0);
            ViewModel.Editor!.Undo();
            ViewModel.Editor!.Undo();
            await Settle();
            Say("two Undos: as it was", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            // The table of answers (D-197), in its three windows: what is typed counts on Done, a move is one Undo, Cancel takes all back.
            TextBox Box(string name, int at = 0) => Under<TextBox>(InspectorPaneControl.OpenWindow!).Where(b => b.Name == name && InView(b)).ElementAt(at);
            string Words(string name) => string.Join(", ", Under<TextBox>(InspectorPaneControl.OpenWindow!).Where(b => b.Name == name && InView(b)).Select(b => b.Text));
            async Task Type(TextBox box, string text)
            {
                box.Focus(FocusState.Programmatic);
                box.Text = text;
                var typed = InspectorPaneControl.TakeTyped();
                await Settle();
                Say($"Enter took [{text}]", typed && InspectorPaneControl.HasWindow);
            }
            panel = await Open("asks");
            before = ViewModel.Editor!.Flow;
            await Pick("ask");
            Say($"a step that asks has the row: [{panel.AnswersRow.Value}]", panel.HasAnswers);
            await Click(InspectorPaneControl, "AnswersRowButton");
            Say($"the answers: [{Words("WordsBox")}] give [{Words("GivesBox")}]", Words("WordsBox") == "1 hour, 2 hours, Not today" && Words("GivesBox") == "1h, 2h, ");
            await Picture("answers");
            var runs = Under<DropDownButton>(InspectorPaneControl.OpenWindow!).Count(b => b.Name == "RunsButton" && InView(b));
            Say($"{runs} of them say what they run", runs == 3);
            await Type(Box("WordsBox", 1), "Two hours");
            panel.Answers.Move(panel.Answers.Rows[2], -2);
            await Settle();
            Say($"moved: [{Words("WordsBox")}]", Words("WordsBox") == "Not today, 1 hour, Two hours");
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel took the answers back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);
            await Click(InspectorPaneControl, "AnswersRowButton");
            await Click(InspectorPaneControl.OpenWindow, "AddAnswerButton");
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) as TextBox;
            Say($"a new answer has the focus: [{focused?.Name}] [{Words("WordsBox")}]", focused == Box("WordsBox", 3));
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say($"Done kept it: [{panel.AnswersRow.Value}]", panel.Answers.Rows.Count == 4 && !InspectorPaneControl.HasWindow);
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took it back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            ViewModel.Editor!.ClearSelection();
            await Settle();
            await Click(InspectorPaneControl, "InputsRowButton");
            Say($"an input's settings: [{Words("NameBox")}] [{Words("WordsBox")}] [{Boxes()}]", Words("NameBox") == "How long" && Words("WordsBox") == "1 hour, 2 hours" && Boxes().Contains("=0", StringComparison.Ordinal));
            await Picture("inputs");
            await Type(Box("NameBox"), "For how long");
            await Click(InspectorPaneControl.OpenWindow, "AddInputButton");
            Say($"a second input is the one shown: [{Words("NameBox")}]", panel.Inputs.Count == 2 && panel.SelectedInput == panel.Inputs[1] && Words("NameBox") == panel.Inputs[1].Label);
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel took the inputs back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);
            await Click(InspectorPaneControl, "InputsRowButton");
            Box("GivesBox", 1).Focus(FocusState.Programmatic);
            Box("GivesBox", 1).Text = "3h";
            await InspectorPaneControl.KeepWindowAsync();
            await Settle();
            Say("what was typed last is kept", ViewModel.Editor!.Flow?.Inputs["long"].Choices is [_, var second] && second.EndsWith("3h", StringComparison.Ordinal));
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took the input back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            await Click(InspectorPaneControl, "OutputsRowButton");
            Say($"the values: [{Words("OutputNameBox")}] = [{Words("GivesBox")}]", Words("OutputNameBox") == "picked" && Words("GivesBox") == "{Ask: Answer}");
            await Picture("values");
            await Type(Box("OutputNameBox"), "chosen");
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel took the name back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);
            await Click(InspectorPaneControl, "OutputsRowButton");
            await Click(InspectorPaneControl.OpenWindow, "AddOutputButton");
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say($"Done kept a second value: [{panel.OutputsRow.Value}]", ViewModel.Editor!.Flow?.Outputs.Count == 2);
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took the value back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            // Rows dragged in the side panel (D-200): they change places on letting go, as one Undo; Escape's way changes nothing.
            panel = await Open("menu");
            before = ViewModel.Editor!.Flow;
            foreach (var step in new[] { "show", "keys" })
            {
                await Pick(step);
                List<Button> Handles() => [.. Under<Button>(InspectorPaneControl).Where(b => b.Name == "MoveButton" && InView(b))];
                string Order() => string.Join(", ", Handles().Select(b => ((IMovableRow)b.Tag).Label));
                async Task Drag(int row, int places, bool keep)
                {
                    var handles = Handles();
                    var height = handles[1].TransformToVisual(handles[0]).TransformPoint(default).Y;
                    var drag = Inspector.RowDrag.Of(handles[row]) ?? throw new InvalidOperationException("The handle doesn't drag");
                    Say($"{step}: row {row + 1} can be dragged", drag.Begin());
                    drag.To(places * height);
                    if (keep)
                        await PictureOf(InspectorPaneControl, "drag-" + step);
                    drag.End(keep);
                    await Settle();
                }
                var was = Order();
                var names = was.Split(", ");
                Say($"{step}: its rows have handles: [{was}]", names.Length == 3);
                await Drag(2, -2, keep: false);
                Say($"{step}: a drag given up changes nothing: [{Order()}]", Order() == was && Equals(ViewModel.Editor!.Flow, before));
                await Drag(2, -2, keep: true);
                var wanted = $"{names[2]}, {names[0]}, {names[1]}";
                Say($"{step}: the last row dragged to the top: [{Order()}]", Order() == wanted && !Equals(ViewModel.Editor!.Flow, before));
                var button = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) as Button;
                Say($"{step}: the focus went along: [{(button?.Tag as IMovableRow)?.Label}]", button is { Name: "MoveButton", Tag: IMovableRow { Index: 0 } });
                Say($"{step}: no row is left out of place", Handles().Select(b => b.TransformToVisual(InspectorPaneControl).TransformPoint(default).Y).ToList() is var tops && tops.SequenceEqual(tops.Order()));
                ViewModel.Editor!.Undo();
                await Settle();
                Say($"{step}: one Undo put it back: [{Order()}]", Order() == was && Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);
                if (step == "keys")
                {
                    var after = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) as FrameworkElement;
                    Say($"keys: Undo leaves the focus on a handle: [{after?.Name}]", after is Button { Name: "MoveButton" });
                    Say("keys: Undo opens no list over the rows", !Under<AutoSuggestBox>(InspectorPaneControl).Any(b => b.IsSuggestionListOpen));
                }
            }

            // "Run flow" (D-198): a choice shows only its settings and gives them back, both rows open it, Cancel and one Undo.
            panel = await Open("calls");
            before = ViewModel.Editor!.Flow;
            await Pick("each");
            string Chosen() => string.Join(",", Under<RadioButton>(InspectorPaneControl.OpenWindow!).Where(b => InView(b) && b.IsChecked == true).Select(b => b.Name));
            string Settings() => string.Join(", ", Under<FrameworkElement>(InspectorPaneControl.OpenWindow!).Where(b => b is TextBox or ComboBox or NumberBox or ToggleSwitch).Where(InView)
                .Select(NameOf).Where(n => panel.OftenFields.Any(f => f.AutomationName == n)).Distinct());
            async Task Choose(string name)
            {
                Under<RadioButton>(InspectorPaneControl.OpenWindow!).First(b => b.Name == name).IsChecked = true;
                await Settle();
            }
            Say($"the rows: [{panel.OftenRow.Value}] [{panel.NeedsRow.Value}]", panel.OftenRow.Value == "For each of 2 items" && panel.NeedsRow.Value == "Program: the item");
            await Click(InspectorPaneControl, "OftenRowButton");
            Say($"How often: [{Chosen()}] [{Settings()}]", Chosen() == "EachChoice" && Settings() == "For each, Stop before the end, Wait between");
            await Picture("run-flow");
            await Choose("LaterChoice");
            Say($"Later: [{Chosen()}] [{Settings()}] [{InspectorPaneControl.OpenWindow?.ViewModel.Sentence}]", Chosen() == "LaterChoice" && Settings() == "After, Warn a minute before"
                && ViewModel.Editor!.Flow?.FindNode("each") is Core.Model.StepNode late && !late.With.ContainsKey("forEach"));
            await Picture("run-flow-later");
            await Choose("EachChoice");
            Say("choosing back takes it back", Equals(ViewModel.Editor!.Flow, before));
            await Choose("RepeatChoice");
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel took the choice back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo && !InspectorPaneControl.HasWindow);
            await Click(InspectorPaneControl, "NeedsRowButton");
            focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) as TextBox;
            Say($"What it needs has the focus: [{(focused is null ? "" : NameOf(focused))}]", focused is not null && NameOf(focused) == "Program");
            await Picture("run-flow-needs");
            focused!.Text = "steam"; // still being typed as Done is pressed
            Under<Button>(InspectorPaneControl.OpenWindow!).First(b => b.Name == "DoneButton").Focus(FocusState.Programmatic);
            await Settle();
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say($"Done kept the input: [{panel.NeedsRow.Value}]", panel.NeedsRow.Value == "Program: steam" && !InspectorPaneControl.HasWindow);
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took the input back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            // "Open larger" (D-198): a look changes nothing, a value goes in at the caret, on the second line too.
            async Task Larger()
            {
                var link = Under<HyperlinkButton>(InspectorPaneControl).First(b => InView(b) && NameOf(b) == "Open Text larger");
                new Microsoft.UI.Xaml.Automation.Peers.HyperlinkButtonAutomationPeer(link).Invoke();
                await Settle();
            }
            await Pick("text");
            await Larger();
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say("a look at the text changes nothing", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo && !InspectorPaneControl.HasWindow);
            await Larger();
            var large = Box("Box");
            large.Focus(FocusState.Programmatic);
            var word = large.Text.IndexOf("line", large.Text.IndexOf("Second", StringComparison.Ordinal), StringComparison.Ordinal);
            large.Select(word, "line".Length);
            await Settle();
            await Press(InspectorPaneControl.OpenWindow!, "Answer");
            var stored = (ViewModel.Editor!.Flow?.FindNode("text") as Core.Model.StepNode)?.With.GetValueOrDefault("text") as Core.Model.ScalarParam;
            Say($"a value goes in at the caret: [{stored?.Text.ReplaceLineEndings("|")}], then [{large.SelectionStart}]", stored?.Text == "First line\nSecond {ask.answer}" && large.SelectionStart == large.Text.Length
                && ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot), large));
            Say($"nothing is said about failures: [{InspectorPaneControl.OpenWindow?.ViewModel.Sentence}]", InspectorPaneControl.OpenWindow?.ViewModel.HasSentence == false);
            await Picture("text");
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took the value back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            panel = await Open("choices");
            before = ViewModel.Editor!.Flow;
            await Pick("stop");

            async Task Change()
            {
                await Click(InspectorPaneControl, "FailRowButton");
                Switch("StopSwitch").IsOn = false;
                Switch("KeepTryingSwitch").IsOn = true;
                await Settle();
            }
            bool Changed() => ViewModel.Editor!.Flow?.FindNode("stop") is Core.Model.StepNode { OnFailure: Core.Model.FailurePolicy.Skip, RetryFor.TotalSeconds: 60 };

            string Holds() => ViewModel.Editor!.Flow?.FindNode("stop") is Core.Model.StepNode s ? $"[{s.OnFailure}, for {s.RetryFor}]" : "[no step]";

            await Change();
            Say($"a window's edits show at once: {Holds()}", Changed());
            var root = Content.XamlRoot;
            var done = Under<Button>(InspectorPaneControl.OpenWindow!).First(b => b.Name == "DoneButton");
            var at = done.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, done.ActualWidth, done.ActualHeight));
            Say($"Done is in view: {at} in {root.Size}", at.Bottom < root.Size.Height && at.Right < root.Size.Width && at.Top > 0);
            await Click(InspectorPaneControl.OpenWindow, "CancelButton");
            Say("Cancel took them back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.HasChanges && !ViewModel.Editor!.CanUndo);

            await Change();
            await Click(InspectorPaneControl.OpenWindow, "DoneButton");
            Say($"Done kept them: {Holds()}", Changed() && ViewModel.Editor!.HasChanges && !InspectorPaneControl.HasWindow);
            ViewModel.Editor!.Undo();
            await Settle();
            Say("one Undo took them back", Equals(ViewModel.Editor!.Flow, before) && !ViewModel.Editor!.CanUndo);

            await Change();
            await InspectorPaneControl.KeepWindowAsync(); // what closing the app does
            Say($"closing the app kept them: {Holds()}", Changed() && !InspectorPaneControl.HasWindow);

            // "Don't save" as a person presses it; the script checks that the process then ends well (X-024).
            var leaving = ConfirmLosingChangesAsync();
            await Settle();
            var question = VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
            await Click(question, "SecondaryButton");
            Say("Don't save lets the app close", leaving.IsCompletedSuccessfully && leaving.Result);
            log.WriteLine(failed ? "failed" : "done");
        }
        catch (Exception ex)
        {
            failed = true;
            log.WriteLine("failed: " + ex);
        }
        if (failed)
            Environment.ExitCode = 1;
        CloseNow();
    }

    /// <summary>Laid out, and nothing around it is collapsed: a control that was shown once keeps its ActualHeight after it is hidden.</summary>
    private static bool InView(FrameworkElement element)
    {
        for (DependencyObject? at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: Visibility.Collapsed })
                return false;
        }
        return element.ActualHeight > 0;
    }

    /// <summary>The buttons that are really in the window, in the group's order.</summary>
    private static List<RadioButton> Choices(RadioButtons group)
    {
        var made = Under<RadioButton>(group).ToHashSet();
        return [.. group.Items.OfType<RadioButton>().Where(made.Contains)];
    }

    private static IEnumerable<T> Under<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
                yield return found;
            foreach (var inner in Under<T>(child))
                yield return inner;
        }
    }
}
