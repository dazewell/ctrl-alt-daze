using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Recipes;
using CtrlAltDaze.Runtime;
using CtrlAltDaze.Runtime.Menus;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>T31.4, D-182: every recipe loads and validates against the live catalog, joins a config without clashes, and asks for its devices.</summary>
public sealed class RecipeTests
{
    private static readonly Library Devices = ConfigYaml.Load("""
        library:
          audio:
            speakers: { match: Speakers }
            tv-sound: { match: TV }
          bluetooth:
            buds: { address: "00:11:22:33:44:55", name: Buds }
            over-ear: { address: "00:11:22:33:44:66", name: Over ear }
          android:
            tv: { address: "192.168.1.20:5555", serial: ABC }
        """).Config!.Library;

    public static TheoryData<string> Ids() => [.. RecipeBook.All.Select(r => r.Id)];

    private static Recipe Get(string id) => RecipeBook.All.Single(r => r.Id == id);

    private static Dictionary<string, string> FirstOfEach(Recipe recipe)
    {
        var picker = new RecipePickerViewModel(Devices) { Selected = recipe };
        Assert.Equal(recipe.Needs.Count, picker.Picks.Count); // the stand-ins have one of every kind a recipe needs
        return new(picker.Picks);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void ARecipeIsAFlowWithNothingToFix(string id)
    {
        var recipe = Get(id);

        var config = recipe.AddTo(new Configuration { Library = Devices }, FirstOfEach(recipe), out var main);

        Assert.Empty(ConfigYaml.Load("version: 1\nflows:\n" + recipe.Flows).Problems);
        Assert.Equal([], ConfigValidator.Validate(config).Select(p => p.ToString()));
        Assert.Equal(id, main);
        var saved = ConfigYaml.Save(config);
        Assert.DoesNotContain("need-", saved, StringComparison.Ordinal);
        Assert.Equal(config, ConfigYaml.Load(saved).Config); // what it adds survives the file
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void AddedTwiceItIsTwoSetsOfFlowsThatDontShareAnything(string id)
    {
        var recipe = Get(id);
        var picks = FirstOfEach(recipe);

        var once = recipe.AddTo(new Configuration { Library = Devices }, picks, out _);
        var twice = recipe.AddTo(once, picks, out var second);

        Assert.Equal([], ConfigValidator.Validate(twice).Select(p => p.ToString()));
        Assert.Equal(id + "-2", second);
        Assert.Equal(twice.Flows.Count, twice.Flows.Select(f => f.Id).Distinct().Count());
        Assert.Equal(twice.Flows.Count, twice.Flows.Select(f => f.Name).Distinct().Count());
        var first = once.Flows.Select(f => f.Id).ToHashSet();
        Assert.All(twice.Flows.Skip(once.Flows.Count), f => Assert.DoesNotContain(first, i => FlowRefs.Callers(twice, i).Contains(f)));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void WithoutItsDevicesItSaysWhatToChoose(string id)
    {
        var recipe = Get(id);

        var config = recipe.AddTo(new Configuration(), new Dictionary<string, string>(), out _);

        Assert.DoesNotContain("need-", ConfigYaml.Save(config), StringComparison.Ordinal);
        Assert.Equal(recipe.Needs.Count > 0, ConfigValidator.Validate(config).Any(p => p.Severity == Severity.Error));
    }

    [Fact]
    public void ADeviceLeftForLaterInAListIsSaidToBeMissing()
    {
        var config = Get("first-headphones").AddTo(new Configuration { Library = Devices }, new Dictionary<string, string> { ["first"] = "buds" }, out _);

        var problem = Assert.Single(ConfigValidator.Validate(config));
        Assert.Equal(Severity.Error, problem.Severity);
        Assert.Contains("Then try", problem.Message, StringComparison.Ordinal);
    }

    /// <summary>What starts by itself only shows a message, and nothing takes a shortcut from the person's own flows.</summary>
    [Fact]
    public void NothingThatStartsByItselfChangesThePc()
    {
        foreach (var flow in RecipeBook.All.SelectMany(r => r.Load().Flows))
        {
            Assert.Empty(flow.Hotkeys);
            if (flow.Triggers.Count > 0)
                Assert.All(flow.Nodes.OfType<StepNode>(), s => Assert.True(s.Step == "notify" || Core.Catalog.ProviderCatalog.Checks.Contains(s.Step), $"{flow.Id}: {s.Step}"));
            if (flow.Nodes.OfType<StepNode>().Any(s => s.Step == Core.Catalog.ProviderCatalog.PowerControlId))
                Assert.Equal(Core.Catalog.ProviderCatalog.PromptAskId, ((StepNode)flow.Nodes[0]).Step);
        }
    }

    /// <summary>"Cancel" that only travels in a value looks unconnected in the editor, so it gets a line of its own (D-182).</summary>
    [Fact]
    public void AnAnswerThatCancelsHasALineOfItsOwn()
    {
        var cancels = 0;
        foreach (var flow in RecipeBook.All.SelectMany(r => r.Load().Flows))
        {
            foreach (var ask in flow.Nodes.OfType<StepNode>().Where(n => n.Step == Core.Catalog.ProviderCatalog.PromptAskId))
            {
                foreach (var answer in StepAnswers.Written(ask).Where(a => LaterTime.TryRead(a.Value, out var delay, out _) && delay is null))
                {
                    cancels++;
                    Assert.True(StepAnswers.HasOwnLink(flow, ask.Id, answer.Value), $"{flow.Id}: {answer.Text}");
                }
            }
        }
        Assert.True(cancels > 0);
    }

    [Theory]
    [InlineData("1 hour", "1h", null)]
    [InlineData("Cancel the timer", "cancel", "The sleep timer is off")]
    public async Task TheSleepTimerSetsOrCancelsOnceForEachAnswer(string answer, string after, string? said)
    {
        using var time = new ManualTime();
        var (timers, messages) = (new List<string?>(), new List<string?>());
        var runner = new FlowRunner([new PromptProvider(new Picks(answer)),
            new Records(Core.Catalog.ProviderCatalog.PowerControlId, c => timers.Add(((ScalarParam)c.Node.With[LaterTime.Param]).Text)),
            new Records("notify", c => messages.Add(((ScalarParam)c.Node.With["text"]).Text))], time);

        var result = await runner.RunAsync(Get("sleep-timer").Load().Flows[0], Library.Empty, [], TestContext.Current.CancellationToken, "Tray");

        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Equal([after], timers);
        Assert.Equal(said is null ? [] : [said], messages);
    }

    private sealed class Picks(string text) : IMenuPresenter
    {
        public Task<MenuOutcome> ShowAsync(MenuRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new MenuOutcome(request.Items.Single(i => i.Name == text).FlowId, MenuCloseReason.Picked));
    }

    private sealed class Records(string id, Action<StepContext> run) : IStepProvider
    {
        public string Id => id;

        public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
        {
            run(context);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void TheBookHasTwentyOrMoreAndUniqueWords()
    {
        Assert.True(RecipeBook.All.Count >= 20);
        Assert.Equal(RecipeBook.All.Count, RecipeBook.All.Select(r => r.Id).Distinct().Count());
        Assert.Equal(RecipeBook.All.Count, RecipeBook.All.Select(r => r.Title).Distinct().Count());
        Assert.All(RecipeBook.All, r => Assert.Equal(r.Id, r.Load().Flows[0].Id));
    }

    [Fact]
    public void SearchFindsByAnyWordAndKeepsAChoiceThatStillShows()
    {
        var picker = new RecipePickerViewModel(Devices) { Selected = Get("sleep-timer") };

        picker.Query = "timer";
        Assert.Equal("sleep-timer", picker.Selected!.Id);
        picker.Query = "close program";
        Assert.Equal("close-programs", picker.Selected!.Id);
        picker.Query = "zzz";
        Assert.False(picker.CanAdd);
        Assert.Empty(picker.Recipes);
        picker.Query = "";
        Assert.True(picker.CanAdd);
    }

    [Fact]
    public void TwoDevicesOfOneKindStartAsTwoDifferentOnesAndCanBeLeftForLater()
    {
        var picker = new RecipePickerViewModel(Devices) { Selected = Get("first-headphones") };

        Assert.Equal(["buds", "over-ear"], picker.Needs.Select(n => n.Key));
        Assert.Equal(["Buds", "Over ear", RecipeNeedViewModel.Later], picker.Needs[0].Options);
        picker.Needs[1].Index = 2;
        Assert.Equal(["first"], picker.Picks.Keys);
        Assert.Equal([RecipeNeedViewModel.Later], new RecipePickerViewModel(Library.Empty) { Selected = Get("headphones") }.Needs[0].Options);
    }

    /// <summary>Found live: opening the new flow ended the Undo. With the real shell, back on the list it is still there, until an edit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndoIsStillThereAfterTheNewFlowOpenedButNotAfterAnEdit(bool edit)
    {
        var folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var time = new ManualTime();
            var path = Path.Combine(folder, "config.yaml");
            File.WriteAllText(path, "version: 1\nflows:\n  a:\n    name: A\n    nodes:\n      - { id: n, step: notify, with: { text: x } }\n");
            using var session = new ConfigSession(new ConfigStore(path, Path.Combine(folder, "backups"), time), time, a => a());
            session.Load();
            using var shell = new ShellViewModel(session, new FakeEngine(), a => a(), folder);

            shell.Flows.AddRecipe(Get("close-programs"), new Dictionary<string, string>());

            Assert.Equal("close-programs", shell.Editor!.FlowId);
            if (edit)
                session.UpdateDraft("close-programs", f => f with { Name = "Mine" });
            shell.CloseFlow();
            Assert.Equal(!edit, shell.Flows.CanUndo);
            if (edit)
                return;
            shell.Flows.UndoCommand.Execute(null);
            Assert.Equal(["a"], session.Current.Flows.Select(f => f.Id));

            shell.Flows.AddRecipe(Get("close-programs"), new Dictionary<string, string>());
            shell.OpenFlow("a"); // any other flow still ends it
            Assert.False(shell.Flows.CanUndo);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AddingOneFromTheListIsOneUndoStepAndOpensIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var time = new ManualTime();
            var path = Path.Combine(folder, "config.yaml");
            File.WriteAllText(path, "version: 1\nflows:\n  a:\n    name: A\n    nodes:\n      - { id: n, step: notify, with: { text: x } }\n");
            using var session = new ConfigSession(new ConfigStore(path, Path.Combine(folder, "backups"), time), time, a => a());
            session.Load();
            using var page = new FlowsPageViewModel(session, new FakeEngine(), a => a());
            string? opened = null;
            page.FlowCreated += id => opened = id;

            page.AddRecipe(Get("close-programs"), new Dictionary<string, string>());

            Assert.Equal("close-programs", opened);
            Assert.Equal(["a", "close-programs", "close-one-program"], session.Current.Flows.Select(f => f.Id));
            page.UndoCommand.Execute(null);
            Assert.Equal(["a"], session.Current.Flows.Select(f => f.Id));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
