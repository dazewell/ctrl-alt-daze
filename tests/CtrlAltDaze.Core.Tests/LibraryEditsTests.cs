using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

public class LibraryEditsTests
{
    private static readonly Configuration Config = ConfigYaml.Load("""
        library:
          bluetooth: { buds: { address: "B8:20:8E:ED:48:FC" } }
          audio: { buds: { match: Technics } }
        flows:
          a:
            nodes:
              - { id: bt, step: bluetooth.connect, with: { device: buds } }
              - { id: out, step: audio.setDefault, with: { device: buds }, after: [bt] }
          b:
            nodes:
              - { id: off, step: bluetooth.disconnect, with: { device: buds } }
        """).Config!;

    [Fact]
    public void RenameRewritesTheStepsOfThatKindOnly()
    {
        var (config, refusal) = LibraryEdits.Rename(Config, LibraryKind.Bluetooth, "buds", " technics ");

        Assert.Equal(RenameRefusal.None, refusal);
        Assert.Equal("technics", Assert.Single(config.Library.Bluetooth).Key);
        Assert.Equal("buds", Assert.Single(config.Library.Audio).Key);
        Assert.Equal("technics", Param(config, "a", "bt"));
        Assert.Equal("buds", Param(config, "a", "out")); // an audio device of the same name stays
        Assert.Equal("technics", Param(config, "b", "off"));
        Assert.Equal(Config.Flows[0].Nodes[1], config.Flows[0].Nodes[1]);
    }

    [Theory]
    [InlineData("buds", "  ", RenameRefusal.Empty)]
    [InlineData("nope", "x", RenameRefusal.Missing)]
    [InlineData("buds", "buds", RenameRefusal.None)]
    public void RenameRefusesWithoutChanging(string key, string newKey, RenameRefusal expected)
    {
        var (config, refusal) = LibraryEdits.Rename(Config, LibraryKind.Bluetooth, key, newKey);

        Assert.Equal(expected, refusal);
        Assert.Same(Config, config);
    }

    [Fact]
    public void RenameToATakenKeyIsRefused()
    {
        var config = Config with { Library = Config.Library with { Bluetooth = [.. Config.Library.Bluetooth, new BluetoothDevice("sony", "80:99:E7:2A:AB:A1")] } };

        Assert.Equal(RenameRefusal.Taken, LibraryEdits.Rename(config, LibraryKind.Bluetooth, "buds", "sony").Refusal);
    }

    [Theory]
    [InlineData("buds", "nope")]
    [InlineData("nope", "buds")]
    [InlineData("buds", "buds")]
    public void ReplaceWithoutBothItemsChangesNothing(string key, string withKey) =>
        Assert.Same(Config, LibraryEdits.Replace(Config, LibraryKind.Bluetooth, key, withKey));

    [Fact]
    public void ReplacingAnAndroidDeviceBringsTheSequencesTheOtherOneLacks()
    {
        var config = new Configuration
        {
            Library = new Library
            {
                Android =
                [
                    new AndroidDevice("old", "192.168.1.50", new([new("pc", ["home"]), new("tv", ["back"])])),
                    new AndroidDevice("new", "192.168.1.60", new([new("tv", ["dpad_up"])])),
                ],
            },
        };

        var sequences = LibraryEdits.Replace(config, LibraryKind.Android, "old", "new").Library.Android[1].Sequences;

        Assert.Equal(["tv", "pc"], sequences.Keys);
        Assert.Equal(["dpad_up"], sequences["tv"]); // its own stays
    }

    [Theory]
    [InlineData("", "b")]
    [InlineData(", { id: other, step: notify.show, with: { message: x }, after: [ { id: p, answer: b } ] }", "a")]
    public void APicksLinkMovesToTheReplacementUnlessThatHasItsOwn(string more, string expected)
    {
        var load = ConfigYaml.Load($$"""
            version: 1
            library:
              audio: { a: { match: A }, b: { match: B } }
            flows:
              f:
                nodes: [ { id: p, step: prompt.pick, with: { kind: audio } }, { id: n, step: notify.show, with: { message: x }, after: [ { id: p, answer: a } ] }{{more}} ]
            """);
        Assert.Empty(load.Problems);

        var flow = LibraryEdits.Replace(load.Config!, LibraryKind.Audio, "a", "b").Flows[0];

        Assert.Equal([expected], Assert.Single(flow.FindNode("n")!.After).Answers);
    }

    [Fact]
    public void AReplacedScreenChangesEveryLayoutThatHasItExceptOneThatHasBoth()
    {
        var config = new Configuration
        {
            Library = new Library
            {
                Displays = [new("one", ["OLD"], "x"), new("two", ["tv", "old"], "x"), new("both", ["old", "new"], "x"), new("other", ["tv"], "x")],
            },
        };

        var layouts = LibraryEdits.ReplaceScreen(config, "old", "new").Library.Displays;

        Assert.Equal(["new", "tv,new", "old,new", "tv"], layouts.Select(d => string.Join(',', d.Monitors)));
    }

    private static string Param(Configuration config, string flow, string node) =>
        Assert.IsType<ScalarParam>(((StepNode)config.Flows.First(f => f.Id == flow).FindNode(node)!).With["device"]).Text;
}
