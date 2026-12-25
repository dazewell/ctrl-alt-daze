# Panel windows (M32, D-194): what is tricky opens in a window

Spec of what is still open; each task moves what it built into UX §5.4 / ARCHITECTURE and cuts it here. Drawings are
sketches: use the app's own styles and existing strings where they differ. No config or run change anywhere in M32.

**Rule:** the panel says it, a window changes it. A setting stays in the panel if it is one control. A list, or settings
that only make sense together, is one row (name + its value in words) that opens a window.

## Panel (`panels.png`)
- "More" goes. Rows in a fixed order, always there, so nothing jumps (D-141) and every feature has a visible name:
  - Step: its settings · [its own window rows: Answers / Until / How often + What it needs] · **Only if** · **If it fails** · **Connections** · **Values it gives**.
  - Flow: **Starts when** (one row per shortcut, schedule, event + "Add a way to start") · **Only run if** · **Inputs** · **Values it gives back** · **Other options** (desktop shortcut, already running, pop-up).
- Row: glyph, name, value (Caption, at most 2 lines), arrow. E76C right = opens a window; E70D down = opens in place (Connections, Values it gives,
  Other options: single controls or read only). At its default the row is in secondary text. A problem shows on the row (error glyph + sentence) and again in the window.
- Values come from `InspectorViewModel.Summaries.cs` split per row. "If it fails": "Stop the flow", "Keep trying for 2 min, then stop the flow".
- Several steps selected (D-084) keep today's inline controls.

## The window (one shell, all windows)
- A `ContentDialog` with its max-width resource raised: 760 DIP or the app window minus 48, body scrolls, buttons stay in view. Under 640 wide, columns stack.
  Must fit the smallest app window (640×420) and 225% text.
- Title = the row's name; right of it the step or flow it belongs to. Under it the **sentence**: what these settings do, live, a polite live region for Narrator.
- **Done** (accent) and **Cancel**. Extra actions (Remove, Test, Open that flow) on the left of the footer.
- **Edits are one Undo.** `FlowCanvasViewModel` gets an edit session: begin keeps the starting `Flow` (and layout when a step is added); `Edit` works as now, so
  validation, summaries and the canvas follow live, but pushes nothing; Done pushes one `UndoEntry` if something changed; Cancel puts the starting flow back and leaves undo, redo and
  "unsaved" as they were. Canvas Undo/Redo is off meanwhile; a text box's own Ctrl+Z works.
- **Selection must not move** while it is open: adding a step from a window selects nothing until Done, and then keeps the step whose window it was.
- Enter in a one-line box commits the box, not the window. **Esc** with no changes closes; with changes the footer asks "Discard changes?" · Discard · Keep editing. The Cancel button doesn't ask.
- **Never a second dialog** (it throws): pickers, step search and value lists are flyouts; confirmations are inline.
- **Closing the app:** `CloseOpenDialogsAsync` hides a dialog as its Cancel, which would lose the edits silently. An open edit session is kept as if Done, then the save question comes as usual.
- Flow locked by a run (`IsRunLocked`) or changed outside the editor while open: the window says so, its fields are off, only Close is offered; Cancel must not write an old flow over a newer one.
- What a window changes outside the flow (type defaults, "From Windows" adding to the Library) happens on Done or is said not to be undone by Cancel.
- On close, focus returns to the row. Open/close uses WinUI's own motion (D-097).

## Windows
### If it fails (`if-it-fails.png`): Timing + If it fails + "run…"
- **Keep trying** switch: off = one try. On: For up to (`retry.for`) · Wait between tries (`delay`) · At most (`count`, empty = any number). Both limits may be set: "whichever comes first" (D-188). Turning it off clears the
  fields only when a default doesn't set them; otherwise it writes 0. Turning it on with nothing set fills "for up to 1 min".
- One try can take up to (`timeout`, "No limit" kept).
- **Strip:** tries and pauses to scale, at most 8 blocks then "…", ends in what happens. It assumes every try takes its full time and says so. Hidden with no limit on a try. Pure function in the VM project, tested. Decorative for Narrator: the sentence says it.
- When it still fails: D-191 unchanged (Runs / Doesn't run, "Stop the flow if failed" only where it matters, "It counts as done." for old flows), then "Run something else instead" (= "If it fails, run…", step search in a flyout).
- `MayDoTwice` note (D-188) next to Keep trying. Per-field Default / Reset stays (D-080). "Use these for all…" becomes a check box "Also use this for all Connect steps", applied on Done with the same InfoBar and Undo.

### Only if (window: a list like the one in `start-form.png`)
- One list for a step, an event, a flow and Wait's Until (`ConditionsViewModel`, D-175: all true, 12 at most). Each condition is a sentence row; its settings open under it, one at a time.
- "Add a condition": `StepSearch` (D-184) with checks only.
- **Check now** asks each condition once through `Ops.TestStep` and shows "Now: yes / no / can't tell". Only on a click: a check may reach a phone or a server, and nothing polls (D-009). Off with a reason when the engine isn't running; a
  condition that uses an earlier step's value reads "Known when the flow runs".
- **Clashes:** pure `FlowClashes` in Core returns warnings (never errors) for a start + its conditions + the flow's own. First rules: stepping away with an idle time longer than Windows' own (about 4 min was seen on ZenBoo; find the
  documented value first) · a schedule whose days or time a Check time rules out · on battery + "plugged in" and the reverse · locked/unlocked + the opposite lock check · screens off/on likewise if a check exists. Shown under the condition with the fix as a link, and on the panel row.

### A way to start (`start-gallery.png`, `start-form.png`)
- Gallery: tiles by group (Time · You · This PC · Around it · More) and a search over names and `WhenThisRuns` sentences. Every event in `TriggerText.Events` is reachable; one without a tile lands in More (test).
- A pick goes to the settings in the same window with Back; Done adds it. Opening an existing row goes straight to the settings (a wizard only the first time).
- Settings per kind as today, two columns, "Next: …", "If the PC was off or asleep", the Only if list, Test, Remove. A shortcut's settings are the recorder and its conflict note.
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
