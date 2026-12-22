using CtrlAltDaze.Providers.Basic;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Tests;

/// <summary>T31.4 (D-181): saved values and flags, kept after a restart only when their step says so. A "restart" is new stores over the same file.</summary>
public sealed class SavedValueTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cad-kept-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];
    private string File_ => Path.Combine(_folder, "deeper", KeptFile.FileName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private KeptFile Kept() => new(File_, (line, _) => _log.Add(line));

    private static async Task<StepContext> Save(SavedValueStore store, string name, string value, bool remember = false, bool isPrivate = false)
    {
        var context = Steps.Context("value.save", ("name", name), ("value", value), ("remember", remember ? "true" : "false")) with { ReadsPrivate = _ => isPrivate };
        await new SaveValueProvider(store).ExecuteAsync(context, Token);
        return context;
    }

    private static async Task<StepContext> Load(SavedValueStore store, string name, params (string, string)[] with)
    {
        var context = Steps.Context("value.saved", [("name", name), .. with]);
        await new SavedValueProvider(store).ExecuteAsync(context, Token);
        return context;
    }

    private static async Task<string> Text(SavedValueStore store, string name) => (await Load(store, name)).Values["value"].Text;

    [Fact]
    public async Task AChosenValueIsThereAfterARestartOnlyWhenAsked()
    {
        var store = new SavedValueStore(Kept());
        await Save(store, "Timer", "30m", remember: true);
        await Save(store, "scratch", "x");
        Assert.Equal(("30m", "x"), (await Text(store, "timer"), await Text(store, "scratch")));

        var after = new SavedValueStore(Kept());
        Assert.Equal(("30m", ""), (await Text(after, "TIMER"), await Text(after, "scratch")));
        Assert.DoesNotContain("scratch", File.ReadAllText(File_), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStepThatSetsItLastDecides()
    {
        var store = new SavedValueStore(Kept());
        await Save(store, "a", "1", remember: true);
        var context = await Save(store, "a", "2");
        Assert.Equal("1", context.Values["previous"].Text);

        Assert.Equal("2", await Text(store, "a"));
        Assert.Equal("", await Text(new SavedValueStore(Kept()), "a")); // not the old one either
    }

    [Fact]
    public async Task EmptyForgetsItAndNothingSavedGivesTheDefault()
    {
        var store = new SavedValueStore(Kept());
        await Save(store, "a", "1", remember: true);
        Assert.Equal("Forgot \"a\"", (await Save(store, "a", "  ", remember: true)).Summary);

        var got = await Load(store, "a", ("default", "10m"));
        Assert.Equal(("10m", "Nothing is saved as \"a\""), (got.Values["value"].Text, got.Summary));
        Assert.Equal("", await Text(new SavedValueStore(Kept()), "a"));
    }

    [Fact]
    public async Task APrivateValueStaysPrivateAndNeverReachesTheDisk()
    {
        var store = new SavedValueStore(Kept());
        var failure = await Assert.ThrowsAsync<StepFailedException>(() => Save(store, "key", "s3cret", remember: true, isPrivate: true));
        Assert.DoesNotContain("s3cret", failure.Message, StringComparison.Ordinal);
        Assert.Equal("", await Text(store, "key"));

        await Save(store, "key", "s3cret", isPrivate: true);
        Assert.Contains("value", (await Load(store, "key")).PrivateValues);
        Assert.Contains("previous", (await Save(store, "key", "plain")).PrivateValues);
        Assert.Empty((await Load(store, "key")).PrivateValues);
        Assert.False(File.Exists(File_));
    }

    [Theory]
    [InlineData("value.save")]
    [InlineData("flag.set")]
    public async Task APrivateNameNeverReachesTheDiskEither(string step)
    {
        IStepProvider provider = step == "flag.set" ? new FlagSetProvider(new FlagStore(Kept())) : new SaveValueProvider(new SavedValueStore(Kept()));
        StepContext Named(string remember) => Steps.Context(step, ("name", "s3cret"), ("value", "true"), ("remember", remember)) with { ReadsPrivate = p => p == "name" };

        var failure = await Assert.ThrowsAsync<StepFailedException>(() => provider.ExecuteAsync(Named("true"), Token));
        Assert.DoesNotContain("s3cret", failure.Message, StringComparison.Ordinal);
        await provider.ExecuteAsync(Named("false"), Token);
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public async Task FlagsAreKeptOnlyWhenTheirStepSaysSo()
    {
        var flags = new FlagStore(Kept());
        await new FlagSetProvider(flags).RunAsync(("name", "away"), ("remember", "true"));
        await new FlagSetProvider(flags).RunAsync(("name", "game"));

        var after = new FlagStore(Kept());
        Assert.Equal((true, false), (after.Get("AWAY"), after.Get("game")));

        after.Set("away", false); // an Ask's answer or `cad flag` don't say: it stays a kept one
        after.Set("game", true);
        var again = new FlagStore(Kept());
        Assert.Equal((false, false), (again.Get("away"), again.Get("game")));
        after.Set("away", true);
        Assert.True(new FlagStore(Kept()).Get("away"));

        await new FlagSetProvider(after).RunAsync(("name", "away"));
        Assert.Equal((true, false), (after.Get("away"), new FlagStore(Kept()).Get("away")));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1]")]
    [InlineData("""{ "values": { "a": 5 } }""")]
    public async Task ABrokenFileIsSetAsideAndStartsEmpty(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        await File.WriteAllTextAsync(File_, text, Token);

        var store = new SavedValueStore(Kept());
        Assert.Equal("", await Text(store, "a"));
        Assert.Equal(text, await File.ReadAllTextAsync(File_ + ".bad", Token));
        Assert.Single(_log);
        await Save(store, "a", "1", remember: true);
        Assert.Equal("1", await Text(new SavedValueStore(Kept()), "a"));
    }

    [Fact]
    public async Task WhenItCantBeWrittenTheStepSaysSoAndTheValueIsStillThereNow()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(Path.Combine(_folder, "deeper"), "a file where the folder should be", Token);
        var store = new SavedValueStore(Kept());

        var failure = await Assert.ThrowsAsync<StepFailedException>(() => Save(store, "a", "s3cret", remember: true));

        Assert.StartsWith("\"a\" is saved, but not for after a restart", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret", failure.Message + string.Join(' ', _log), StringComparison.Ordinal);
        Assert.Equal("s3cret", await Text(store, "a"));
    }

    [Fact]
    public void AFileThatCantBeReadIsNeverWrittenOver()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, """{ "values": { "a": "1" } }""");
        var kept = Kept();
        using (File.Open(File_, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(kept.Read("values", "a"));
            Assert.NotNull(kept.Write("values", "a", "2"));
        }
        Assert.Equal("1", kept.Read("values", "a")); // readable again
    }

    [Fact]
    public void TheFileIsBoundedAndForgettingMakesRoom()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ \"values\": {" + string.Join(',', Enumerable.Range(1, KeptFile.MaxEntries).Select(i => $"\"n{i}\": \"x\"")) + "} }");
        var kept = Kept();
        Assert.Contains("500", kept.Write("values", "new", "1"), StringComparison.Ordinal);
        Assert.Null(kept.Write("values", "n1", "changed"));
        Assert.Null(kept.Write("values", "n2", null));
        Assert.Null(kept.Write("flags", "new", "on"));
    }
}
