# UX

The design spec for the engine's tray/pop-up and the editor. Source: the designer pass of 2026-10-31 (plan §5).
Acceptance checklist in §5.9 gates T10.3.

Builds on OSD `SettingsWindow.xaml` (cards, InfoBar, HotkeyRecorder), `OsdWindow.xaml` (340 DIP, padding 16,
4-px grid, text-size growth) and the D-026 voice. User-facing text never says "node", "DAG" or "OSD".

## 5.1 Information architecture
- Engine (tray) owns hotkeys, tray menu, run pop-up and the YAML file; it works without the editor.
- Editor window: WinUI 3, Mica, TitleBar (page name as subtitle), NavigationView Left 200 wide, collapsible to a 48-wide icon strip.
  Pages: **Flows** (cards: glyph, name, shortcut, last result, On toggle, Run; a click on the card (not the toggle or Run) → flow editor with
  BreadcrumbBar "Flows › Connect Technics"; New flow: Blank / TV only / Audio → Headphones templates) ·
  **Library** (Pivot: Audio, Bluetooth, Bound devices, Displays, Android, Programs; settings cards with Test and "Used by 2
  flows", which lists the flows and opens one; layouts, Android, Bluetooth and bound devices Rename (layouts and Android: flows follow the new key; Bluetooth and bound: the shown name changes, the key stays); long names end in an ellipsis with the full text in a tooltip; every card has Replace ("Replace everywhere"), a list of what can take its place, and a bar with Undo after (programs: a path; a screen in a layout's Details: the connected screens, for every layout; D-193); a disabled Remove says why in its accessible name too (audio devices and programs have no Rename; programs have no Add by hand: they come from flows), a layout's
  Details list its screens; an Android card's Sequences panel adds, renames (steps follow), removes (off while used)
  sequences and edits each one's keys as chips in send order (× removes, Alt+Up/Down moves; an editable key box + "Add key"),
  and its Edit flyout changes the address and adb.exe path (D-078, D-156); Bound devices (D-116): "Bind devices" flyout (Bluetooth
  device, Audio device, Name), a card's Devices panel changes either side, Test checks both, and a Bluetooth or audio
  device that is a side can't be removed ("Part of Sony headphones. Remove that bound device first."); Audio, Bluetooth and
  Android: "Add by hand" flyout (D-123: Name + Bluetooth address / Network address, or audio "Name in Windows" + Direction;
  a hint line, an error line that keeps its space, Add; Enter adds; "Sony already has this address."); Programs add Open file location) · **Runs** (history + timeline) · footer **Settings** (start with Windows, pop-up, step defaults, Backup and restore card),
  **About** (version + Copy details, Updates: "Updates to follow" Stable / Release candidates (D-108, shots in `docs/update-channel/`: dark, light, high contrast, 225 % text), "Major updates" Ask me first / Install automatically / Don't offer them (D-170), status + Check for updates, and only while a major update waits its own card "Version 2.0.0 is out" with "What changes" (the release page) and "Install…" (confirm; the default button stays), Files: config, logs and app folders). Save errors: InfoBar on top of every page.
- Flow editor: an unsaved-changes dot (fixed slot, tooltip "Unsaved changes", D-141) + **Save** (accent, Ctrl+S) + **Cancel** beside the breadcrumb (D-047): edits are a
  draft until Save; Cancel asks "Discard n changes to <flow>?" (Discard / Keep editing) and throws them away (layout and view choices stay; its tooltip says so); leaving the flow (breadcrumb, nav pane, closing the window) with a draft
  asks "Save your changes to <flow>?" Save / Don't save / Cancel. **Flows** in the nav pane while a flow is open
  goes back to the list (after that prompt; Cancel stays in the flow). Run runs the saved version (its tooltip says so);
  Dry run and Test this step use what's on screen. Library and Settings keep autosaving (300 ms).
  CommandBar (Run, Dry run, Stop, Undo, Redo, Layout (§5.2), Canvas | Outline, Problems (n)) · left
  palette 240 (collapsible, search) · canvas · right inspector 320 (280–480). Nothing selected → inspector
  shows the flow's settings (no extra dialog).
- The Flows card's icon is the flow's own glyph, else its first step's (`FlowGlyph.CodeOf`, as in flow settings and
  the Runs list). A plain **Run** button on the card runs the saved version ("Stop" while that flow runs; off with #62,
  the reason in its tooltip and Narrator help text). Each card is one Tab stop that opens the flow (Enter/Space,
  Narrator "Open Connect Technics"), then its On switch and Run; its context menu has Open, Run and the desktop item
  (#66, D-070).
- Row layout (flows-list polish): grip | glyph tile | bold name over "shortcut · steps · last run" | problems | three fixed 28-DIP
  slots (not in tray menu, on desktop, used by) | On (96) | Run (80), spacing 4/8/12/16. Slots, switch and Run keep their
  columns on every row; empty slots stay empty and the grip only fades in on hover (opacity, 120 ms, no layout change). A coloured
  dot before the last-run text (green done, amber done with a problem, red didn't finish, accent running) always sits beside the
  words; a turned-off flow's name and glyph read quieter. Names are one line, trimmed with an ellipsis.
- **Back / Forward (D-095):** the mouse's back/forward buttons, a touchpad's back/forward gesture and Alt+Left / Alt+Right
  step through the pages and flows shown in this window (last 50), like a browser; a new place drops Forward. Leaving a flow
  with unsaved changes asks the usual Save / Don't save / Cancel (Cancel stays). Flows deleted since are skipped. There is
  no on-screen button. Alt+Left on a focused Flows card still moves it out of its group.
  **No hint of any kind** (popup, tip or tooltip) ever names Alt+Left / Alt+Right on any page: there is no on-screen
  Back/Forward control to hang one on and a keyboard user already pressed the keys. The accelerators are `Hidden` on the window root, or
  WinUI popped an "Alt+Left" tooltip over the focused element, Settings and About included.
- The nav pane collapses: the "Menu" item, first in the rail like the other items (Narrator: "Toggle navigation menu"; D-113), shrinks
  it to a 48-DIP icon strip whose items show their name as a tooltip; open or collapsed is remembered on this PC
  (D-068).
- **M13 fixes (F4):** the card's context menu (and Delete on a focused card) has **Delete** (D-076): the
  flow goes at once and an InfoBar on the Flows page says #67 with **Undo**, until another Delete, New flow, opening
  a flow, leaving the page or closing the editor. Off while another flow runs it, with #68 as a greyed line under it.
  Renaming a flow and saving gives it a new id made from the name (D-075); nothing on screen shows the id.
- **M13 fixes (F2):** the "Run flow" step's Flow setting is a picker of the other flows by icon and name
  (it stores the id), captions "Turned off" / "Needs fixing" (#29); a deleted target stays selected as its id with
  "Isn't there anymore" and #51 under it; with no other flow it says #69; empty, #9 says "Choose a flow.". The Steps
  panel lists it under **Flows**, and its card shows the called flow's name.

### Narrow windows (M22 F-005, F-014)

The editor window has a minimum size (640 × 420 DIP). Below 900 DIP wide the Steps pane hides on its own (the Steps
toggle keeps the user's choice), the Flows page margins and the left one of a flow's top shrink to 16 and the command bar wraps to three rows (search; sort and show;
Make this my order and Select); below 760 the inspector narrows to 240. Card captions trim with an ellipsis. The top of a flow's page puts the name on a row of its own when Run and More options would not fit beside it (narrow window, large text, long name). A flow row under 620 DIP drops its marks and the word beside its switch, so the
name keeps room. Dragging a Flows row shows
only the drop cues and the dimmed source row: no system ghost or "Move" label.

### No layout jumps (D-141)
Nothing the user is looking at moves unless they caused it and it has to. Status that comes and goes (a dirty dot, a
"Restart now" button, a "Make this my order" button, a run result) gets a slot that is always there: invisible and
disabled when off, or drawn over empty space (the run result bar sits over the canvas), never collapsed. Allowed:
(1) a section the user just opened or a row they just added, animated with the motion tokens (D-097); (2) a field's
own validation line, in a panel with `Motion.Animate` (it slides, never snaps); (3) a different page or mode (Run
becomes Stop while a run is on); (4) rare persistent bars that must be seen on top of every page (can't edit, couldn't
save, conflict, engine not running). Never: a status text or a button that shifts its neighbours, a list that jumps
when a bar appears (the Flows page panel animates), scroll position lost on update.

**No empty reserved gaps; join non-empty parts.** Inside one line of text ("Alt+Z · 4 steps · ● Done 2 h ago") a part
that is absent (no shortcut, no run, no dot, empty trigger) takes its separator and its gap with it: build every
" · " line with `Captions.Join`, and collapse an inline dot/icon that has no state (the text of that line is
changing anyway). The slot rule above is for standalone status and buttons, not for parts of a sentence.

- Shell polish (M22 batch 10): caption buttons follow the app theme; Tab from the canvas goes straight to the inspector (the title bar is no
  tab stop); the "<file> changed outside the editor" note names the real file and goes away on the next page change; a flow's On switch is named
  "Turn <flow> on/off"; at the minimum width the inspector is 240 wide and the card's shortcut/step text trims at 150 so the last-run text stays.

## 5.2 Canvas interaction
- **Layout is automatic until a step is placed by hand** (D-020, D-115): rows top to bottom (one per layer, D-189), or in
  Left to right columns with gaps 64 between columns, 16 between rows; a drag to empty canvas places by hand ("Arrange and drag anywhere" below). No
  coordinates in YAML.
- **Direct manipulation** (D-119, D-120; M21, not built yet): what you see while dragging is what you get. Dragged
  steps, their ports, lines, chips and arrowheads move together every frame, snapped to the 8-DIP grid, so the drop
  changes nothing visible. A library step lands centred under the pointer (dashed landing outline while dragging; on a
  step, the step-drag zones). Zoom never changes layout (summaries and badges fade below 60 %, pills keep their size).
  Steps moved by layout glide 200 ms with their lines attached; Animation effects off = they jump, lines too.
- Create: drag from the palette · double-click empty canvas or `/` → search flyout at the pointer · "+" on a
  selected node's output port (adds connected after) · "+" on an edge midpoint (insert).
- Connect: drag from output port (right) to an input port / node body (left); valid targets glow accent; a
  cycle shows not-allowed + teaching tip (§5.7 #3), never creates the edge.
- Parallel vs sequence: fan-out = "at the same time". Dragging a pill over another shows three drop zones:
  left third "Run before" (D-083: it takes the target's incoming links, the target waits for it; keyboard route: the
  step menu's "Run before…"), right third "Run after", body "Run together" (makes a card). Linked steps may be dropped together: the drop
  fixes the order, so the dragged step's links on a path to or from the target go (D-058).
- Cards: select ≥ 2 → Ctrl+G / "Run together" (members' outer edges move to the card); Ctrl+Shift+G ungroups
  (stacked in one column, edges kept); drag pills in/out/between cards. No nested cards; grouping linked steps drops the
  links between them (a dropped fallback is said beside the card, D-058); a new edge between members is refused (§5.7 #4).
- Fallback edges (`when: failure`): edge context menu "Failure" → edge drawn critical-dashed with an
  "Failure" chip; `always` → "Always" chip; a plain line reads "Success" where another line of the step says otherwise, and "Ignore errors" where the step still ignores failures (D-185); a link for an answer → its words ("1 hour", "1 hour or 2 hours", "Any other answer", D-173). The columns leave room for the words, up to 180 DIP; where steps placed by hand leave less, they end in "…", and pointing at or picking the line shows all of them (D-184). The same without the edge menu: the inspector's
  "If it fails" and Connections (§5.4); the empty state's tip points there.
- Selection: click, Ctrl+click, marquee (mouse/pen), Ctrl+A. An edge is clicked within 12 DIP of its curve (20 touch)
  and selected alone (Ctrl adds); the marquee takes edges with both ends inside and shows its selection while dragging; Del removes a selected edge. Ctrl+C/V/D copy nodes + inner edges + library
  refs, paste into a new column to the right. Del; deleting B in A→B→C reconnects A→C; deleting a card
  deletes its members. Del on 10 or more selected items asks "Delete n items?" first (Ctrl+Z undoes either way); the Many-mode inspector says what applies to the whole selection (Del, Ctrl+G, Ctrl+C, Ctrl+Z). Undo/redo Ctrl+Z/Y, one entry per gesture, within the draft (Save or Cancel clears it).
- Turn off (D-148): the step menu's "Turn off" / "Turn on" and Ctrl+/ act on the selection (a card = its members; all
  off → on, else off), one undo entry, nothing moves. An off pill is drawn at 60 % with disabled text and a
  "Turned off" badge; its name and Outline line say "Turned off". The inspector's "Run this step" switch does the same.
- Navigate: the mouse wheel and Ctrl+wheel zoom 10–200 % (×1.1 a notch, D-126) with the point under the pointer staying
  put; Shift+wheel and a tilt wheel pan sideways; a touchpad's two-finger scroll pans and pinch zooms at the pointer;
  touch pans and pinches with a short glide (D-074, D-119 e). Space+drag /
  middle-drag / right-drag / one-finger pan move any flow, one that fits the window too, until 48 DIP of its steps
  is left on screen; Ctrl+0 fits and centres it (opening a flow and Layout › Arrange or Reset layout fit too), Ctrl+1 100 %; minimap 160×100 bottom-right only when content overflows.
  Right-drag pans over pills and edges too, without selecting them; a right click that doesn't leave the system drag
  rectangle still opens the menu (D-069).
- Empty state: centred glyph, title, line, "Add a step" button.
- Keyboard: canvas is one tab stop with roving focus; arrows = the nearest step that way (Left to right: Right/Left = next/previous step, Up/Down = same column);
  Enter → inspector; F2 rename; Alt+Up/Down reorder; Alt+Right into the adjacent card; Ctrl+L "Runs after…"
  checklist (cycle-making choices disabled with the reason).
- Screen readers: **Outline view** (TreeView in run order; card = branch) is the accessible equivalent; item
  name e.g. "Set default output, Technics. Audio. Waits for Connect Technics. Failure ignored."; its context menu has
  every canvas command; each row has a second line "Waits for … · Failure ignored · Needs fixing" (F-019); live region announces run results (≤ 1/s); canvas exposes the same names.

- Left to right only: long simple chains (more than 5 boxes, no forks or joins) wrap onto new rows like text; forks, joins and
  side-by-side branches keep their own columns (D-060). Whatever follows a wrapped chain starts on a new line
  under it, at its left edge, joined like the wrapped rows (D-066).
- **Layout** (M13, replaces Tidy up, D-067): a CommandBar flyout, per flow on this PC, applied at once (not a flow
  edit, no undo): Wrap long chains (After 3 steps / After 5 steps / After 8 steps / Never) · Spacing (Compact /
  Normal / Roomy) · Line up (Centred / Along the top) · Lines (Curved / Right angles) · separator · **Untangle lines**
  (reorders steps within columns, a flow edit with undo; off with its reason when it can't help) · Reset layout.
  Radio items show the current choice; strings #63. Untangle off shows its reason where a shortcut would sit (a
  disabled item has no tooltip). Reset layout is off while the flow has the default layout. After a pick the canvas
  has focus, so Ctrl+Z undoes Untangle.
- **Arrange and drag anywhere** (D-115): Layout › Arrange › Left to right / Top to bottom (the default, D-189) / Tree / Circle lays every
  step out afresh. Dragging a step, card or the selection to empty canvas leaves it there (8-DIP grid); the other steps
  stay put. While steps are placed by hand no shape is ticked, "Arrange again" lays them out in the shape, and Wrap,
  Spacing, Line up and Untangle show "Placed by hand". Moves, Arrange and Reset layout undo with Ctrl+Z.
  No line is ever drawn through a step (D-124). Tree hangs each step under the step it waits for that runs last; a
  step that also waits for an earlier step of that chain (e.g. check → connect if it fails, both → set default) sits to
  the right of the chain, centred between them, both lines coming in from the side. In every shape, and between steps
  placed by hand (nothing moves), a line that would still cross a step takes a right-angled detour just past the steps
  in its way; dragging a step onto a line re-routes it live.

## 5.3 Visual language
- **Buttons (D-121):** all at least 32 DIP tall (`ControlHeight`), so neighbours line up. Text and icon + text buttons: default
  padding, icon 14 with 8 between icon and label. Icon-only: square 32 (`IconButton`; `SubtleIconButton` without frame inside
  rows; `IconToggleButton`), always with a name and tooltip. Primary: `PrimaryButton` (one per row). Links: HyperlinkButton.
  Never set Width/Height/Padding on a button (a test enforces it); add a style in App.xaml instead.
- Pill: min 232×56, max width 320, grows taller with text size. CornerRadius 28; the left cap is the status
  ring (32 DIP, inset 12, 16-DIP provider glyph). Title BodyStrong 1 line; summary Caption secondary ("Technics ·
  Default output"); ≤ 2 badge chips (20 DIP) then "+1". Fill CardBackgroundFillColorDefault, 1 px
  CardStrokeColorDefault; selected 2 px AccentFillColorDefault; system focus visual. Ports 10-DIP dots, 24-DIP
  hit (40 touch), on hover/selection, always on touch.
- Glyphs (Segoe Fluent Icons; verify in the gallery): Audio E767, Bluetooth E702, Display E7F4, Process E756,
  Script E943, HTTP E774, Android E8B2, Service E912, Wait E823, Message E8BD, Flag E7C1, Network (Wi-Fi, cable, internet,
  metered, VPN) E701, Power E83F, This PC (idle, locked) E7F8, Time E787, Free space EDA2 (D-118).
- One entry per job (D-174): Ask, Check, Set volume, Mute or unmute and Control media each stand for several step types; the panel's first box picks the
  way ("Answers from", "What to check", "On") and keeps what still fits. Search also finds each way ("battery" → Check battery).
- One "Only if" list (D-175): a step's **Only if**, the flow's **Only run if** and a Wait's **Until** are panel rows that open one window (D-195, §5.4); a schedule's or an event's is in its own window ("A way to start"). Rows and
  sentences say them: "On battery and Wi-Fi: Home, connected".
- Palette groups, in order: Audio, Bluetooth, Displays, Android, Programs, Services, Files, Web, Network, This PC
  (power, idle, locked, time), Flow; checks last in each group. Check settings read as plain choices ("Is: Plugged in /
  On battery"); the result line shows the check's own sentence ("On Wi-Fi Home", "The battery is at 35%").
- Badges: "Stop the flow if failed" on = default, no badge · off E893 "Doesn't stop the flow", only where it counts (no "Failure" or "Always" line, not in a card) · "It doesn't matter" = **dashed 4/2
  border + "Failure ignored" text chip** · retries E72C "×3" · timeout E916 "30 s" · problem E7BA caution + underline.
- Card: radius 12, padding 12, member spacing 8, CardBackgroundFillColorSecondary; header 32 (E8FD, editable
  name default "Run together", count chip); ports on the card only; drag-over = 2 px dashed accent + "Drop to run
  together".
- Edges: horizontal Béziers, 6-DIP arrowhead; solid 1.5 px ControlStrongStrokeColorDefault, dashed only for "Failure" and "Always" (D-192); skipped dotted 1/3 TextFillColorDisabled; hover/selected 2 px accent with "+"/"×" just above the midpoint
  (not on it, so a click on the line still selects);
  during a run an edge turns accent once its source finished.
- Run states (shape + glyph, never colour alone): Pending empty ring · Running indeterminate ProgressRing accent ·
  Succeeded SystemFillColorSuccess E73E · Failed SystemFillColorCritical E711 + critical border · Covered failure (a
  may-fail step, or one with an "if it fails" step) SystemFillColorNeutral E72A (not caution, not red; D-167) · Skipped disabled text/glyph, dashed ring E893. High contrast: system
  colours via theme dictionaries, ring 3 px, solid SystemColorWindow background, no dot grid.
- Grid 4 px; canvas SolidBackgroundFillColorBase + 24-DIP dot grid, 48 padding.
- Motion: add = fade + scale 0.96→1 150 ms · reflow offset 200 ms decelerate · state 150 ms crossfade · pop-up
  like the OSD (200 in / 150 out, FadeThrough). Animation effects off → all 0, static ¾ ring + "Running".

## 5.4 Inspector
- Header: glyph, editable title, Caption "Bluetooth › Connect", "Test this step". Settings come first, then named rows, always there
  and in this order (D-194): a Wait's **Until** · **Only if** · **If it fails** · **Connections** · **Values it gives**. A row = glyph, name, value in words ("Keep trying for 2 minutes, then stop the flow"), at most 2 lines; secondary
  while it is at its default; a problem or a warning (E7BA) shows on it. Arrow right = opens a window (Answers, Until, Only if, If it fails; the flow's rows but the last), arrow down = opens in place, and stays open or closed from step to step.
- **A window of the panel (D-194):** one shell: glyph, title, whose settings; the sentence (what these settings do, live, read politely by Narrator); the settings, which scroll; a footer that doesn't. 760 wide at most, always 48 less than
  the app's window; narrow = one column. The flow follows live; **Done** makes it all one Undo, **Cancel** leaves the flow, Undo, Redo and "unsaved" as they were. Enter commits a box, never the window. Esc closes, or with changes asks in the
  footer: "Discard changes?" · Discard · Keep editing. A value that can't be read says why under its box and turns Done off (one that is only missing doesn't; Save says it). Ctrl+Z and Ctrl+Y work anywhere on the flow's page outside a text box, so also right after Done. While the flow runs, or when it changed outside, it says so and only Close is left. Closing the app keeps the edits, then asks about saving; a default for other steps is only saved by Done.
- **Starts when** (D-194, D-196): one row per shortcut ("Alt+Z", "Shortcut" or why it is taken), then per schedule and event: its tile's glyph, a plain sentence ("Weekdays at 22:30", "When the PC is unlocked"), under it "Next: tomorrow 22:30" ·
  "Only if on battery", else "Event"; a clash warning shows on it. Under the rows what the file's check ignored, and the button "Add a way to start".
- **A way to start** window: a new one starts at the gallery, tiles by group (Time · You · This PC · Around it · More; `StartGallery`, an event without a tile lands in More) and a search through each single event by its sentence and what people call it
  ("idle", "bluetooth"); a time ("22:30") offers "Every day at 22:30". Enter picks the first match, Down goes to the tiles, arrows move between them. A pick goes to its settings; **Back** takes it out again. A row opens its settings at once, with **Remove** (closes; one Undo).
  Title = what starts it; the sentence "Starts weekdays at 22:30, only if on battery." + "Next: …". Two columns where they fit (`ColumnsPanel`): Starts (At a time / Every so often / Once / When something happens), What happens, then what the kind needs: time and days · interval and "Only between two times" ·
  date · Connection (Any connection / Wi-Fi / Cable) and a Wi-Fi name · Device name contains · Sound device · Which flow · Folder (full path, `%VARS%` ok) and File names (empty = any, or like *.pdf) · Windows log (starts on System), Source, Event ID, "Or a query" (several lines; a pasted `<QueryList>` needs no log).
  A schedule's "If the PC was off or asleep at that time" (Run it late + minutes / Skip it; no global default). Why it would be ignored stands under the settings. Then its Only if list, as in the Only if window. **Test** runs the saved flow named like this start, and says so while there are unsaved changes.
  A shortcut has only the recorder with its note and tip; a new one needs keys before Done, one that is cleared goes with Done.
  Flows list: clock and bolt slots. Flow inputs: "Ask me when it runs" + seconds to wait + "If nobody answers". The
  Ask step's inspector is the catalog's own fields. Pick device step (D-118): the catalog's fields (Pick: Audio device / Bluetooth device / Screen layout / Android device, Question, Wait, No answer, Default). A step's device picker lists, after "This flow's inputs", the group "From earlier steps" (D-130) with one row per Device value of a step it waits for that fits the setting ("Result of: Pick speakers", caption "Picked when the flow runs"; "Previous default from: Set default device", caption the value's help), then "Library"; the step's pill reads "Result of Pick speakers" / "Previous default from Set default device". A value that isn't from an earlier step stays selected with "Not a device from an earlier step" and the validator's sentence. Screenshots: docs/triggers/t20.6 (dark) and docs/triggers/t20.7 (light, high contrast, 225% text).
- Device picker: ComboBox items glyph + name + Caption state ("Connected" / "Not connected" / "Unplugged");
  Library items first (Bluetooth and audio pickers also list bound devices, caption "Bound device"), then "From Windows" live group (picking adds to Library silently); missing ref stays
  selected as "Not found on this PC"; refreshes live while open.
- Hotkey: OSD HotkeyRecorder with its conflict note. M13b (D-071..D-073): it also takes [ ] \ ; ' , . / ` - = and
  Num0–Num9 and Num* Num+ Num- Num. Num/ (alone or with Win/Ctrl/Alt); a refused or taken key shows why under the box (§5.7 H1–H7), and a
  number-pad shortcut alone shows the H8 tip under its row. File: TextBox + Browse, inline "Can't find this file."
  Time: a text box that reads "2 hours", "90 s" or a bare number of minutes and shows `2h` (D-171). Key/value rows + "Add header". Script: monospace 8 lines.
  A setting of several lines has the link "Open larger" (D-198).
- **Only if** window (D-195; also Only run if and Until): the sentence ("Runs only if on battery." + "Otherwise this step is skipped and the flow carries on."); the step type's own choices as "Run this step", where it has any; the
  conditions, each a sentence with × beside it, whose settings (What to check, then the check's) open under it, one at a time; "Add a condition" = the step search with checks only, the new one opens; the flow's "Also when I start it myself".
  **Check now** asks each once, only on a click: "Now: yes / no / can't tell" + the check's own sentence, "Known when the flow runs." where it uses an earlier step's or the event's value; an answer goes when its condition changes. Off without the engine, with the reason.
  **Clash warnings** (`FlowClashes`; never an error) under the condition, with the fix as a link ("Use 3 minutes", "Remove this condition"), and on the panel's row: "This may never start the flow. Windows usually says you stepped away after about 4 minutes without input; this condition asks for 5m."
  A device picked "From Windows" is in the Library at once; the window says Cancel doesn't take that back.
- **If it fails** window (D-194), from the top: **Keep trying** (off = one try; on fills "for up to 1 min"): For up to · Wait between tries · At most (all tries, the first too; empty = any number); "It stops at the time or the number of tries, whichever comes first." when both are set, and D-188's
  note on steps that may do it twice. The tries to scale, 8 at most, then "…" (not for Narrator). One try can take up to (empty = "No limit" or the default). Times read "10 s", "2 min", "1h30m"; a bare number is minutes. Each box is *Default* (60 % opacity, caption)
  or *Set* ("Reset" link E777). Canvas chips show effective values, tertiary text when all inherited, only if different from the built-in. Then what happens (D-191): a read-only sentence with the flow's own steps, headed "If Connect (Technics) fails" (a check: "… says no"): "Runs: Set default device (SONY)" · "Doesn't run: Set default device (Technics)",
  four names, then "and 2 more"; "Nothing comes after it."; "What runs next depends on the steps after it." where only an answer decides. Hover/focus on the panel's row dims what wouldn't run.
  Under it one switch, **"Stop the flow if failed"** (a check: "Stop the flow if it isn't"), only where other steps can run beside this one and no "Failure" or "Always" line leaves it; its note names them: "Stops these too: …" /
  "These keep going: …". Also in view where the file or the type's default says otherwise than on, since that changes how the run ends. A hidden switch never writes. A step in a card has none: "The other steps in Run together still finish,
  then the card fails." An older flow's ignored failure reads "It counts as done." with the link "Count it as a failure" (D-185).
  Below it **"Run something else instead"** with "Choose step": "A new step…" opens the step search (D-184; added after this step with
  `when: failure`; the selection stays) or a step already in the flow (no loops; an existing edge becomes a fallback). The step's own stop or don't stays as it is (D-191).
  Setting a line of a step whose failure didn't matter, or giving it its first, moves that onto its lines as "Always" (D-185).
- **Answers** window (D-173, D-194, D-197; Ask, Pick a device, Show menu; its row comes after the step's settings): the sentence ("Asks “Quiet for?” with 3 answers." + what happens without one); a table, one row per answer: handle · What you see · What later steps get
  (empty = "The same") · What it runs ("Same as the others", or the steps; the button adds a new step or one in the flow, a path is taken away under Connections or on its line) · remove. Rows move by dragging the handle, with Alt+Up/Down anywhere in the row, or from the
  handle's menu; the focus goes along and Narrator hears the new place. "Add an answer", "Use a list from an earlier step" (each line is one). Yes/No, devices and flows only show What it runs. Under it "How it will look", a picture that takes no focus. The step's default follows its answer when that is
  reworded. Connections and the line's menu offer the same answers.
- **Open larger** window (D-198), titled like the setting (Script, Body, Message, Arguments…): the text with room, its values as pills and its help under it; beside it (under it when narrow) "Values you can use", by step. A click puts one in at the caret, in place of what is selected, and typing goes on.
  The pills start a new line where the text does. A setting that takes no values (a script) has the whole width. Not with several steps selected, nor for a list that is in a window already.
- Connections: one row per edge at the step ("Runs after Connect", "Show message runs after this") with a
  ComboBox "Success" / "Failure" / "Always".
- **Wait (D-186):** the picker "Wait" on top: "For a time" (How long) or "Until something is true". Until has the row "Until" ("Goes on as soon as all of these are true."), and
  "Wait at most" (1m, "The step fails if it still isn't true by then."). An empty list says "Add a condition to wait for." The pill reads "Until the internet: connected". A Check's "Is" help points here:
  "Fails when it isn't. To wait until it is, use a Wait step."
  Left of Done: the check box "Also use this for all Connect steps" (tip "Applies to n other steps in m flows that don't set their own."), applied with Done → InfoBar under the row "Saved as the default for Connect steps" + Undo.
- Several selected (M15, D-084): header "3 steps selected · Set default device" (a heading), then "Only if" (one type with conditions), "Stop the flow if failed" (On / Off, only if it changes something for one of them; D-191), Timing in seconds (Keep trying for, Try again, Wait between tries, Give up after); steps and cards show only that. Rows read as for one step, but differing values are **Mixed** (NumberBox/ComboBox placeholder "Mixed", caption "Mixed"); "Reset" (tip "Use the default for all 3 steps") shows when any step sets the field; accessible names "Give up after, mixed" / "Give up after, 10 s, default". A pick or a committed number is Set on all steps as one Undo; a refused change shows its problem and applies to none. Right-click a step: "Select all <type> steps". Under "Settings" (a heading) come the params every selected step has (one type, or the same name, kind and library kind across types; none with a card selected): the same controls as for one step, differing values read "Mixed" (device and choice placeholder, text box placeholder, "Mixed" caption for a switch; name ends ", mixed"). Lists, maps and flow pickers stay single-step. A pick or a committed value is written to all as one Undo; a required param can't be emptied (the problem shows, nothing changes); an optional one clears for all with the device picker's "Current default" row or an empty text.
- Test: runs this step alone with on-screen values; "Testing…" + ProgressRing + Cancel; result InfoBar
  ("Worked in 1.2 s" / error + "Show details" expander); the pill ring shows it for 3 s.
- Flow settings: name and icon (glyph GridView flyout) · Starts when · "This flow", rows that are always there (D-194): **Only run if** · **Inputs** ("How long: asks, 1 hour if nobody answers") · **Values it gives back** · **Other options**, which opens in place:
  Desktop shortcut, If it's already running (Ignore it / Run it after / Start over), pop-up toggle. Group and "Line above it" are set in the Flows list only.
- **Inputs** window (D-197): list on the left (kind's glyph, name, kind and default or "asks"; a problem shows there), "Add an input" (#60); on the right (under it when narrow) the settings of the one selected: Name, Kind, Default (device picker, text, or one of its answers or "Nothing"), "Ask me when it runs" (then its answers in the same table without
  What it runs, "If nobody answers", "Seconds to wait"), "Remove this input". A new one is selected with its name ready to type over. #61 shows under the list. No answer is ever typed as "1 hour = 1h"; the file keeps that form (D-176).
- **Values it gives back** window (T23.7, D-197): a table, Name · What it gives (with the value button) · remove; "Add a value".
- One value button per setting (D-171), right of any control that can use a value. In a text it inserts at the caret; a number, time,
  choice or switch is replaced by the value's pill in the same place (remove the pill = the control is back); a list gets one more item.
  M11: a **Desktop shortcut** row: "Add to desktop" (#23); once there "On your desktop" + "Remove"; if the
  shortcut still has an old name, "Update". Engine not running → button off with #25. The Flows list card's context
  menu has the same "Add to desktop" / "Remove from desktop". Deleting a flow says "Its desktop shortcut goes too."
  and removes it on Save. "Shortcut" alone keeps meaning a hotkey; the file is always "desktop shortcut".
- **Suggestions and examples** (M11, D-050): every free-text value offers what the PC or the config has —
  Text: editable ComboBox, items glyph + name + Caption (service: display name · Running; credential: "Saved in
  Windows"; flag: "Used in 2 flows"; program: its folder); typing stays allowed. Screens (`display.outputs`):
  checklist rows name + Caption "DP-3 · On now", plus "Use the screens that are on now" (#27); saved but unplugged
  rows stay checked with #8. Send keys: token list in send order (handle and × per token, moved as in the menu step, D-200) + an
  AutoSuggestBox "Add a key" (home, back, dpad_up/down/left/right/center, enter, menu, media_play_pause,
  media_next, media_previous, volume_up/down/mute, power, wakeup, sleep, settings, tv_input, media_play/pause/stop/fast_forward/rewind/skip_*/step_*/record/eject/close/top_menu/audio_track,
  channel_up/down, captions, info, guide). Play sequence: the
  chosen device's sequences, none yet → hyperlink "Add sequences in the Library" (opens Library › Android with that device's sequences open, D-078, D-156). DropDownButton "Examples"
  under the box, for several lines in the window of "Open larger" left of Done; picking fills it (replaces, Ctrl+Z undoes). Examples — PowerShell: "Open a website"
  `Start-Process 'https://example.com'` · "Start an app and wait" `Start-Process notepad -Wait` · "Close an app"
  `Stop-Process -Name 'Spotify' -ErrorAction SilentlyContinue` · "Lock the PC" `rundll32.exe user32.dll,LockWorkStation`
  · "Fail unless an app is running" `if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { exit 1 }`
  (pairs with "Run something else instead"). Send web request: address "Sunshine: close the running app"
  `https://localhost:47990/api/apps/close`; headers `Content-Type: application/json`; body `{ "key": "value" }`.
  Android app (`android.start`): an AutoSuggestBox over the device's apps, name with the package id under it, sorted by name; typing filters by name or package; Enter on a row stores its package, Enter on other text keeps it as the package; focusing the box asks the device once for a fresh list (D-094).
- Bluetooth pickers list Windows' paired devices (D-052); ones without audio are disabled with #26.
- **Run flow** (M13, built T13.10): **Flow** ComboBox (glyph + name +
  caption: the inputs it takes, "Turned off", "Needs fixing"; its own flow and loop-making flows off with #49/#50);
  **Wait for it to finish** toggle, on by default (#55); then the rows **How often** ("For each of 4 items, until one fails", "Up to 5 times, until it works", "In 30 minutes") and **What it needs** ("Program: the item · Say it on: Sony"), which open the **Run flow** window at that part (D-198).
  The window: the sentence ("Runs “Close one” once for each of 4 items, one after another." + "Carries on if one fails."); Flow; How often, one of Once · For each item · Again and again · Later, each with only its own settings (catalog fields, D-151, D-179, D-180). Another choice sets "Wait for it to finish" as it needs it, and starts
  with 3 times or 30m; choosing back brings everything back as it was. "For each item" has no Done without a list, and closing the app then keeps the choice before it. Settings of another choice that the file has too show under "Also set". What it needs: a table, Input · Gets, a device picker or a text per input of the chosen flow,
  first item "Its default: Technics", then "From this flow's inputs", then "Library" (#60); with no flow chosen
  "Choose a flow first.", with none to give "Night takes no inputs."; **Open this flow** link (D-047 prompt), and in the window "Open that flow", which is Done first. Picking
  another flow drops the inputs it doesn't take. Pill: the called flow's glyph, title "Run Make it the default" (also the
  name box's placeholder), summary the given devices (a passed-through input by its name), "Its defaults", or
  "Doesn't wait" / "After 1h" / "Stops its timer". On every pill a switch shows only when it isn't at its usual setting, in words ("No sound").
- **Inputs** (M13, built T13.10; the window: §5.4): name, kind. For a Bound kind the picker says "Choose a bound device" and, while the Library has none, a line "No bound devices yet. Bind devices in Library › Bound devices" links to the Library (F-008).
  (Audio device / Bluetooth device / Bound device / Android device / Screen layout), default (device picker; a Bound
  device input lists only the Library's bound devices, never "From Windows", D-125). A new input is an audio
  device with the Library's first one. Device pickers in that flow get a group "This flow's inputs" (a Bluetooth or audio
  picker also lists the flow's Bound device inputs) ("Output" /
  "Technics unless the caller picks another") above "Library"; a step using one shows its name on the pill. Removing a
  used input, or changing its kind, writes its default into the steps, with tip #61.
- **Menu step** (M12, built): Choices = token list of
  flows (handle, glyph + name, ×, "Add a flow", own flow not offered, a missing one caution with #40), Title,
  Layout List / Grid, Size Normal / Large "For a TV across the room", Close after (s), "Wait for it to finish" (#41).
  "Test this step" shows the real menu and runs nothing (#42).
  **Moving rows** (D-200, here and in Send keys / Press keys): drag the handle (the others make room, letting go is one Undo, Escape puts it back), Alt+Up/Down on the handle or ×, or the handle's menu Move up / Move down. One row alone has no handle. (Controller-button chords and their recorder were removed, D-086.)

**Motion (D-097).** Changes in the configuration pages animate instead of jumping: new rows fade in (120 ms) and their neighbours slide (WinUI's reposition timing); selecting another step fades the pane from 0.4 to full. Only opacity and position move, never size of text, and the control being used never moves under the pointer. Put `motion:Motion.Animate="True"` on a panel (or `AnimateItems` on an ItemsControl) in a new page. With Windows "Animation effects" off nothing animates.

- **Use a value in a number setting** (T25.3, D-146). A whole-number box (volume, steps, screens, free space, charge) has a "Use a value" button after it
  (tooltip "Use a value from an earlier step instead of a number", Narrator "Use a value for Volume (%)"); its flyout is Insert value's list without devices.
  A row replaces the box with the grey label "Uses a value" (same height, so nothing below moves) and the "Shows:" pill row below it; the pill menu changes
  it, sets the number to use when it has no value, or removes it, which brings the box back. A text value warns "fails when it runs if it isn't a whole
  number from 0 to 100". Off with several steps selected.
- **Values** (M23, D-129..D-131; as built). A text setting that takes values (a message, a question, a menu title, Make text, a web or Android address,
  program arguments) has an icon button after the box, "Insert value" (tooltip "Insert a value from an earlier step", Narrator "Insert a value into
  Message"). Its flyout lists **From earlier steps** (a header per step it waits for, rows = title and help), **This flow's inputs** and **About this
  run** (Flow name, What started it, Time, Date), with "Only steps this one waits for are listed." A row inserts at the caret and focus returns to
  the box; with several steps selected it is off. The box shows `{Connect Technics: Device}`; the file stores `{bt.device}` (a hand-typed token that
  names nothing stays plain text and the row says "Not a value from this flow"). Under the box a reserved one-line row reads **Shows:** with each
  value a small pill; click/Enter opens Change value…, "If it has no value, show" and Remove; Delete removes; a may-be-missing pill carries the
  warning. A step that gives values lists them under "Values it gives" (title, help, "Used by n steps"); a click copies its token ("Copied").
  A "Run a flow" step shows a text box per text input of the called flow. Canvas summaries show titles ("Connected to Device at Time").
  Deleting a step turns the references to it into their fallback text (one Undo; no confirmation); duplicate and paste point copies at copies.
  A device setting's picker adds the group "From earlier steps" (D-130). **Not built:** a PowerShell "Show values" link (the setting's help says
  to read `$env:DAZE_<STEP>_<VALUE>`); a "uses its Device" line when deleting; pills for outputs and a call's text inputs (plain boxes).

## 5.5 Runs
- Live: canvas overlays states; CommandBar "Running · 2 of 4" + Stop; finished pill summary becomes its
  duration; editing locked with an InfoBar. Dry run numbers nodes in start order, missing refs show failed,
  InfoBar summary. Step menu **Run from this step** (one step or card selected; off while a run is out): a live run of
  the saved flow from there, history trigger "Editor (from <step>)"; steps it didn't run show dimmed "Skipped: this run
  started at <step>"; a step not in the saved version → InfoBar "Save the flow, then try again" (D-149).
- Runs page: ListView grouped by day (glyph, name, trigger "Alt+Z"/"Tray"/"Command line", time, result chip,
  duration). Detail: result sentence + **timeline** — time axis, one row per lane (greedy interval packing so
  parallel steps get separate lanes), bars 20 DIP radius 4 by state, covered failures dashed neutral (D-167), a card is a
  bracket over its members' lanes, retries are notches, min bar width 4; select bar → its log lines; "Open in
  editor" shows that run on the canvas. Keep the last 100 runs.
- Fallbacks (D-065, built): a fallback that wasn't needed is listed "Not needed" (#47), not a skip, and has no bar; a
  failure its fallback fixed is a caution-dashed bar and the run says "Connect Technics worked." with #48.
- M13 (D-062, built T13.10): a "Run flow" bar that waited has a chevron after it ("Show the steps of …"); expanded,
  the called flow's lanes show below under a bracket with its name (one level), and "Open in editor" with one of them
  selected opens that flow showing its part of the run. Live: the call's pill says the called flow's current step
  ("Connect…", #59), and a flow running inside another shows its states with InfoBar #64.
- A step turned off (D-148) is listed "Turned off" (grey, no bar) in Runs, the dry run and the live overlay.
- Values (T25.5, D-145): picking a bar also shows a **Values** heading (level 3) under the step's lines, with one
  selectable line per value it gave ("Wi-Fi network: Home") and per setting whose text changed when values went in
  ("Message used: On Home at Evening"). A Sensitive one reads "hidden". Texts are cut at 256 characters. The block is
  inside the same panel and only changes when a bar is picked; runs recorded before it show none.

## 5.6 Tray menu and run pop-up
- Clicks (user, 2026-11-02): left click, or Enter/Space on the focused icon, opens the editor (starts it or brings
  it to the front); right click, or Shift+F10/Apps, opens the menu. No editor installed: every gesture opens the menu.
- Menu (native, dark/light): flows in YAML order with icon bitmaps and right-aligned shortcut (`\t`), folders as
  submenus, separators; running flow gets MFT_RADIOCHECK bullet (picking it applies "If it's already
  running"); invalid flow greyed "TV only (needs fixing)"; then separator · Open Ctrl Alt Daze · Pause
  shortcuts (checked) · separator · Exit. Icon variants busy / paused; tooltip "Ctrl Alt Daze · Running
  Connect Technics".
- Flow menu (M12, built): the pop-up's surface (acrylic, radius 8, padding 16, 4-px grid) with the focus while it is open (D-199), centred on
  the foreground window's monitor. **List** (default) 400 DIP wide (Large 560): title row (Subtitle, Large: Title) with
  a Caption "4 choices"; rows 56 (Large 72), glyph 24 (32) in a 40 (48) square, name Body one line, state caption right
  ("Running", "Needs fixing", "Turned off"); scrolls under work-area height − 48. **Grid** tiles 136×112 (Large 184×152),
  glyph 32 (48) over a two-line name; 1–3 items one row, 4 → 2×2, 5–9 → 3 columns, 10–12 → 4; moves in 2D.
  Moving past an end goes round (D-203): a list from last to first and back, a grid within the focused row or column.
  Focus = accent fill, on-accent text, 2-DIP two-tone ring, semibold name; slides in 120 ms (animations off: instant);
  hover = subtle fill; high contrast: Highlight fill, 3-DIP ring. Never colour alone. An off choice can be focused (its
  reason reads) but A/Enter only shakes it. Hint row (Caption) follows the last input: pad "Ⓐ Run  Ⓑ Close", keys
  "Enter Run · Esc Close", mouse none (#30); last 5 s of the close timer "Closing in 5 s" (#31). All off → #28.
  Input: pad D-pad/left stick move, A run, B close; keys arrows/Tab/Shift+Tab/Home/End move, Enter/Space run, Esc close,
  1–9 pick; mouse hover focuses, click picks, wheel scrolls, click outside closes. Steam Controller reaches it as arrows,
  Enter, Esc. Text size grows rows and tiles. Known limits (README): games still see pad presses; borderless or windowed
  games only (#32 over exclusive/FSO); keys another app owns as global shortcuts don't reach the menu; no Narrator (D-091);
  Steam turns View+Menu into Alt+Tab (unbind it in Steam's desktop layout, D-057).
- Pop-up: 340 wide, padding 16, spacing 12, radius 8, acrylic, no-activate, the OSD's six positions. Row 1 (min
  28): glyph 20 | name BodyStrong | status Caption "2 of 3" on 20/*/44 columns · Row 2: 4-px determinate track
  (finished nodes) · Row 3: Caption current step "Connecting Technics…". ~104 DIP, grows with text size.
  Success: "Done" (status column) / "Took 3.1 s", hides after the duration, click-through. Longer outcomes are
  row 3's first line in the tone colour (D-035). Partial: "Done, with a problem" (caution) / "Set default device
  didn't work, so it went on without it." A "may fail" step or one with a "failure" or "always" line never makes it partial
  (D-163). Failure: critical glyph, "Didn't finish", first failure in plain
  words (≤ 2 lines), Row 4 "Select to see what happened" (opens the run),
  stays 6 s and is clickable (still never activates on show).
- Fallbacks (D-065, built): "n of m" is every step of the flow, fixed when the run starts (D-127, F-012); a
  fallback that wasn't needed finishes as "Not needed", so n still reaches m. A failure its fallback fixed ends "Done" with #48 on row 3, in the normal tone.
  The canvas's live "Running · n of m" is the same number (one `RunProgress`) and its pills say "Not needed" (#47). M13 (D-062): a flow
  run by "Run flow" (waiting) is one step of its caller: row 3 shows "Make it the default · Connecting Sony…"
  (#59) and the bar moves within that step; the called flow shows no pop-up of its own.

## 5.7 Microcopy (the OSD's D-026 voice: plain, friendly, sentence case)
Appearance (Settings, M22 F-025): Theme, Text size and Animation effects rows, each with a "Change in Windows settings" link (ms-settings:colors / easeofaccess-display / easeofaccess-visualeffects); the editor only follows Windows. Light theme (F-024): pill, card and chip outlines use the strong control stroke (≥ 3:1), dark keeps the subtle card stroke.

Step defaults card (Settings, D-080): "Step defaults" · "How long and how often steps try" / "A step that sets its own value keeps it." · empty "Set how long and how often steps try, once for every step of a type." · "Add a step type…" (the step search, D-184) · row "Give up after 30 s · Try again 2 times · Wait 0.5 s between tries · Don't stop the flow if failed" + "Used by 5 steps in 2 flows" / "Not used yet" · flyout "Give up after (seconds)", "Try again (times)", "Wait between tries (seconds)", "Stop the flow if failed" (On / Off), each with Reset.
1 "This flow is empty" / "Add a step to start. Drag one from the left, or double-click anywhere." · 2 "No flows
yet" / "A flow does a few things for you with one shortcut, like connecting your headphones and switching to
them." · 3 "That would make a loop. A step can't wait for something that waits for it." · 4 "Steps in a card
start together, so they can't wait for each other." · 5 "Stop the flow if failed" On / Off
· 6 "Failure ignored" · 7 "Technics isn't in your Library anymore. Pick another device." · 8 "Not
connected right now. The flow will still try." · 9 "Choose a device." / "Choose a flow." · 10 "This flow is turned off until you
fix 2 problems. Your other flows still work." · 11 "Worked in 1.2 s." · 12 "Didn't work: Windows couldn't find
Technics. Make sure it's on and paired, then try again." · 13 "Connect Technics is done." · 14 "Done, with a
problem. Connect headphones didn't work, so it went on without it." · 15 "Skipped because Connect headphones
didn't work." · 16 "Connect Technics didn't finish. Bluetooth didn't connect in 10 s." · 17 "Connect Technics
is already running, so this press was ignored." · 18 "Another app uses Alt+Z. Try another one." · 19
"Couldn't save your changes" / "They'll work until you quit the app." · 20 "Capture current layout" / "Saves
how your screens are set up now." (a card's Replace, D-193: "Every flow that uses this device uses the one you pick instead.", then the
bar "2 flows now use Sony instead of Technics." with Undo) · 21 "Shortcuts are paused. Select Pause shortcuts again to turn them back
on." · 22 "You can edit again when this run finishes." · 23 "Add to desktop" / "Puts a shortcut on your desktop
that runs this flow." · 24 "This shortcut's flow isn't there anymore. You can delete the shortcut." · 25 "Start Daze
Control to add a desktop shortcut." · 26 "Ctrl Alt Daze can connect only headphones and speakers." · 27 "Use the
screens that are on now" · M12 flow menu: 28 "Nothing here can run right now" / "Turn on or fix these flows in
Ctrl Alt Daze." · 29 captions "Running" · "Needs fixing" · "Turned off" · 30 hints "Ⓐ Run  Ⓑ Close" / "Enter Run · Esc
Close" · 31 "Closing in 5 s" · 32 "The menu can't show over this full-screen game. Switch the game to borderless or
windowed, then try again." · 33 "Couch TV didn't start. It needs fixing." · 34–37 (controller recorder) removed, D-086 ·
38 "A menu can't list its own flow." · 39 "That would make a loop: Couch waits for TV menu, which waits for Couch."
· 40 "Couch TV isn't there anymore. Remove it from the menu." · 41 "Wait for it to finish" / "Steps after the menu
wait for the picked flow, and stop if it fails." · 42 "You picked Couch TV. Testing doesn't run it." · 43 (recorder) removed · 44 "Nothing picked" · 45 "These steps start together now, so the "Failure" or
"Always" connection between them is gone." · 46 removed (D-191) · M13: 47 "Not needed" · 48 "Connect Technics didn't work, so
Connect Sony ran instead." · 49 "A flow can't run itself." · 50 "That would make a loop: Headphones runs Make it the
default, which runs Headphones." · 51 "Make it the default isn't there anymore. Pick another flow." · 52 "Make it the
default is turned off, so this step will fail. Turn it on in Flows." · 53 "Didn't run Make it the default: it's
already running further up, so that would loop." · 54 "Flows ran inside each other more than 8 deep, so this one
stopped." · 55 "Wait for it to finish" / on: "Steps after this wait for it, and its result decides what runs next." /
off: "It starts on its own, and this flow carries on at once." · 56 "Make it the default didn't finish: Bluetooth
didn't connect in 20 s." · 57 "Make it the default didn't finish in 10 min." · 58 "Make it the default was already
running, so it wasn't started again." · 59 "Make it the default · Connecting Sony…" · 60 "Add an input" / "Lets
another flow pick the device when it runs this one." · groups "This flow's inputs" / "From this flow's inputs" · "Its
default: Technics" · 61 "Steps that used Output now use Technics." · 62 Run off: "Start Ctrl Alt Daze to run flows." ·
"Turn it on to run it." · "Fix its problems to run it." · 63 "Layout" · "Wrap long chains" "After 3 steps" "After 5
steps" "After 8 steps" "Never" · "Spacing" "Compact" "Normal" "Roomy" · "Line up" "Centred" "Along the top" · "Lines"
"Curved" "Right angles" · "Untangle lines" (off: "No lines cross" / "Can't untangle these any further") · "Reset
layout" · 64 "Running inside Headphones." · 65 "Would run Make it the default." · 66 Flows card menu "Open" · "Run"
· "Delete" (F4) · M13 fixes: 67 "Connect Technics was deleted." / "Undo" · 68 "Headphones runs this flow. Remove that
step first." / "Headphones and Morning run this flow. Remove those steps first." · 69 "Make another flow first. This
step runs one of your other flows." · 70 (F5) "Windows set up the screens differently: DELL S2722QC is still off" /
"…: ATNA40HQ05-0 is still on." / "…: DELL S2722QC isn't where Dual puts it." / "…: ATNA40HQ05-0 and DELL S2722QC show the same picture." /
"…: … don't show the same picture." (a saved duplicate) (the step fails; its fallback can run)
M13b shortcut keys (own numbering, so M13's new numbers don't clash): H1 "That key can't be a shortcut. Try a
letter, a number, F1–F24, a key like [ or \, or a number pad key." · H2 "Add Win, Ctrl or Alt, so the shortcut doesn't
get in the way of your typing." · H3 "Turn on Num Lock to use the number pad." · H4 "Shift doesn't work with number
pad keys. Use Win, Ctrl or Alt instead." · H5 "Windows uses Win+E. Try another one." · H6 "Another app uses Win+[.
If you closed it, check the tray: it may still be running. Try another one." (replaces #18) · H7 "Nothing came
through. Another app may be using those keys." · H8 "While Num Lock is on, Num1 runs this flow instead of typing 1.
Turn Num Lock off or pause shortcuts to type numbers."

## 5.8 Risks → mitigations
1 XAML element count: pill template ≤ 12 elements, no ThemeShadow per node, all edges in one layer of a few batched paths (D-037),
semantic zoom < 60 % hides summaries/badges. 2 Edge hit-testing: distance to Bézier with a
12-DIP band (20 touch), hover thickens. 3 Half-built flows from autosave: engine keeps the **last valid version
per flow** and the editor says so; only a never-valid flow is off. 4 Touch/pen: ports on selection, long-press =
context menu, one-finger pan, marquee mouse/pen only, targets ≥ 40 DIP. 5 Text scaling: lay out from measured
sizes, check 225 % text. 6 DPI: canvas in DIP, minimap re-renders on DPI change, native pop-up per-monitor v2.
7 Focus traps: one tab stop + roving arrows; pointer capture, never OLE DragDrop inside the canvas. 8 High
contrast: solid background, no dots.

## 5.9 Design acceptance checklist (screenshot-verifiable)
The live items below are bundled into one runnable kit with a report table: [ACCEPTANCE.md](ACCEPTANCE.md) (`scripts/accept-run.ps1`).
- Reopening a step shows every saved setting in its control, also one the live list lacks (a Wi-Fi network out of range, an unplugged device, an unknown choice): "Not available right now", never blank, never rewritten (X-014).
- Flows list groups (M16, D-087): a header row per tray folder (chevron, folder glyph, name, "4 flows · 1 running", "n flows need fixing", `…` menu: Rename…, Ungroup, Turn all on/off, Move up/down); members 24 DIP in on a thin rail; the chevron or a click on the header collapses (per PC, `editor.json` `flowList.collapsedGroups`); card menu "Move to ›" = No group · each group · New group…. Header name "Audio, group, 4 flows, expanded".
- M16 (checked 2026-11-05 by code and tests; the editor and tray were **not** run live, the user's installed engine holds the pipe): [x] drag, Alt+↑/↓/← and Move to reorder and regroup, one Undo each (`FlowReorderTests`, `GroupedListTests`); [x] sort, search, filter keep groups in place (`FlowViewTests`); [x] selection and bulk Group / Move / Turn on/off / Delete (`FlowSelectionTests`); [x] Duplicate = "X copy" after the original, shortcuts cleared, one Undo; "Show in tray menu" / "Line above in tray" write the flow and undo (`FlowDuplicateTrayTests`). **Open, for the user:** the tray menu changing live after those two toggles (engine running); drag insertion line and group look in light/dark/high contrast; "3 selected" read by Narrator is out of scope (D-091); 225 % text on rows and the command bar; long list scroll while dragging.
- Light/dark/high contrast: every run state distinguishable without colour.
- Failure-ignored pill: dashed border + "Failure ignored" chip; it doesn't change the lines into it: a success line stays solid (D-192).
- Dragging into a cycle shows the refusal tip and leaves no edge.
- After any drop: columns aligned, gaps 64/16, no overlap.
- 225 % text size: pills grow taller, nothing clips; pop-up grows too.
- Outline lists every node with "Waits for …"; Narrator reads name, provider, policy.
- Tab: palette → canvas → inspector; arrows move between nodes. Enforced by `TabIndex` 1/2/3 on the three panes (M22 F-020); the card menu shows Alt+Up/Down on Move up/down; palette group headers and the "used by" chip carry real UIA names.
- Empty flow / no flows / no runs each show their empty state with an action.
- Runs page: "TV only" parallel steps on separate lanes; "Audio → Headphones" one caution bar, "Done, with a
  problem".
- Pop-up 340 wide, padding 16, failure wording per §5.7.
- Animation effects off: no motion anywhere, static running ring.
- Tray: right-aligned shortcuts, running bullet, invalid flow greyed "(needs fixing)".
- All strings sentence case, no jargon.
- M11: a desktop shortcut shows the flow's glyph and runs it with the engine stopped and running; every free-text
  param has a picker or an Examples menu; the Bluetooth picker matches Settings › Bluetooth & devices.
- M12 (checked 2026-11-05 by code and tests unless noted): [x] pad, keys and mouse each pick and close (`MenuModelTests`,
  `GamepadServiceTests`, `MenuPlumbingTests`: the model and seams; the real pad is open, below); [x] nothing picked
  shows no pop-up and ends the flow Cancelled (`MenuProviderTests`); [x] a full-screen game is refused with #32, never
  drawn over (`FullScreenGuardPresenter`, S2); [x] the menu never activates, foreground unchanged over a borderless
  test app (S2 probe, SPIKES.md); [x] editor inspector, validation #38–#41, Test shows the menu (`MenuEditorTests`,
  `FlowMenuTests`). **Open, for the user** (list in [flow-menu/DESIGN.md](flow-menu/DESIGN.md)): a real Xbox / Steam
  pad driving the menu; focus readable from 3 m (Large, light/dark/high contrast); animation effects off = no motion;
  225 % text doesn't clip rows or tiles; the menu over a real borderless game, and #32 over a real exclusive one.
- M19 (code and tests; dark/light seen in screenshots; the rest **open, for the user**): [ ] Back up now saves a file and says where; Restore from file (button and a dropped file) shows "what will change" with
  New/Changed/Same/Only here as words, not colour alone, before anything is written; a damaged or newer file shows one InfoBar sentence and changes nothing; an unreadable backup config disables Restore;
  Undo restore puts the old flows back; Restore is refused with "Save or discard the open flow first" while a flow is open; Tab/Enter reach every action, Esc cancels the dialog; high contrast and 225 % text
  don't clip the card, dialog or rows; real run: back up, change a flow, restore, flows reload without a restart; Keep and the Automatic backups switch survive a restart.
- M21 (D-119, D-120; **open, for the user**, live with `scripts/dev-run.ps1`): [ ] dragging a step, a card and a
  3-step selection keeps its dots, lines, chips and arrowheads attached every frame, and releasing moves nothing; a
  library step dropped at 50 %, 100 % and 200 % zoom, scrolled, lands under the pointer, and on a step shows and uses
  the zone it showed; zooming across 60 % moves nothing; Arrange and Undo glide with lines attached; Animation effects
  off = no motion, still correct; touchpad two-finger pan and pinch, mouse wheel zoom, right/middle/Space drag pan;
  a drag, connect or marquee near the canvas edge pans (faster nearer the edge, stops away from it), the connect line
  snaps to the target's in-port, the marquee selects as it grows, Escape cancels any of them.
- M13: right-drag pans and a still right click opens the menu; a 7-step chain then a fork leaves no long empty line
  (the fork starts under the chain); every Layout choice changes the canvas visibly on a sample flow; the Flows card
  shows the flow's icon and runs it with Run (keyboard: Tab to the card, Enter opens); nav Flows leaves the editor;
  the collapsed nav pane survives a restart; Connect Technics with Technics on says "Done" and "n of m" never moves
  backwards (the Sony branch finishes as Not needed); "Run flow" shows one pop-up and one Runs entry with the nested lanes.
- M13 fixes: the wheel zooms with the point under the pointer staying put, and a 2-step flow moves with right-drag;
  resting the pointer anywhere in the flow editor never shows a "Ctrl+S" tip; the Steps panel's "Run flow" sits
  under "Flows", and its Flow picker lists the other flows by name; Delete on a card, then Undo, brings it back with
  its shortcut working; renaming "New flow" to "Morning" and saving shows `morning` in the next run's log line.
  "Use only these screens" with both screens gives the user's Extend arrangement, with one gives that screen alone,
  and "Restore screen layout" works from any starting state or fails with #70.
- M13b: Win+\ , Ctrl+Num1 and Num5 record and run a flow; Win+[ with SwitchDisplay.ahk running shows H6 (or H7),
  and after that app quits, clicking into the box and out again (or opening the tray menu) clears the note
  without a restart; Num Lock off shows H3.
- M15: select two steps of one type (right-click › "Select all <type> steps"): header "2 steps selected · <type>", Settings shows the shared params, "Mixed" where they differ. Pick one device for both, then Undo once: both go back. Clearing a required param (Volume) shows a problem and changes nothing. Select two types: only "If it fails" and Timing (plus a param only when both have it with the same kind). Select a step and a card: only "If it fails". Tab reaches every row; Narrator reads "Give up after, mixed" / "Give up after, 10 seconds, default".
- M20 (code and tests; the card and Ask inspector seen in dark, light, high contrast and 225 % text, docs/triggers; the rest **open, for the user**, DESIGN lists them): [ ] "When this runs" lists Shortcut recorders then one row per schedule/event with a plain sentence and "Next: …"; Add schedule / Add event; "If the PC was off or asleep" is chosen when the row is added; Test this trigger runs the saved flow; Flows list shows the clock/bolt chip; Ask input rows read "Ask me when it runs" with seconds and "If nobody answers"; Ask step shows Yes/No or Choose fields; a prompt on screen never takes focus and closes on its timeout. No text says trigger, cron or node. Narrator reads each row's sentence and next-run.
- M23 (code and tests; **the XAML was never run live and no screen reader was used; nothing ran against real hardware**; all rows **open, for the user**): [ ] Insert value: the button sits after the box of a message, lists only earlier steps, inserts at the caret, gives focus back to the box, and is off with several steps selected. [ ] Pills row "Shows:": wraps over several lines for a long message (nothing cut off), no layout jump when it fills or empties; two Show messages in a row appear one after the other, 5 s apart, none lost (D-132); pill menu (Change value…, fallback box, Remove) works by keyboard; Delete removes; no clipping in light, dark, high contrast and 225 % text; Narrator reads "Shows: Connected to Device from Connect Technics". [ ] Delete a producer: its references become their fallback text, one Undo restores them; Duplicate and paste of a set point copies at copies. [ ] Show message "Connected to {device}" after Connect with a real Bluetooth device shows its Library name, and its fallback when Connect is set to "Run the next steps anyway" and fails. [ ] Switch back: Set default device to B, then a second Set default device with "Previous default" puts A back (changes the user's default audio device: ask first). [ ] A text input and a flow output cross a `Run a flow`: the caller's text arrives in the called flow, the output shows in a later message; Make text gives one text to two steps. [ ] Injection-shaped device name (`'; $(calc) "q" %TEMP%`) given to PowerShell via `$env:DAZE_…` and to Run program stays text. [ ] "Values it gives" and "Values it gives back" read well and copy. No text says variable, node or DAG.
- T26.5 (code and tests with a fake folder watcher plus one temp-folder test; nothing run live by an agent, **open, for the user**): [ ] Add events › Files lists the three file events; a new row shows Folder and File names boxes and says "path needs the folder to watch" until a folder is typed. [ ] Drop a .pdf into the folder: the flow starts once, after the file stops being written, and `{@event}` is the file's full path. [ ] Delete the folder and create it again: the trigger works again. [ ] A flow that writes into its own folder stops after 6 starts in a minute with a note in Runs. No text says node, DAG or OSD.
- T31.8 (D-186): [ ] a Wait set to "Until something is true" with "The internet" goes on when the network comes back; [ ] with the network off it fails after "Wait at most" with "Still not true after …"; [ ] Stop ends it at once;
  [ ] changing it back to "For a time" and Undo brings the conditions back.
- M25 T25.1 (D-150; in the editor: flow settings › Only run if, D-175): [ ] a flow with `onlyIf: [network.wifi Home]` and a schedule doesn't start away from home, shows no pop-up and adds no Runs row; `cad list` says "Held back: …"; at home it starts. [ ] `onlyIfByHand: true`: `cad run` prints "Held back: …" and exits 1.
- M24 (code and tests with fakes; nothing run live by an agent; all rows **open, for the user**): [ ] Stop flow (Flow), Open file or address (Program), Check value (Flow), Control media (Audio), Wake over network and Check address (Network) are found by search ("stop", "open", "compare", "play", "wol", "ping") and by name; each shows its examples and help in the inspector and reads well in light, dark and high contrast. [ ] Stop flow after a check's failure link: no pop-up, no failure glyph in the tray, history reads "Stopped here"; in a called flow only that flow ends. [ ] "When this runs" lists "When the screens turn off / on" and "When you step away / come back"; the device events show a "Which device" box that tells what it matches. [ ] Check value, Check address and Wake over network: bad input gives a plain sentence (text where a number is needed, a wrong hardware address, no network); no text says node, DAG or OSD. [ ] `cad run <flow> name=value` with a wrong name prints the flow's input names and exits 2. Narrator names the new settings.

## 5.10 Panel layout (inspector and other side panels; D-169)
Fluent settings-page rhythm on the 4-DIP grid (§5.3). Screenshot of the rule applied: docs/panel-layout/flow-after.png.
- **One left edge.** Labels, controls, headings, links and captions all start at the panel's content edge (16 DIP
  padding). Nothing is indented except content inside a row or expander. HyperlinkButton and LinkButton keep 0 side padding.
- **Spacing scale:** 4 heading → its description, caption or error under a field · 8 label → control, between rows of a
  list, heading block → content, between side-by-side controls · 12 between fields of one section · 16 between repeated
  multi-field items (an input, a value) · 24 between sections. Spacing comes from the parent panel's `Spacing`, never
  from margins on headings, so an empty or collapsed child adds no gap: lists that can be empty collapse (`Any(Count)`).
  A closed InfoBar still counts for `Spacing`: bind its `Visibility` to the same value as `IsOpen` (a test enforces it).
- **Headings:** panel kind = Caption secondary ("Flow", "Bluetooth › Connect") · section = BodyStrong (`PanelSection`)
  · field label = Body (the control's `Header`, or a TextBlock 8 above) · help = Caption secondary (`SettingsCardDescription`).
- **Section shape:** heading, then its one-line description right under it (4), then rows, then errors, then add links
  last. Description before content, as in Windows Settings; never a help line after the links.
- **A control with a leading or trailing icon button** (icon picker, insert value, remove): one label above the whole
  row, spanning it; the icon button and the box share the row and are vertically centred; 8 between them. Never a
  `Header` on the box alone (it pushes the box down and leaves the button floating).
- **Sizes:** every button 32 tall (D-121); icon-only 32×32 (`IconButton`, `SubtleIconButton` inside rows). Text boxes
  and combo boxes stretch to the panel width; buttons and ToggleSwitches keep their natural width, left-aligned.
- **Add links** sit together at the end of their section, stacked, sentence case ("Add shortcut", "Add an input").
- **A toggle that is a whole setting** gets a section heading as its label; one that belongs to a section uses `Header`.
