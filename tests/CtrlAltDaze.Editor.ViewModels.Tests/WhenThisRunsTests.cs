using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>M20 T20.6: the sentences and the pure edits behind the "When this runs" card (DESIGN §5).</summary>
public sealed class WhenThisRunsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(Days.Weekdays, "Weekdays at 22:30")]
    [InlineData(Days.Daily, "Every day at 22:30")]
    [InlineData(Days.Weekends, "Weekends at 22:30")]
    [InlineData(Days.Mon, "Mondays at 22:30")]
    [InlineData(Days.Mon | Days.Fri, "Mondays and Fridays at 22:30")]
    [InlineData(Days.Mon | Days.Wed | Days.Sun, "Mondays, Wednesdays and Sundays at 22:30")]
    public void AtSentences(Days days, string expected) =>
        Assert.Equal(expected, WhenThisRuns.Sentence(new AtTrigger(new TimeOnly(22, 30), days)));

    [Theory]
    [InlineData(60, "Every hour")]
    [InlineData(120, "Every 2 hours")]
    [InlineData(1, "Every minute")]
    [InlineData(90, "Every 90 minutes")]
    public void EverySentences(int minutes, string expected) =>
        Assert.Equal(expected, WhenThisRuns.Sentence(new EveryTrigger(TimeSpan.FromMinutes(minutes))));

    [Fact]
    public void EveryWithAWindowAndOnceSentences()
    {
        Assert.Equal("Every 2 hours from 09:00 to 18:00",
            WhenThisRuns.Sentence(new EveryTrigger(TimeSpan.FromHours(2), new TimeOnly(9, 0), new TimeOnly(18, 0))));
        Assert.Equal("Once, 1 Dec 2026 at 09:30", WhenThisRuns.Sentence(new OnceTrigger(new DateTime(2026, 12, 1, 9, 30, 0))));
    }

    [Fact]
    public void EventSentencesAndTheirConditions()
    {
        Assert.Equal("When the PC is unlocked", WhenThisRuns.Sentence(new EventTrigger("session.unlock")));
        Assert.Equal("When the PC is unlocked, only if on battery", WhenThisRuns.Sentence(new EventTrigger("session.unlock") { OnlyIf = [ConditionsEditorTests.OnBattery] }));
        Assert.Equal("When Ctrl Alt Daze starts", WhenThisRuns.Sentence(new EngineStartTrigger()));
    }

    [Fact]
    public void FlowEventSentencesNameTheFlowAndEditsKeepItAcrossFinishedAndFailed()
    {
        Assert.Equal("When a flow finishes", WhenThisRuns.Sentence(new EventTrigger("flow.finished")));
        Assert.Equal("When a flow fails", WhenThisRuns.Sentence(new EventTrigger("flow.failed")));
        Assert.Equal("When 'Headphones' fails", WhenThisRuns.Sentence(new EventTrigger("flow.failed") { Flow = "hp" }, id => id == "hp" ? "Headphones" : null));
        Assert.Equal("When 'hp' finishes", WhenThisRuns.Sentence(new EventTrigger("flow.finished") { Flow = "hp" }));
        Assert.Contains(WhenThisRuns.EventGroups, g => g.Title == "Flows" && g.Events.Count == 2);

        var picked = WhenThisRuns.WithFlow(new EventTrigger("flow.finished"), " hp ");
        Assert.Equal(new EventTrigger("flow.finished") { Flow = "hp" }, picked);
        Assert.Equal(new EventTrigger("flow.failed") { Flow = "hp" }, WhenThisRuns.WithEvent(picked, "flow.failed"));
        Assert.Equal(new EventTrigger("flow.finished"), WhenThisRuns.WithFlow(picked, ""));
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.WithFlow(new EventTrigger("session.lock"), "hp"));
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.WithEvent(picked, "session.lock"));
    }

    [Fact]
    public void WindowsEventSentencesSayWhatWindowsLogsAndTheEditsFillTheTrigger()
    {
        Assert.Equal("When Windows logs an event", WhenThisRuns.Sentence(new EventTrigger("windows.event") { Log = "System" }));
        Assert.Equal("When Windows logs event 1 from 'Microsoft-Windows-Power-Troubleshooter'",
            WhenThisRuns.Sentence(new EventTrigger("windows.event") { Log = "System", Source = "Microsoft-Windows-Power-Troubleshooter", EventId = 1 }));
        Assert.Equal("When Windows logs event 6005 in 'System'", WhenThisRuns.Sentence(new EventTrigger("windows.event") { Log = "System", EventId = 6005 }));
        Assert.Equal("When Windows logs a matching event", WhenThisRuns.Sentence(new EventTrigger("windows.event") { Query = "<QueryList/>" }));
        Assert.Contains(WhenThisRuns.EventGroups, g => g.Title == "Windows" && g.Events.Count == 1);

        var picked = WhenThisRuns.WithEvent(new EventTrigger("session.lock"), "windows.event");
        Assert.Equal(new EventTrigger("windows.event") { Log = "System" }, picked); // the usual log is filled in
        picked = WhenThisRuns.WithEventId(WhenThisRuns.WithSource(picked, " Microsoft-Windows-Kernel-Power "), " 42 ");
        Assert.Equal(new EventTrigger("windows.event") { Log = "System", Source = "Microsoft-Windows-Kernel-Power", EventId = 42 }, picked);
        Assert.Equal(42, ((EventTrigger)WhenThisRuns.WithEventId(picked, "4x")).EventId); // a typo keeps the number: never "any event"
        Assert.Null(((EventTrigger)WhenThisRuns.WithEventId(picked, " ")).EventId);
        Assert.Equal(new EventTrigger("windows.event") { Log = "System" }, WhenThisRuns.NewEvent("windows.event"));
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.NewEvent("session.lock"));
        Assert.Equal("*[System[EventID=1]]", ((EventTrigger)WhenThisRuns.WithQuery(picked, " *[System[EventID=1]] ")).Query);
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.WithLog(new EventTrigger("session.lock"), "System"));
    }

    [Fact]
    public void FileEventSentencesNameTheFolderAndTheEditsKeepItAcrossTheThreeEvents()
    {
        Assert.Equal("When a file appears in a folder", WhenThisRuns.Sentence(new EventTrigger("file.created")));
        Assert.Equal("When a file appears in 'Downloads' (*.pdf)", WhenThisRuns.Sentence(new EventTrigger("file.created") { Path = @"%USERPROFILE%\Downloads\", Filter = "*.pdf" }));
        Assert.Equal("When a file is removed from 'Scans'", WhenThisRuns.Sentence(new EventTrigger("file.deleted") { Path = @"D:\Scans" }));
        Assert.Contains(WhenThisRuns.EventGroups, g => g.Title == "Files" && g.Events.Count == 3);
        Assert.All(WhenThisRuns.EventGroups.SelectMany(g => g.Events).Where(e => TriggerText.IsFileEvent(e.Name)),
            e => Assert.DoesNotContain("node", e.Sentence, StringComparison.OrdinalIgnoreCase));

        var picked = WhenThisRuns.WithFilter(WhenThisRuns.WithFolder(new EventTrigger("file.created"), @" C:\In "), " *.txt ");
        Assert.Equal(new EventTrigger("file.created") { Path = @"C:\In", Filter = "*.txt" }, picked);
        Assert.Equal(new EventTrigger("file.changed") { Path = @"C:\In", Filter = "*.txt" }, WhenThisRuns.WithEvent(picked, "file.changed"));
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.WithEvent(picked, "session.lock"));
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.WithFolder(new EventTrigger("session.lock"), @"C:\In"));
    }

    [Fact]
    public void NetworkSentencesSayWhichConnection()
    {
        Assert.Equal("When the network connects", WhenThisRuns.Sentence(new EventTrigger("network.connected")));
        Assert.Equal("When a cable is plugged in", WhenThisRuns.Sentence(new EventTrigger("network.connected") { Via = NetworkVia.Cable }));
        Assert.Equal("When a cable is unplugged", WhenThisRuns.Sentence(new EventTrigger("network.disconnected") { Via = NetworkVia.Cable }));
        Assert.Equal("When Wi-Fi connects", WhenThisRuns.Sentence(new EventTrigger("network.connected") { Via = NetworkVia.WiFi }));
        Assert.Equal("When Wi-Fi 'Home' connects", WhenThisRuns.Sentence(new EventTrigger("network.connected") { Ssid = "Home" }));
        Assert.Equal("When Wi-Fi 'Home' disconnects, only if on battery",
            WhenThisRuns.Sentence(new EventTrigger("network.disconnected") { Via = NetworkVia.WiFi, Ssid = "Home", OnlyIf = [ConditionsEditorTests.OnBattery] }));
    }

    [Fact]
    public void DeviceSentencesNameTheDeviceAndEditsKeepItAcrossConnectAndDisconnect()
    {
        Assert.Equal("When 'Xbox' is connected", WhenThisRuns.Sentence(new EventTrigger("device.added") { Device = "Xbox" }));
        Assert.Equal("When the default sound device changes to 'headphones'", WhenThisRuns.Sentence(new EventTrigger("audio.default-changed") { Device = "headphones" }));

        Trigger t = WhenThisRuns.WithDevice(new EventTrigger("device.added"), "  Xbox ");
        Assert.Equal(new EventTrigger("device.added") { Device = "Xbox" }, t);
        Assert.Equal(new EventTrigger("device.removed") { Device = "Xbox" }, WhenThisRuns.WithEvent(t, "device.removed"));
        Assert.Equal(new EventTrigger("device.added"), WhenThisRuns.WithDevice(t, " "));
        Assert.Equal(new EventTrigger("session.lock"), WhenThisRuns.WithDevice(new EventTrigger("session.lock"), "Xbox"));
    }

    [Fact]
    public void ConnectionEditsKeepTheFiltersConsistent()
    {
        Trigger t = new EventTrigger("network.connected") { OnlyIf = [ConditionsEditorTests.OnBattery] };
        t = WhenThisRuns.WithConnection(t, WhenThisRuns.WiFiConnection);
        t = WhenThisRuns.WithNetworkName(t, "  Home ");
        Assert.Equal(new EventTrigger("network.connected") { OnlyIf = [ConditionsEditorTests.OnBattery], Via = NetworkVia.WiFi, Ssid = "Home" }, t);

        t = WhenThisRuns.WithEvent(t, "network.disconnected"); // the other network event keeps the choice
        Assert.Equal(new EventTrigger("network.disconnected") { OnlyIf = [ConditionsEditorTests.OnBattery], Via = NetworkVia.WiFi, Ssid = "Home" }, t);

        Assert.Equal(new EventTrigger("network.disconnected") { OnlyIf = [ConditionsEditorTests.OnBattery], Via = NetworkVia.Cable }, WhenThisRuns.WithConnection(t, WhenThisRuns.CableConnection));
        Assert.Equal(new EventTrigger("network.disconnected") { OnlyIf = [ConditionsEditorTests.OnBattery] }, WhenThisRuns.WithConnection(t, WhenThisRuns.AnyConnection));
        Assert.Equal(new EventTrigger("network.disconnected") { OnlyIf = [ConditionsEditorTests.OnBattery], Via = NetworkVia.WiFi }, WhenThisRuns.WithNetworkName(t, " "));
        Assert.Equal(new EventTrigger("session.unlock") { OnlyIf = [ConditionsEditorTests.OnBattery] }, WhenThisRuns.WithEvent(t, "session.unlock")); // filters don't follow out
        Assert.Equal(WhenThisRuns.WiFiConnection, WhenThisRuns.ConnectionIndex(new EventTrigger("network.connected") { Ssid = "Home" }));

        var unlock = new EventTrigger("session.unlock");
        Assert.Same(unlock, WhenThisRuns.WithConnection(unlock, WhenThisRuns.CableConnection));
        Assert.Same(unlock, WhenThisRuns.WithNetworkName(unlock, "Home"));
    }

    [Fact]
    public void EveryEventInCoreHasASentenceAndIsInThePicker()
    {
        foreach (var name in TriggerText.Events)
        {
            Assert.Contains(WhenThisRuns.EventChoices, c => c.Name == name);
            Assert.StartsWith("When ", WhenThisRuns.Event(name));
        }
        Assert.Equal(TriggerText.Events.Count + 1, WhenThisRuns.EventChoices.Count); // + engine start
    }

    [Fact]
    public void NextLineSaysTodayTomorrowWeekdayOrDate()
    {
        var now = new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 8)));
        string Text(DateTime local) => WhenThisRuns.NextText(new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)), now);
        Assert.Equal("Next: today 22:30", Text(new DateTime(2026, 11, 8, 22, 30, 0)));
        Assert.Equal("Next: tomorrow 09:00", Text(new DateTime(2026, 11, 9, 9, 0, 0)));
        Assert.Equal("Next: Wed 09:00", Text(new DateTime(2026, 11, 11, 9, 0, 0)));
        Assert.Equal("Next: 3 Dec 09:00", Text(new DateTime(2026, 12, 3, 9, 0, 0)));
        Assert.Equal("Next: never", WhenThisRuns.NextText(null, now));
    }

    [Fact]
    public void ANewScheduleChoosesWhatToDoWhenMissedNow()
    {
        foreach (var kind in new[] { WhenThisRuns.AtKind, WhenThisRuns.EveryKind, WhenThisRuns.OnceKind })
        {
            var made = Assert.IsAssignableFrom<ScheduleTrigger>(WhenThisRuns.Create(kind, Now));
            Assert.Equal(IfMissed.Run, made.IfMissed);
            Assert.Equal(TimeSpan.FromMinutes(10), made.Grace);
        }
        Assert.IsType<EventTrigger>(WhenThisRuns.Create(WhenThisRuns.EventKind, Now));
    }

    [Fact]
    public void ChangingTheKindKeepsTheMissedChoiceAndOnlyWhereTheyApply()
    {
        var at = new AtTrigger(new TimeOnly(8, 0), Days.Weekdays) { IfMissed = IfMissed.Skip, Grace = TimeSpan.FromMinutes(3) };
        var every = Assert.IsType<EveryTrigger>(WhenThisRuns.ChangeKind(at, WhenThisRuns.EveryKind, Now));
        Assert.Equal(IfMissed.Skip, every.IfMissed);
        Assert.Equal(TimeSpan.FromMinutes(3), every.Grace);
        var ev = Assert.IsType<EventTrigger>(WhenThisRuns.ChangeKind(every, WhenThisRuns.EventKind, Now));
        Assert.Empty(ev.OnlyIf);
        var back = Assert.IsType<AtTrigger>(WhenThisRuns.ChangeKind(ev with { OnlyIf = [ConditionsEditorTests.OnBattery] }, WhenThisRuns.AtKind, Now));
        Assert.Equal([ConditionsEditorTests.OnBattery], back.OnlyIf); // conditions hold for a schedule too
        Assert.Same(at, WhenThisRuns.ChangeKind(at, WhenThisRuns.AtKind, Now));
    }

    [Fact]
    public void DaysToggleButTheLastOneStays()
    {
        Trigger t = new AtTrigger(new TimeOnly(8, 0), Days.Mon | Days.Tue);
        t = WhenThisRuns.ToggleDay(t, 2); // Wed on
        Assert.Equal(Days.Mon | Days.Tue | Days.Wed, ((AtTrigger)t).Days);
        t = WhenThisRuns.ToggleDay(WhenThisRuns.ToggleDay(WhenThisRuns.ToggleDay(t, 0), 1), 2);
        Assert.Equal(Days.Wed, ((AtTrigger)t).Days); // the last: refused
        Assert.Equal(Days.Wed, ((AtTrigger)WhenThisRuns.ToggleDay(t, 2)).Days);
    }

    [Fact]
    public void IntervalAndWindowEditsStayValid()
    {
        Trigger t = new EveryTrigger(TimeSpan.FromHours(1));
        Assert.Equal(EveryTrigger.MinInterval, ((EveryTrigger)WhenThisRuns.WithInterval(t, TimeSpan.Zero)).Interval);
        t = WhenThisRuns.WithWindow(t, true);
        Assert.Equal(new TimeOnly(9, 0), ((EveryTrigger)t).From);
        Assert.Equal(new TimeOnly(18, 0), ((EveryTrigger)t).To);
        var same = (EveryTrigger)WhenThisRuns.WithWindowTimes(t, null, new TimeOnly(9, 0));
        Assert.NotEqual(same.From, same.To); // a window of no length would be ignored by the validator
        var off = (EveryTrigger)WhenThisRuns.WithWindow(t, false);
        Assert.Null(off.From);
        Assert.Null(off.To);
    }

    [Fact]
    public void MissedRunsAreForSchedules()
    {
        var ev = new EventTrigger("power.resume");
        var at = new AtTrigger(new TimeOnly(8, 0), Days.Daily);
        Assert.Equal(TimeSpan.FromMinutes(1440), ((AtTrigger)WhenThisRuns.WithGrace(at, 99999)).Grace);
        Assert.Equal(IfMissed.Skip, ((AtTrigger)WhenThisRuns.WithIfMissed(at, IfMissed.Skip)).IfMissed);
        Assert.Same(ev, WhenThisRuns.WithIfMissed(ev, IfMissed.Skip));
    }

    [Fact]
    public void EventPickerSwitchesBetweenEngineStartAndNamedEvents()
    {
        var start = WhenThisRuns.WithEvent(new EventTrigger("session.lock") { OnlyIf = [ConditionsEditorTests.OnBattery] }, EngineStartTrigger.Name);
        Assert.IsType<EngineStartTrigger>(start);
        Assert.Equal([ConditionsEditorTests.OnBattery], start.OnlyIf);
        var back = Assert.IsType<EventTrigger>(WhenThisRuns.WithEvent(start, "display.changed"));
        Assert.Equal("display.changed", back.Name);
        Assert.Equal([ConditionsEditorTests.OnBattery], back.OnlyIf);
    }

    [Fact]
    public void ChipTipListsEverySentence()
    {
        Trigger[] triggers = [new AtTrigger(new TimeOnly(22, 30), Days.Weekdays), new EventTrigger("session.unlock")];
        Assert.True(WhenThisRuns.HasSchedule(triggers));
        Assert.True(WhenThisRuns.HasEvent(triggers));
        Assert.Equal("Weekdays at 22:30; When the PC is unlocked", WhenThisRuns.ChipTip(triggers));
        Assert.False(WhenThisRuns.HasSchedule([new EventTrigger("session.lock")]));
    }
}
