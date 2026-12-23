using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace CtrlAltDaze.Editor;

/// <summary>
/// <c>--choices-probe &lt;log&gt;</c> (with <c>--config samples/choices.yaml</c>, X-023): selects steps with More open and
/// closed and logs whether the panel's radio choices show what the file says. Only a real window can tell: the view
/// model had the right value while no button was checked. <c>scripts/tests/editor-choices.ps1</c> runs it in CI.
/// </summary>
public sealed partial class ShellWindow
{
    private async Task RunChoicesProbeAsync(string logPath)
    {
        using var log = new StreamWriter(logPath, append: false) { AutoFlush = true };
        var failed = false;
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
            (string Id, int Want)[] steps = [("anyway", 2), ("skip", 1), ("stop", 0), ("long", 2)];
            const string fails = "If it fails";
            const string running = "If it's already running";
            await Settle();
            var panel = await Open("choices");

            // Each step seen for the first time behind a closed More, which is then opened (Dmitriy's case).
            foreach (var (id, want) in steps)
            {
                panel.StepMoreOpen = false;
                await Pick(id);
                panel.StepMoreOpen = true;
                await Settle();
                Check($"{id}, More opened after", fails, want);
            }
            foreach (var (id, want) in steps.Reverse())
            {
                await Pick(id);
                Check($"{id}, More already open", fails, want);
            }
            // Scrolled away and back: a list that lets go of what is off screen loses the choice.
            var scroller = Under<ScrollViewer>(InspectorPaneControl).First();
            scroller.ChangeView(null, scroller.ScrollableHeight, null, true);
            await Settle();
            scroller.ChangeView(null, 0, null, true);
            await Settle();
            Check("anyway, scrolled away and back", fails, 2);

            ViewModel.Editor!.ClearSelection();
            await Settle();
            panel.FlowMoreOpen = true;
            await Settle();
            Check("flow, More opened after", running, 2);
            panel = await Open("other");
            panel.FlowMoreOpen = true;
            await Settle();
            Check("another flow", running, 1);
            await Pick("only");
            panel.StepMoreOpen = true;
            await Settle();
            Check("another flow's step", fails, 1);
            panel = await Open("choices");
            await Pick("anyway");
            panel.StepMoreOpen = true;
            await Settle();
            Check("back in the first flow", fails, 2);

            // Several steps: mixed shows none, the same setting shows it.
            ViewModel.Editor!.SelectOnly(["anyway", "long"]);
            await Settle();
            Check("two steps alike", panel.ManyPolicyView.Name, 2);

            // A choice still writes, and only a choice does.
            var untouched = !ViewModel.Editor!.HasChanges;
            failed |= !untouched;
            log.WriteLine($"{(untouched ? "ok  " : "FAIL")} looking changed nothing");
            await Pick("stop");
            var group = Under<RadioButtons>(InspectorPaneControl).First(b => b.ActualHeight > 0);
            Choices(group)[1].IsChecked = true;
            await Settle();
            Check("stop, after choosing Skip", fails, 1);
            var wrote = ViewModel.Editor!.HasChanges && ViewModel.Editor!.Flow?.FindNode("stop")?.OnFailure == Core.Model.FailurePolicy.Skip;
            failed |= !wrote;
            log.WriteLine($"{(wrote ? "ok  " : "FAIL")} the choice reached the step");
            ViewModel.Editor!.Discard(); // nothing left to ask about on close
            log.WriteLine(failed ? "failed" : "done");
        }
        catch (Exception ex)
        {
            failed = true;
            log.WriteLine("failed: " + ex);
        }
        if (failed)
            Environment.ExitCode = 1;
        Close();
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
