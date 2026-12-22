using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Catalog;

/// <summary>What a param holds; picks the inspector control (UX 5.4) and the validation rule.</summary>
public enum ParamKind
{
    Text,

    /// <summary>Several lines (scripts); monospace in the inspector.</summary>
    MultilineText,

    /// <summary>Whole number within <see cref="ParamSpec.Min"/>..<see cref="ParamSpec.Max"/>.</summary>
    WholeNumber,
    Boolean,

    /// <summary>"20s", "500ms" (<see cref="Duration"/>).</summary>
    Duration,

    /// <summary>One of <see cref="ParamSpec.Choices"/>.</summary>
    Choice,

    /// <summary>Key of a <see cref="ParamSpec.Library"/> item.</summary>
    LibraryRef,

    /// <summary>Path to a file; existence is checked at run time, not on load (the drive may come later).</summary>
    FilePath,

    /// <summary>Path to a folder (a program's working directory); checked at run time like <see cref="FilePath"/>.</summary>
    FolderPath,

    /// <summary>YAML list of scalars, e.g. command-line args.</summary>
    TextList,

    /// <summary>YAML mapping of scalars, e.g. HTTP headers.</summary>
    TextMap,
}

/// <summary>Where a param's suggested values come from (D-050).</summary>
public enum SuggestSource
{
    /// <summary>The engine's live list: <c>devices &lt;kind&gt;</c> (displays, services, credentials, adb).</summary>
    Devices,

    /// <summary>The open config: flag names, programs, the sequences of the Android device in param <c>device</c>.</summary>
    Config,

    /// <summary>A fixed table in Core that the provider also uses (Android keys).</summary>
    Static,
}

/// <summary>A param's suggestions. Suggestions never restrict a value; validation is unchanged (D-050).</summary>
public sealed record ParamSuggest(SuggestSource Source, string Kind)
{
    /// <summary>For <see cref="SuggestSource.Static"/>.</summary>
    public ValueList<string> Values { get; init; } = [];

    /// <summary>Config kinds (<see cref="SuggestSource.Config"/>).</summary>
    public const string Flags = "flags", AndroidSequences = "androidSequences", Flows = "flows", SavedValues = "savedValues";

    /// <summary>A <see cref="SuggestSource.Devices"/> kind that needs the step's Android device: the apps installed on it (D-092).</summary>
    public const string AndroidApps = "androidApps";

    public static ParamSuggest Devices(string kind) => new(SuggestSource.Devices, kind);

    public static ParamSuggest Config(string kind) => new(SuggestSource.Config, kind);

    public static ParamSuggest Static(string kind, ValueList<string> values) => new(SuggestSource.Static, kind) { Values = values };
}

/// <summary>What else in the config a param's value names, so a rename can rewrite it and validation can follow it.</summary>
public enum ConfigRef
{
    /// <summary>A flow's YAML key (<c>flow.run</c>; M12's <c>menu.show</c> items reuse it).</summary>
    Flow,
}

/// <summary>A value the inspector can fill in: "Lock the PC" → <c>rundll32.exe user32.dll,LockWorkStation</c>.</summary>
public sealed record ParamExample(string Title, string Value);

/// <summary>
/// One param of a provider: the inspector renders it, validation checks <c>with:</c> against it (ARCHITECTURE →
/// Adding a provider). <see cref="Name"/> is the YAML key.
/// </summary>
public sealed record ParamSpec(string Name, ParamKind Kind, string Title)
{
    public bool Required { get; init; }

    /// <summary>Used when the param is left out; shown as the placeholder.</summary>
    public string? Default { get; init; }

    public string? Help { get; init; }

    /// <summary>For <see cref="ParamKind.Choice"/>, written as in YAML.</summary>
    public ValueList<string> Choices { get; init; } = [];

    /// <summary>
    /// Plain words for <see cref="Choices"/>, same order (D-102). Display only: YAML keeps the value. Empty = show the value.
    /// </summary>
    public ValueList<string> Captions { get; init; } = [];

    /// <summary>The words for a choice; the value itself when it has no caption.</summary>
    public string CaptionOf(string value)
    {
        var i = Choices.ToList().IndexOf(value);
        return i >= 0 && i < Captions.Count && Captions[i].Length > 0 ? Captions[i] : value;
    }

    /// <summary>What a step's card says when this <see cref="ParamKind.Boolean"/> is off ("No sound"); null = the title and "off". On reads as the title.</summary>
    public string? OffCaption { get; init; }

