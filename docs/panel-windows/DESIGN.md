# Panel windows (M32, D-194): what is tricky opens in a window

Spec of what is still open; each task moves what it built into UX §5.4 / ARCHITECTURE and cuts it here. Drawings are
sketches: use the app's own styles and existing strings where they differ. No config or run change anywhere in M32.

**Rule:** the panel says it, a window changes it. A setting stays in the panel if it is one control. A list, or settings
that only make sense together, is one row (name + its value in words) that opens a window.

## Panel (`panels.png`)
- Built. See UX §5.4.
- Several steps selected (D-084) keep today's inline controls.

## The window
Built (T32.1 to T32.5): the shell, one Undo, Esc, closing the app, "If it fails", "Only if", "A way to start", "Answers", "Inputs", "Values it gives back", "Run flow", "Open larger". See UX §5.4 and ARCHITECTURE (Editor, "Windows of the panel"). For the next windows:
- Two columns that become one: `ColumnsPanel`. Rows with columns: `RowPanel`. A page that leads to another, or a Done of its own: `PanelWindowViewModel.Show`, `HasDone`, `IsReady`, `Finish`.
- Implement `IPanelPage`; open it with `InspectorPane.OpenLater`. Extra actions (Remove, Test, Open that flow) go in `Extra`, left of the footer.
- When a step is added, the window's own step stays selected.
- What a window changes outside the flow ("From Windows" adding to the Library) happens on Done or is said not to be undone by Cancel.

## Every task
- VM logic in `CtrlAltDaze.Editor.ViewModels` with tests; XAML in `src/CtrlAltDaze.Editor/Inspector/Windows/`, not in InspectorPane.xaml. Remove the inline controls the window replaces.
- `XamlAccessibilityTests`, `XamlButtonSizingTests` cover the new files; the CI probe (`ShellWindow.ChoicesProbe.cs`, `scripts/tests/editor-choices.ps1`) opens the window, changes one thing, checks Done, Cancel and one Undo.
- Look at it on ZenBoo in dark and light; never run power steps.
- Text follows UX §5.7: never "node", "DAG", "OSD", "trigger", "modal".
