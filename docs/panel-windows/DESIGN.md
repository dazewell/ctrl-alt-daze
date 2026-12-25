# Panel windows (M32, D-194): what is tricky opens in a window

Spec of what is still open; each task moves what it built into UX §5.4 / ARCHITECTURE and cuts it here. Drawings are
sketches: use the app's own styles and existing strings where they differ. No config or run change anywhere in M32.

**Rule:** the panel says it, a window changes it. A setting stays in the panel if it is one control. A list, or settings
that only make sense together, is one row (name + its value in words) that opens a window.

## Panel (`panels.png`)
- "More" goes from the flow panel too. Rows in a fixed order, always there, so nothing jumps (D-141) and every feature has a visible name:
  - Step (built, except its own rows): its settings · [Answers / How often + What it needs] · Until · Only if · If it fails · Connections · Values it gives.
  - Flow: **Starts when** (one row per shortcut, schedule, event + "Add a way to start") · **Only run if** (built) · **Inputs** · **Values it gives back** · **Other options** (desktop shortcut, already running, pop-up).
- Rows are `PanelRowViewModel` + `PanelRowTemplate`. E76C right = opens a window; E70D down = opens in place (Other options: single controls).
- Several steps selected (D-084) keep today's inline controls.

## The window
Built (T32.1, T32.2): the shell, one Undo, Esc, closing the app, "If it fails", "Only if". See UX §5.4 and ARCHITECTURE (Editor, "Windows of the panel"). For the next windows:
- Implement `IPanelPage`; open it like `InspectorPane.OnOpenIfItFails`. Extra actions (Remove, Test, Open that flow) go in `Extra`, left of the footer.
- When a step is added, the window's own step stays selected.
- What a window changes outside the flow ("From Windows" adding to the Library) happens on Done or is said not to be undone by Cancel.

## Windows
### A way to start (`start-gallery.png`, `start-form.png`)
- Gallery: tiles by group (Time · You · This PC · Around it · More) and a search over names and `WhenThisRuns` sentences. Every event in `TriggerText.Events` is reachable; one without a tile lands in More (test).
- A pick goes to the settings in the same window with Back; Done adds it. Opening an existing row goes straight to the settings (a wizard only the first time).
- Settings per kind as today, two columns, "Next: …", "If the PC was off or asleep", the Only if list (`ConditionsPage`'s, with Check now and the clash warnings; then `ConditionsTemplate` in InspectorPane goes), Test, Remove. A shortcut's settings are the recorder and its conflict note.
- "Test this trigger" runs the *saved* flow today: keep that, and say so while there are unsaved changes.

### Answers (`answers.png`)
- Table: drag handle (and Alt+Up/Down) · What you see · What later steps get (empty = the words) · What it runs · remove. D-173 unchanged. Yes/No, devices and flows show only "What it runs". "Use a list from an earlier step".
- "How it will look": a plain picture of the pop-up's buttons; no focus stop.

### Inputs, Values it gives back (`inputs.png`)
- List left, details right (stacked when narrow). A text input's answers use the same table control as Answers without "What it runs"; the free-text "1 hour = 1h" box goes. The file format stays (D-176).
- Removing a used input or changing its kind keeps #61.

### Run flow (`run-flow.png`)
- Panel: Flow picker, "Wait for it to finish", then rows **How often** and **What it needs**; both open this window at that part.
- **How often:** Once · For each item · Again and again · Later, derived from the config, not stored. A choice shows only its settings; switching keeps the others' values until Done, then clears what doesn't apply. A config that combines them (e.g. later + for each) opens on the main one and shows the rest: never drop a setting that the person didn't touch.
- What it needs: input · value. "Open that flow" = Done, then opens it.

### Long text (`text.png`)
- "Open larger" on multi-line settings (script, body, message, prompt). Editor left, the values list (`D-171`) beside it; a click inserts at the caret. Examples and "Open in editor" move here too.

## Every task
- VM logic in `CtrlAltDaze.Editor.ViewModels` with tests; XAML in `src/CtrlAltDaze.Editor/Inspector/Windows/`, not in InspectorPane.xaml. Remove the inline controls the window replaces.
- `XamlAccessibilityTests`, `XamlButtonSizingTests` cover the new files; the CI probe (`ShellWindow.ChoicesProbe.cs`, `scripts/tests/editor-choices.ps1`) opens the window, changes one thing, checks Done, Cancel and one Undo.
- Look at it on ZenBoo in dark and light; never run power steps.
- Text follows UX §5.7: never "node", "DAG", "OSD", "trigger", "modal".