    /// <summary>For <see cref="ParamKind.LibraryRef"/>.</summary>
    public LibraryKind? Library { get; init; }

    /// <summary>
    /// A <see cref="ParamKind.Text"/> that holds a Library key of the kind another setting of the step chooses (<c>prompt.pick</c>'s
    /// <c>default</c>, D-128): the inspector shows a picker of that kind's items. Text so a hand-typed name still loads.
    /// </summary>
    public string? LibraryFrom { get; init; }

    /// <summary>Where suggested values come from; the inspector offers them (D-050).</summary>
    public ParamSuggest? Suggest { get; init; }

    /// <summary>A <see cref="ParamKind.TextList"/> whose order matters (keys sent in order): a token list, not a checklist.</summary>
    public bool Ordered { get; init; }

    /// <summary>An ordered list of <see cref="Input.KeyChord"/>s (<c>pc.keys</c>): the inspector also records a chord as it is pressed (D-157).</summary>
    public bool RecordsKeys { get; init; }

    /// <summary>A Telegram bot's saved key name (<c>telegram.send</c>): the inspector offers the "Set up Telegram" guide (D-158).</summary>
    public bool SetsUpTelegram { get; init; }

    /// <summary>Values that show how to fill a free-text param; the inspector's "Examples" menu.</summary>
    public ValueList<ParamExample> Examples { get; init; } = [];

    /// <summary>The value is the key of another part of the config (a flow).</summary>
    public ConfigRef? RefersTo { get; init; }

    /// <summary>
    /// A setting that is always as written (D-171): what runs (a program, a script, a flow), a saved key's name, or a word that
    /// changes the step's shape before the run (a Pick's kind). A value there could decide what runs on the PC, or can't be known in time.
    /// </summary>
    public bool Fixed { get; init; }

    /// <summary>
    /// The setting can use values of earlier steps (D-129, D-171): every one that isn't <see cref="Fixed"/>. Text fills <c>{step.value}</c>
    /// anywhere in it; a number, time, choice or on/off holds one whole value; each item of a list or map is a text of its own.
    /// Devices take <c>$result:</c> instead (D-130).
    /// </summary>
    public bool TakesValues => !Fixed && Kind != ParamKind.LibraryRef;

    /// <summary>
    /// When the setting matters (D-174): <c>choices</c> only when <c>mode</c> is Choose. The panel leaves it out otherwise, unless it is
    /// set. Null = always.
    /// </summary>
    public ShownWhen? When { get; init; }

    /// <summary>How filled values are written into this setting (D-129, DESIGN §4.8); only where <see cref="TakesValues"/>.</summary>
    public FillRule Fill { get; init; }

    /// <summary>A <see cref="TakesValues"/> text that may be filled with a long value (up to 64 KB, not 4,000 characters): Get from text's text (D-144).</summary>
    public bool LongText { get; init; }

    public int? Min { get; init; }

    public int? Max { get; init; }
}

/// <summary>A setting matters while <paramref name="Param"/> (as set, else its default) is one of <paramref name="Values"/>.</summary>
public sealed record ShownWhen(string Param, ValueList<string> Values)
{
    /// <summary>Turned around: while it is none of them.</summary>
    public bool Not { get; init; }

    /// <summary>Another setting that makes it matter just as well (the wait between rounds: Repeat or For each).</summary>
    public ShownWhen? Or { get; init; }
}

/// <summary>How a value is written into a setting that takes values (DESIGN §4.8): so a device name stays data, never syntax.</summary>
public enum FillRule
{
    /// <summary>As given (messages, titles).</summary>
    None,

    /// <summary>Percent-encoded: a web or app address, where a value is one part of the address.</summary>
    Url,

    /// <summary>One program argument per list item, never split or re-read by a shell; <c>%VAR%</c> in a value stays text.</summary>
    Argument,

    /// <summary>
    /// A thing to open: when the written text starts with a scheme (<c>https:</c>, <c>steam:</c>) a value is percent-encoded
    /// like <see cref="Url"/>; otherwise it is a path or name and a value keeps its characters but <c>%</c> is guarded like
    /// <see cref="Argument"/>. Either way it is one string handed to the shell, never a command line (D-134).
    /// </summary>
    Target,

    /// <summary>
    /// A web request's body (D-171): in written JSON a value is escaped as the inside of a JSON string, so a quote in it can't end the
    /// string; any other body, or one that is a single value, gets it as given.
    /// </summary>
    Body,
}
