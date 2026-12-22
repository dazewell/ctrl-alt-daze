using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Runs;

/// <summary>
/// What an event brought to the run it started (T24.6, D-178): <paramref name="Detail"/> is the device, network, file or flow it is
/// about, <paramref name="Event"/> the event's name, <paramref name="File"/> a file's name (a long path is cut in the detail). Empty when something else started the run.
/// </summary>
public readonly record struct StartedBy(string? Detail, string? Event = null, string? File = null)
{
    public static implicit operator StartedBy(string? detail) => new(detail);

    /// <summary>The run value <paramref name="name"/> (<c>device</c>, <c>file</c>, …): the detail when the event is of that kind, else "".</summary>
    public string Value(string name)
    {
        var detail = Detail ?? "";
        if (name == StepValues.RunEvent)
            return detail;
        if (!StepValues.EventGives(Event, name))
            return "";
        if (name != StepValues.RunFileName)
            return detail;
        var path = File ?? detail;
        return path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
    }
}
