using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Providers.Android;
using CtrlAltDaze.Providers.Basic;

namespace CtrlAltDaze.Providers.Tests;

/// <summary>D-177: what was there before a step changed it. Audio, screens, lock keys and services: beside their own fakes.</summary>
public class PreviousValueTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeAdb(string volume, string brightness = "") : IAdb
    {
        public List<string> Calls { get; } = [];

        public Task<AdbResult> RunAsync(string adb, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            var call = args[^1];
            Calls.Add(call);
            return Task.FromResult(new AdbResult(0, args[0] == "connect" ? "connected to tv" : call.EndsWith("--get", StringComparison.Ordinal) ? volume
                : call.StartsWith("settings get", StringComparison.Ordinal) ? brightness : "", ""));
        }
    }

    private static Runtime.Providers.StepContext OnTv(string step, bool wants, params (string, string)[] with) =>
        Steps.Context(step, [("device", "tv"), .. with]) with
        {
            Library = new Library { Android = [new AndroidDevice("tv", "10.0.0.2", [], null)] }, WantsValue = _ => wants,
        };

    [Fact]
    public async Task SetFlagSaysWhetherItWasOn()
    {
        var flags = new FlagStore();
        foreach (var expected in new[] { "no", "yes" })
        {
            var context = Steps.Context("flag.set", ("name", "tv"));
            await new FlagSetProvider(flags).ExecuteAsync(context, Token);
            Assert.Equal(expected, context.Values["previous"].Text);
        }
    }

    [Theory]
    [InlineData("volume is 6 in range [0..15]", "40")]
    [InlineData("volume in range [0..15]", null)]
    public async Task AndroidVolumeSaysHowLoudItWas(string answer, string? expected)
    {
        var context = OnTv("android.setVolume", true, ("percent", "10"));
        await new AndroidSetVolumeProvider(new AndroidRemote(new FakeAdb(answer), TimeProvider.System)).ExecuteAsync(context, Token);
        Assert.Equal(expected, context.Values.TryGetValue("previous", out var was) ? was.Text : null);
    }

    [Fact]
    public async Task AndroidBrightnessIsReadOnlyWhenALaterStepUsesIt()
    {
        var adb = new FakeAdb("", "51\n");
        var step = new AndroidSetBrightnessProvider(new AndroidRemote(adb, TimeProvider.System));
        var used = OnTv("android.setBrightness", true, ("percent", "80"));
        await step.ExecuteAsync(used, Token);
        Assert.Equal("20", used.Values["previous"].Text);

        adb.Calls.Clear();
        await step.ExecuteAsync(OnTv("android.setBrightness", false, ("percent", "80")), Token);
        Assert.DoesNotContain(adb.Calls, c => c.StartsWith("settings get", StringComparison.Ordinal));
    }
}
