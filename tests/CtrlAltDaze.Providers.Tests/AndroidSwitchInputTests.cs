using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Providers.Android;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Tests;

public class AndroidSwitchInputTests
{
    // Trimmed from a TCL QM6K (Google TV, Android 14): both lists repeat the hardware, CEC-less HDMI ports, composite has no input.
    private const string TclDump = """
        TvInputHardwareManager Info:
          mConnections: deviceId -> Connection
            15: Connection{ mHardwareInfo: TvInputHardwareInfo {id=15, type=9, audio_type=0, audio_addr=null, hdmi_port=1, cable_connection_status=2}, mInfo: null }
          mHardwareList:
            TvInputHardwareInfo {id=1, type=2, audio_type=0, audio_addr=null, cable_connection_status=1}
            TvInputHardwareInfo {id=2, type=2, audio_type=0, audio_addr=null, cable_connection_status=1}
            TvInputHardwareInfo {id=3, type=3, audio_type=0, audio_addr=null, cable_connection_status=2}
            TvInputHardwareInfo {id=15, type=9, audio_type=0, audio_addr=null, hdmi_port=1, cable_connection_status=2}
            TvInputHardwareInfo {id=16, type=9, audio_type=0, audio_addr=null, hdmi_port=2, cable_connection_status=2}
            TvInputHardwareInfo {id=17, type=9, audio_type=0, audio_addr=null, hdmi_port=3, cable_connection_status=2}
          mHdmiDeviceList:
          mHardwareInputIdMap: deviceId -> inputId
            2: com.tcl.tvinput/.TunerInputService/HW2
            15: com.tcl.tvinput/.TvPassThroughService/HW15
            16: com.tcl.tvinput/.TvPassThroughService/HW16
            17: com.tcl.tvinput/.TvPassThroughService/HW17
          mHdmiInputIdMap: id -> inputId
          mInputMap: inputId -> inputInfo
        """;

    private sealed class ScriptedAdb(string dump, string start = "Starting: Intent { act=android.intent.action.VIEW }") : IAdb
    {
        public List<string> Shells { get; } = [];

        public Task<AdbResult> RunAsync(string adb, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            if (args[0] == "connect")
                return Task.FromResult(new AdbResult(0, "connected to " + args[1] + "\n", ""));
            Shells.Add(args[^1]);
            return Task.FromResult(new AdbResult(0, args[^1].StartsWith("dumpsys", StringComparison.Ordinal) ? dump : start, ""));
        }
    }

    private static readonly AndroidDevice Tv = new("tv", "tv.lan:5555", new([]));

    private static Task Run(ScriptedAdb adb, string input) =>
        new AndroidSwitchInputProvider(new AndroidRemote(adb, TimeProvider.System))
            .ExecuteAsync(Steps.Context("android.switchInput", [("device", "tv"), ("input", input)]) with { Library = new Library { Android = [Tv] } },
                TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("hdmi2", "com.tcl.tvinput%2F.TvPassThroughService%2FHW16")]
    [InlineData("tuner", "com.tcl.tvinput%2F.TunerInputService%2FHW2")]
    public async Task OpensThePassthroughAddressOfThatHardwaresInput(string input, string encoded)
    {
        var adb = new ScriptedAdb(TclDump);
        await Run(adb, input);
        Assert.Equal(["dumpsys tv_input", $"am start -a android.intent.action.VIEW -d 'content://android.media.tv/passthrough/{encoded}'"], adb.Shells);
    }

    [Fact]
    public async Task AlreadyOnThatInputIsDone() =>
        await Run(new ScriptedAdb(TclDump, "Warning: Activity not started, its current task has been brought to the front"), "hdmi1");

    [Fact]
    public async Task APortTheTvLacksNamesTheOnesItHas()
    {
        var adb = new ScriptedAdb(TclDump);
        var failure = await Assert.ThrowsAsync<StepFailedException>(() => Run(adb, "hdmi4"));
        Assert.Equal("\"tv\" has no HDMI 4. It has: HDMI 1, HDMI 2, HDMI 3, TV tuner.", failure.Message);
        Assert.Single(adb.Shells);
    }

    [Fact]
    public async Task ADeviceWithoutTvInputsSaysSo()
    {
        var failure = await Assert.ThrowsAsync<StepFailedException>(() => Run(new ScriptedAdb("Can't find service: tv_input\n"), "hdmi1"));
        Assert.StartsWith("\"tv\" lists no HDMI inputs over adb", failure.Message);
    }

    [Fact]
    public async Task NoAppToOpenTheInputIsAFailure()
    {
        var failure = await Assert.ThrowsAsync<StepFailedException>(() => Run(new ScriptedAdb(TclDump, "Error: Activity not started, unable to resolve Intent"), "hdmi1"));
        Assert.StartsWith("No app on \"tv\" switches its inputs", failure.Message);
    }

    [Fact]
    public async Task AWordThatIsntAnInputSendsNothing()
    {
        var adb = new ScriptedAdb(TclDump);
        await Assert.ThrowsAsync<StepFailedException>(() => Run(adb, "hdmi; reboot"));
        Assert.Empty(adb.Shells);
    }
}
