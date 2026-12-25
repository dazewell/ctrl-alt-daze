using System.Globalization;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>A tile, or a match of the search, of "Add a way to start" (D-194).</summary>
/// <param name="Make">The schedule or event it adds; null = a shortcut.</param>
/// <param name="Keywords">Other words that find it.</param>
public sealed record StartChoice(string Title, string Note, string Glyph, Func<DateTimeOffset, Trigger>? Make, string Keywords = "")
{
    /// <summary>The events behind the tile: "What happens" then switches between them.</summary>
    public ValueList<string> Events { get; init; } = [];

    public string AutomationName => $"{Title}. {Note}";

    public override string ToString() => AutomationName;
}

/// <summary>"Time", "You"… and its tiles.</summary>
public sealed record StartGroup(string Title, IReadOnlyList<StartChoice> Choices)
{
    public override string ToString() => Title;
}

/// <summary>Every way a flow can start: tiles by what it is about, and a search through each single one. Pure.</summary>
public static class StartGallery
{
    public const string ShortcutGlyph = "\uE765";

    /// <summary>The tiles. An event of a source added later, with no tile of its own yet, gets one in More.</summary>
    public static IReadOnlyList<StartGroup> Groups { get; } = Build(TriggerText.Events);

    private static readonly StartChoice[] Singles = [.. Groups.SelectMany(g => g.Choices).SelectMany(Single)];

    internal static IReadOnlyList<StartGroup> Build(IReadOnlyList<string> events)
    {
        StartGroup[] groups =
        [
            new("Time",
            [
                Schedule(WhenThisRuns.AtKind, "Every day or some days", "\uE823", "schedule daily weekdays weekends clock alarm"),
                Schedule(WhenThisRuns.EveryKind, "Like every 2 hours", "\uE8EE", "schedule interval repeat hourly minutes"),
                Schedule(WhenThisRuns.OnceKind, "On one date", "\uE787", "schedule date calendar"),
            ]),
            new("You",
            [
                new("A shortcut", "Press keys anywhere", ShortcutGlyph, null, "hotkey keyboard"),
                Tile("Lock or unlock", "Also sign in and out", "\uE72E", "log on off login session", "session.unlock", "session.lock", "session.logon", "session.logoff"),
                Tile("Step away or come back", "No keys or mouse for a while", "\uE805", "idle leave return", "session.away", "session.back"),
            ]),
            new("This PC",
            [
                Tile("Power changes", "Wakes up, plugged in, battery", "\uE7E8", "sleep resume charger", "power.resume", "power.ac", "power.battery"),
                Tile("Screens or sound", "Change, turn off or on", "\uE7F4", "monitor display speakers headphones audio", "display.changed", "display.off", "display.on", "audio.default-changed"),
                Tile("Ctrl Alt Daze starts", "Usually when you sign in", "\uE945", "startup boot login", EngineStartTrigger.Name),
            ]),
            new("Around it",
            [
                Tile("A device connects", "Or disconnects", "\uE772", "bluetooth usb plug", "device.added", "device.removed"),
                Tile("The network connects", "Wi-Fi, cable or any", "\uE701", "wifi internet ethernet", "network.connected", "network.disconnected"),
                Tile("A file appears", "Changes or is removed", "\uE8A5", "folder download delete", "file.created", "file.changed", "file.deleted"),
            ]),
            new("More",
            [
                Tile("Another flow finishes", "Or fails", "\uE768", "after chain run", "flow.finished", "flow.failed"),
                Tile("Windows logs an event", "For anything else Windows knows", "\uE756", "event viewer log id query", TriggerText.WindowsEvent),
            ]),
        ];
        var placed = groups.SelectMany(g => g.Choices).SelectMany(c => c.Events).ToHashSet();
        var rest = events.Where(e => !placed.Contains(e)).Select(e => Tile(WhenThisRuns.Event(e), "Something else that happens", "\uE945", "", e)).ToList();
        return rest.Count == 0 ? groups : [.. groups[..^1], groups[^1] with { Choices = [.. groups[^1].Choices, .. rest] }];
    }

    /// <summary>What matches every word, those whose own words match first; a time in it ("22:30") is a schedule at that time. Everything for no text.</summary>
    public static IReadOnlyList<StartGroup> Search(string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return Groups;
        List<StartChoice> found = [];
        if (words.Select(Time).FirstOrDefault(t => t is not null) is { } time)
        {
            var at = Groups[0].Choices[0];
            var text = $"Every day at {TriggerText.FormatTime(time)}";
            var made = at with { Title = text, Note = at.Title, Make = now => WhenThisRuns.WithTime(at.Make!(now), time) };
            if (words.Where(w => Time(w) is null).All(w => Matches(made, w)))
                found.Add(made);
        }
        else
        {
            found.AddRange(Singles.Where(c => words.All(w => Matches(c, w)))
                .OrderBy(c => words.All(w => $" {c.Title}".Contains(" " + w, StringComparison.OrdinalIgnoreCase)) ? 0
                    : words.All(w => c.Title.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 2));
        }
        return found.Count == 0 ? [] : [new("Matches", found)];
    }

    /// <summary>The glyph of a schedule or event: its tile's.</summary>
    public static string Glyph(Trigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        if (trigger is ScheduleTrigger)
            return Groups[0].Choices[WhenThisRuns.KindOf(trigger)].Glyph;
        var name = trigger is EventTrigger e ? e.Name : EngineStartTrigger.Name;
        return Groups.SelectMany(g => g.Choices).FirstOrDefault(c => c.Events.Contains(name))?.Glyph ?? "\uE945";
    }

    private static StartChoice Schedule(int kind, string note, string glyph, string keywords) =>
        new(WhenThisRuns.Kinds[kind], note, glyph, now => WhenThisRuns.Create(kind, now), keywords);

    private static StartChoice Tile(string title, string note, string glyph, string keywords, params string[] events) =>
        new(title, note, glyph, _ => Make(events[0]), keywords) { Events = [.. events] };

    private static Trigger Make(string name) => name == EngineStartTrigger.Name ? new EngineStartTrigger() : WhenThisRuns.NewEvent(name);

    /// <summary>A tile's events one by one, in their own words, and the networks people look for by name.</summary>
    private static IEnumerable<StartChoice> Single(StartChoice tile)
    {
        if (tile.Events.Count == 0)
        {
            yield return tile;
            yield break;
        }
        foreach (var name in tile.Events)
        {
            yield return One(Make(name));
            if (TriggerText.IsNetworkEvent(name))
            {
                yield return One(WhenThisRuns.WithConnection(Make(name), WhenThisRuns.WiFiConnection));
                yield return One(WhenThisRuns.WithConnection(Make(name), WhenThisRuns.CableConnection));
            }
        }

        StartChoice One(Trigger made) => tile with { Title = WhenThisRuns.Sentence(made), Note = tile.Title, Make = _ => made, Keywords = $"{tile.Note} {tile.Keywords}" };
    }

    private static TimeOnly? Time(string word) =>
        TimeOnly.TryParseExact(word, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    private static bool Matches(StartChoice choice, string word) =>
        $"{choice.Title} {choice.Note} {choice.Keywords}".Contains(word, StringComparison.OrdinalIgnoreCase);
}
