namespace CtrlAltDaze.Core.Tests;

/// <summary>D-183: the first start of a new major version keeps the config from before, byte for byte, once.</summary>
public sealed class SetupVersionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ctrlaltdaze-setupversion-" + Guid.NewGuid().ToString("N"));

    private string Roaming => Path.Combine(_root, "Roaming");

    private string Local => Path.Combine(_root, "Local");

    private string Config => Path.Combine(Roaming, "CtrlAltDaze", "config.yaml");

    private string Kept => Path.Combine(Roaming, "CtrlAltDaze", "backups", "before-v2.yaml");

    private string Marker => Path.Combine(Local, "CtrlAltDaze", "setup-version.txt");

    public SetupVersionTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void AVersion1ConfigIsKeptAsWrittenAndLeftInPlace()
    {
        const string v1 = "# mine\r\nversion: 1\r\nflows: {}   # comment, spacing and all\r\n";
        Put(Config, v1);
        var before = File.ReadAllBytes(Config);

        Assert.StartsWith("setup: first start of version 2", SetupVersion.KeepEarlier(Roaming, Local), StringComparison.Ordinal);

        Assert.Equal(before, File.ReadAllBytes(Config));
        Assert.Equal(before, File.ReadAllBytes(Kept));
        Assert.Equal("2", File.ReadAllText(Marker));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Kept)!)); // no temporary file left
    }

    [Fact]
    public void AConfigThatDoesNotLoadIsKeptToo()
    {
        Put(Config, "flows: [broken");
        SetupVersion.KeepEarlier(Roaming, Local);
        Assert.Equal("flows: [broken", File.ReadAllText(Kept));
    }

    [Fact]
    public void OnlyTheFirstStartKeepsACopy()
    {
        Put(Config, "v1");
        SetupVersion.KeepEarlier(Roaming, Local);
        File.WriteAllText(Config, "edited in v2");
        Assert.Null(SetupVersion.KeepEarlier(Roaming, Local));
        Assert.Equal("v1", File.ReadAllText(Kept));

        File.Delete(Kept); // the user deleted it: it doesn't come back with a version 2 config in it
        Assert.Null(SetupVersion.KeepEarlier(Roaming, Local));
        Assert.False(File.Exists(Kept));
    }

    [Fact]
    public void ANewSetupHasNothingToKeepNowOrLater()
    {
        Assert.Null(SetupVersion.KeepEarlier(Roaming, Local));
        Put(Config, "made in v2");
        Assert.Null(SetupVersion.KeepEarlier(Roaming, Local));
        Assert.False(File.Exists(Kept));
    }

    [Fact]
    public void AnEarlierCopyIsNeverWrittenOver()
    {
        Put(Kept, "the first");
        Put(Config, "a later one");
        Assert.Null(SetupVersion.KeepEarlier(Roaming, Local));
        Assert.Equal("the first", File.ReadAllText(Kept));
    }

    [Fact]
    public void ACopyThatFailsIsTriedAgainOnTheNextStart()
    {
        Put(Config, "v1");
        var backups = Path.GetDirectoryName(Kept)!;
        File.WriteAllText(backups, "a file where the folder goes");

        Assert.Contains("trying again on the next start", SetupVersion.KeepEarlier(Roaming, Local), StringComparison.Ordinal);
        Assert.False(File.Exists(Marker));
        Assert.Equal("v1", File.ReadAllText(Config));

        File.Delete(backups);
        SetupVersion.KeepEarlier(Roaming, Local);
        Assert.Equal("v1", File.ReadAllText(Kept));
    }

    [Theory]
    [InlineData("3", false)] // a newer version ran here
    [InlineData("junk", true)]
    public void TheMarkerDecides(string marker, bool kept)
    {
        Put(Config, "v1");
        Put(Marker, marker);
        SetupVersion.KeepEarlier(Roaming, Local);
        Assert.Equal(kept, File.Exists(Kept));
    }

    [Theory]
    [InlineData("before-v2.yaml", 2)]
    [InlineData("before-v.yaml", null)]
    [InlineData("before-v2.yaml.tmp", null)]
    [InlineData("config-20261222-010203.yaml", null)]
    public void KeptFilesAreKnownByName(string name, int? version) => Assert.Equal(version, SetupVersion.VersionOf(name));
}
