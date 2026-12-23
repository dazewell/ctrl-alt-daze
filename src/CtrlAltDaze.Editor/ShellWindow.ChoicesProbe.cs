using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace CtrlAltDaze.Editor;

/// <summary>
/// <c>--choices-probe &lt;log&gt;</c> (with <c>--config samples/choices.yaml</c>, X-023): selects steps with More open and
/// closed and logs whether the panel's choices show what the file says. Only a real window can tell: the view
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

        // "If it fails" (D-191): the switch in view, and on or off; else the link of a step that ignores its failure.
        void CheckFails(string what, string want)
        {
            var switches = Under<ToggleSwitch>(InspectorPaneControl).Where(t => t.Name == "StopSwitch" && InView(t)).ToList();
            var links = Under<HyperlinkButton>(InspectorPaneControl).Count(l => l.Name == "CountAsFailureLink" && InView(l));
            var shown = (switches.Count, links) switch
            {
                (1, 0) => switches[0].IsOn ? "on" : "off",
                (0, 1) => "ignored",
                (0, 0) => "nothing",
                _ => $"{switches.Count} switches and {links} links",
            };
            var ok = shown == want;
            failed |= !ok;
            log.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: shows [{shown}], wanted [{want}]");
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

            // Each step seen for the first time behind a closed More, which is then opened (Dmitriy's case).
            foreach (var (id, want) in steps)
            {
                panel.StepMoreOpen = false;
                await Pick(id);
                panel.StepMoreOpen = true;
                await Settle();
                CheckFails($"{id}, More opened after", want);
            }
            foreach (var (id, want) in steps.Reverse())
            {
                await Pick(id);
                CheckFails($"{id}, More already open", want);
            }
            // Scrolled away and back: a list that lets go of what is off screen loses the choice.
            var scroller = Under<ScrollViewer>(InspectorPaneControl).First();
            scroller.ChangeView(null, scroller.ScrollableHeight, null, true);
            await Settle();
            scroller.ChangeView(null, 0, null, true);
            await Settle();
            CheckFails("anyway, scrolled away and back", "ignored");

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
            CheckFails("another flow's step", "off");
            panel = await Open("choices");
            await Pick("anyway");
            panel.StepMoreOpen = true;
            await Settle();
            CheckFails("back in the first flow", "ignored");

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
            Under<ToggleSwitch>(InspectorPaneControl).First(t => t.Name == "StopSwitch" && InView(t)).IsOn = false;
            await Settle();
            CheckFails("stop, after turning it off", "off");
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
