# Panel windows (M32, D-194): what is tricky opens in a window

All windows are built (T32.1 to T32.6): what they do is in UX §5.4, how in ARCHITECTURE (Editor, "Windows of the panel").
This is what the next window needs.

**Rule:** the panel says it, a window changes it. A setting stays in the panel if it is one control. A list, or settings
that only make sense together, is one row (name + its value in words) that opens a window.

## Panel
- Several steps selected (D-084) keep today's inline controls.

## The window
- Two columns that become one: `ColumnsPanel`. Rows with columns: `RowPanel`. A page that leads to another, or a Done of its own: `PanelWindowViewModel.Show`, `HasDone`, `IsReady`, `Finish`.
- Implement `IPanelPage`; open it with `InspectorPane.OpenLater`. Extra actions (Remove, Test, Open that flow) go in `Extra`, left of the footer.
- When a step is added, the window's own step stays selected.
- What a window changes outside the flow ("From Windows" adding to the Library) happens on Done or is said not to be undone by Cancel.

## Every window
- VM logic in `CtrlAltDaze.Editor.ViewModels` with tests; XAML in `src/CtrlAltDaze.Editor/Inspector/Windows/`, not in InspectorPane.xaml. Remove the inline controls the window replaces.
- `XamlAccessibilityTests`, `XamlButtonSizingTests` cover the new files; the CI probe (`ShellWindow.ChoicesProbe.cs`, `scripts/tests/editor-choices.ps1`) opens the window, changes one thing, checks Done, Cancel and one Undo.
- Dialogs show through `ShowThemedAsync` (X-027). Look at it on ZenBoo in dark, light and after a switch between them; never run power steps.
- Text follows UX §5.7: never "node", "DAG", "OSD", "trigger", "modal".
