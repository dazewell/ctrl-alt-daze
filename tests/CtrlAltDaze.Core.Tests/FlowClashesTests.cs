using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Tests;

/// <summary>T32.2, D-195: conditions that contradict what starts the flow. Each rule for and against.</summary>
public sealed class FlowClashesTests
{
    private static StepNode Check(string step, params (string Name, string Value)[] with) =>
        new("if1", step) { With = new(with.Select(w => new KeyValuePair<string, ParamValue>(w.Name, new ScalarParam(w.Value)))) };

    private static Flow Made(Trigger trigger, params StepNode[] own) => new("f", "F", []) { Triggers = [trigger with { OnlyIf = [.. own] }] };

    private static FlowClash? One(Trigger trigger, StepNode check) => FlowClashes.Find(Made(trigger, check)).SingleOrDefault();

    [Theory]
    [InlineData("session.away", "5m", "idle", true)]
    [InlineData("session.away", null, "idle", true)] // 5m is the default
    [InlineData("session.away", "4m", "idle", false)]
    [InlineData("session.away", "3m", "idle", false)]
    [InlineData("session.away", "5m", "active", false)]
    [InlineData("session.away", "{ask.answer}", "idle", false)] // only a run knows
    [InlineData("session.lock", "5m", "idle", false)]
    public void SteppingAwayComesBeforeALongIdleTime(string name, string? idle, string mode, bool clashes)
    {
        var check = idle is null ? Check("pc.idle", ("is", mode)) : Check("pc.idle", ("for", idle), ("is", mode));

        var clash = One(new EventTrigger(name), check);

        Assert.Equal(clashes, clash is not null);
        if (clash is null)
            return;
        Assert.Contains("about 4 minutes", clash.Why);
        Assert.Equal("Use 3 minutes", clash.Fix);
        Assert.Equal("3m", ((ScalarParam)clash.Fixed!.With["for"]).Text);
        Assert.Null(One(new EventTrigger(name), clash.Fixed));
    }

    [Theory]
    [InlineData("power.battery", "power.source", "pluggedIn", true)]
    [InlineData("power.battery", "power.source", "onBattery", false)]
    [InlineData("power.battery", "power.source", null, true)] // plugged in is the default
    [InlineData("power.ac", "power.source", "onBattery", true)]
    [InlineData("power.ac", "power.source", "pluggedIn", false)]
    [InlineData("session.lock", "pc.locked", "unlocked", true)]
    [InlineData("session.lock", "pc.locked", "locked", false)]
    [InlineData("session.unlock", "pc.locked", "locked", true)]
    [InlineData("session.unlock", "pc.locked", "unlocked", false)]
    [InlineData("power.resume", "pc.locked", "unlocked", false)]
    public void AnEventThatMeansTheOppositeClashesAndTheFixTurnsItRound(string name, string step, string? value, bool clashes)
    {
        var clash = One(new EventTrigger(name), value is null ? Check(step) : Check(step, ("is", value)));

        Assert.Equal(clashes, clash is not null);
        if (clash is not null)
            Assert.Null(One(new EventTrigger(name), clash.Fixed!));
    }

    [Theory]
    [InlineData(Days.Weekdays, "weekends", null, null, "inside", true)]
    [InlineData(Days.Daily, "weekends", null, null, "inside", false)] // some of its days
    [InlineData(Days.Weekdays, "weekdays", null, null, "outside", true)]
    [InlineData(Days.Daily, "daily", "07:00", "09:00", "inside", true)]
    [InlineData(Days.Daily, "daily", "07:00", "09:00", "outside", false)]
    [InlineData(Days.Daily, "daily", "22:00", "06:00", "inside", false)]
    [InlineData(Days.Daily, "daily", "22:30", "23:00", "inside", false)] // From is in it
    [InlineData(Days.Daily, "daily", "22:00", "22:30", "inside", true)] // To isn't
    [InlineData(Days.Daily, "daily", "late", "23:00", "inside", false)] // an error of its own
    public void AScheduleClashesWithATimeThatRulesOutAllOfIt(Days days, string checkDays, string? from, string? to, string mode, bool clashes)
    {
        List<(string, string)> with = [("days", checkDays), ("is", mode)];
        if (from is not null)
            with.AddRange([("from", from), ("to", to!)]);

        var clash = One(new AtTrigger(new TimeOnly(22, 30), days), Check("time.check", [.. with]));

        Assert.Equal(clashes, clash is not null);
        Assert.Null(clash?.Fixed);
    }

    [Theory]
    [InlineData(120, "09:00", "18:00", "10:00", "10:30", true)] // 9, 11, 13…
    [InlineData(120, "09:00", "18:00", "11:00", "11:30", false)]
    [InlineData(60, "22:00", "02:00", "01:00", "01:30", false)] // past midnight
    [InlineData(60, null, null, "10:05", "10:55", true)]
    [InlineData(1, null, null, "10:05", "10:06", false)]
    public void ARepeatingScheduleIsJudgedByItsTimes(int minutes, string? from, string? to, string after, string before, bool clashes)
    {
        TimeOnly? Read(string? text) => text is null ? null : TimeOnly.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(clashes, One(new EveryTrigger(TimeSpan.FromMinutes(minutes), Read(from), Read(to)), Check("time.check", ("from", after), ("to", before))) is not null);
    }

    [Fact]
    public void ADateIsJudgedByItsOwnDay()
    {
        var saturday = new OnceTrigger(new DateTime(2026, 12, 26, 9, 0, 0));
        Assert.NotNull(One(saturday, Check("time.check", ("days", "weekdays"))));
        Assert.Null(One(saturday, Check("time.check", ("days", "weekends"))));
    }

    [Fact]
    public void ACheckThatKeepsTryingOrIsOffIsLeftAlone()
    {
        var check = Check("pc.idle");
        Assert.Null(One(new EventTrigger("session.away"), check with { RetryFor = TimeSpan.FromMinutes(5) }));
        Assert.Null(One(new EventTrigger("session.away"), check with { RetryCount = 3 }));
        Assert.Null(One(new EventTrigger("session.away"), check with { Enabled = false }));
    }

    [Fact]
    public void TheFlowsOwnConditionsCountForEachStart()
    {
        var flow = new Flow("f", "F", [])
        {
            Triggers = [new EventTrigger("session.unlock"), new EventTrigger("session.lock") { OnlyIf = [Check("power.source"), Check("pc.locked", ("is", "unlocked"))] }],
            OnlyIf = [Check("network.wifi"), Check("pc.locked")],
        };

        Assert.Equal([(0, true, 1), (1, false, 1)], FlowClashes.Find(flow).Select(c => (c.Start, c.OfFlow, c.Check)));
    }
}
