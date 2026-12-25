using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-160: <c>windows.event</c> triggers: reading, the log / source / eventId / query rules, the query Windows gets.</summary>
public class WindowsEventTriggerTests
{
    private const string Head = "version: 1\nflows:\n  wake:\n    nodes: []\n    triggers:\n";

    private const string TaskSchedulerQuery =
        "<QueryList>\n  <Query Id=\"0\" Path=\"System\">\n    <Select Path=\"System\">\n" +
        "      *[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]\n    </Select>\n  </Query>\n</QueryList>";

    [Fact]
    public void AWindowsEventRoundTripsWithItsLogSourceAndNumber()
    {
        var load = ConfigYaml.Load(Head + "      - { on: windows.event, log: ' System ', source: Microsoft-Windows-Power-Troubleshooter, eventId: 1 }\n" +
            "      - { on: windows.event, log: Application, query: '*[System[EventID=1000]]' }\n");

        Assert.Empty(load.Problems);
        Assert.Equal(
            [
                new EventTrigger("windows.event") { Log = "System", Source = "Microsoft-Windows-Power-Troubleshooter", EventId = 1 },
                new EventTrigger("windows.event") { Log = "Application", Query = "*[System[EventID=1000]]" },
            ],
            load.Config!.Flows[0].Triggers);
        Assert.Equal(load.Config, ConfigYaml.Load(ConfigYaml.Save(load.Config)).Config);
    }

    [Fact]
    public void AQueryPastedFromTaskSchedulerNeedsNoLog()
    {
        var yaml = Head + "      - on: windows.event\n        query: |\n" + string.Join("\n", TaskSchedulerQuery.Split('\n').Select(l => "          " + l)) + "\n";

        var load = ConfigYaml.Load(yaml);

        Assert.Empty(load.Problems);
        var trigger = Assert.IsType<EventTrigger>(Assert.Single(load.Config!.Flows[0].Triggers));
        var (log, query) = TriggerText.WindowsEventQuery(trigger)!.Value;
        Assert.Null(log);
        Assert.StartsWith("<QueryList>", query, StringComparison.Ordinal);
        Assert.Equal(load.Config, ConfigYaml.Load(ConfigYaml.Save(load.Config)).Config);
    }

    [Theory]
    [InlineData("{ on: windows.event, source: X }", "log names the Windows log")]
    [InlineData("{ on: windows.event, log: System }", "Say which events")]
    [InlineData("{ on: windows.event, log: Security, eventId: 4624 }", "administrator")]
    [InlineData("{ on: windows.event, log: 'Sys<tem', eventId: 1 }", "isn't a Windows log name")]
    [InlineData("{ on: windows.event, log: System, source: \"a'b\" }", "isn't a source name")]
    [InlineData("{ on: windows.event, log: System, eventId: 70000 }", "0 to 65535")]
    [InlineData("{ on: windows.event, log: System, eventId: 1, query: '*' }", "not both")]
    [InlineData("{ on: windows.event, log: System, query: '<QueryList><Query/></QueryList>' }", "names its own log")]
    [InlineData("{ on: session.lock, log: System }", "only go with windows.event")]
    [InlineData("{ on: session.lock, eventId: 1 }", "only go with windows.event")]
    public void AWindowsEventThatDoesNotAddUpIsKeptAndTheValidatorSaysItIsIgnored(string trigger, string expected)
    {
        var load = ConfigYaml.Load(Head + $"      - {trigger}\n      - {{ on: session.unlock }}\n");

        // Kept as written (the editor saves a half-filled row): a reload and the next save must not lose it.
        Assert.Empty(load.Problems);
        Assert.Equal(2, load.Config!.Flows[0].Triggers.Count);
        Assert.Equal(load.Config, ConfigYaml.Load(ConfigYaml.Save(load.Config)).Config);
        var problem = Assert.Single(ConfigValidator.Validate(load.Config), p => p.Path == "flows.wake.triggers[0]");
        Assert.Equal(Severity.Warning, problem.Severity);
        Assert.Contains(expected, problem.Message, StringComparison.Ordinal);
        Assert.Contains("This way to start is ignored.", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEventIdThatIsNotANumberIsAProblemOnThatTriggerOnly()
    {
        var load = ConfigYaml.Load(Head + "      - { on: windows.event, log: System, eventId: one }\n      - { on: session.unlock }\n");

        Assert.Contains(load.Problems, p => p.Message.Contains("isn't a number", StringComparison.Ordinal));
        Assert.Equal([new EventTrigger("session.unlock")], load.Config!.Flows[0].Triggers);
    }

    [Theory]
    [InlineData("Microsoft-Windows-Power-Troubleshooter", 1, "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]")]
    [InlineData("Microsoft-Windows-Kernel-Power", null, "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power']]]")]
    [InlineData(null, 6005, "*[System[EventID=6005]]")]
    public void SourceAndNumberBecomeTheQueryEventViewerWrites(string? source, int? id, string expected)
    {
        var (log, query) = TriggerText.WindowsEventQuery(new EventTrigger("windows.event") { Log = "System", Source = source, EventId = id })!.Value;

        Assert.Equal("System", log);
        Assert.Equal(expected, query);
    }

    [Fact]
    public void TheSameQueryIsOneKeyAndAnotherLogIsAnother()
    {
        var a = new EventTrigger("windows.event") { Log = "System", EventId = 1 };
        var b = new EventTrigger("windows.event") { Log = "System", Query = "*[System[EventID=1]]" };
        var c = new EventTrigger("windows.event") { Log = "Application", EventId = 1 };

        Assert.Equal(TriggerText.WindowsEventKey(a), TriggerText.WindowsEventKey(b));
        Assert.NotEqual(TriggerText.WindowsEventKey(a), TriggerText.WindowsEventKey(c));
        Assert.Null(TriggerText.WindowsEventKey(new EventTrigger("windows.event") { Log = "System" }));
    }

    [Fact]
    public void AnEditedModelWithAWrongWindowsEventIsAValidatorWarning()
    {
        var load = ConfigYaml.Load(Head + "      - { on: windows.event, log: System, eventId: 1 }\n");
        var flow = load.Config!.Flows[0];
        var config = load.Config with { Flows = new([flow with { Triggers = new([new EventTrigger("windows.event") { Log = "Security", EventId = 4624 }]) }]) };

        var problems = ConfigValidator.Validate(config);

        Assert.Contains(problems, p => p.Severity == Severity.Warning && p.Path == "flows.wake.triggers[0]" && p.Message.Contains("administrator", StringComparison.Ordinal));
    }

    [Fact]
    public void HistoryNamesAWindowsEvent() =>
        Assert.Equal("Event · Windows logged an event", TriggerText.Describe(new EventTrigger("windows.event") { Log = "System", EventId = 1 }));
}
