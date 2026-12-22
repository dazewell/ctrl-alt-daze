using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Editor.ViewModels.Recipes;

/// <summary>A device a recipe asks for before it makes the flow. In the YAML it is the key <c>need-&lt;Key&gt;</c>.</summary>
public sealed record RecipeNeed(string Key, LibraryKind Kind, string Label)
{
    public string Placeholder => "need-" + Key;
}

/// <summary>A ready flow to start from (T31.4, D-182): flows as config.yaml holds them, the first one being what the person asked for.</summary>
/// <param name="Id">Stable, for tests.</param>
/// <param name="Title">What it does, as the list says it.</param>
/// <param name="Help">One or two plain sentences: what happens, and what to change.</param>
/// <param name="Flows">The <c>flows:</c> section's content.</param>
public sealed record Recipe(string Id, string Title, string Help, string Flows)
{
    public IReadOnlyList<RecipeNeed> Needs { get; init; } = [];

    /// <summary>Extra words the search matches.</summary>
    public string Keywords { get; init; } = "";

    /// <summary>Narrator reads the title and the help, not the record.</summary>
    public override string ToString() => $"{Title}. {Help}";

    /// <summary>
    /// <paramref name="config"/> with the recipe's flows at the end: ids and names made unique, the devices put in. A device not chosen leaves
    /// its setting empty, so the editor says what to choose. <paramref name="id"/>: the flow to open.
    /// </summary>
    /// <param name="picks">Need key → Library key.</param>
    public Configuration AddTo(Configuration config, IReadOnlyDictionary<string, string> picks, out string id)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(picks);
        var made = Load() with { Library = config.Library };
        var ids = config.Flows.Select(f => f.Id).Concat(made.Flows.Select(f => f.Id)).ToHashSet(StringComparer.Ordinal);
        var names = config.Flows.Select(f => f.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var taken = config.Flows.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var flow in made.Flows.ToList())
        {
            var next = flow.Id;
            if (taken.Contains(flow.Id))
            {
                next = FlowIds.Unique(flow.Id, ids);
                ids.Add(next);
                made = FlowRefs.Rename(made, flow.Id, next);
            }
            var name = flow.Name;
            for (var n = 2; !names.Add(name); n++)
                name = $"{flow.Name} {n}";
            made = made with { Flows = [.. made.Flows.Select(f => f.Id == flow.Id ? f with { Id = next, Name = name } : f)] };
        }
        id = made.Flows[0].Id;
        var chosen = Needs.ToDictionary(n => n.Placeholder, n => picks.GetValueOrDefault(n.Key), StringComparer.Ordinal);
        return config with { Flows = [.. config.Flows, .. made.Flows.Select(f => Fill(f, chosen, Needs.ToDictionary(n => n.Placeholder, n => n.Label, StringComparer.Ordinal)))] };
    }

    /// <summary>The recipe as written. A test loads every one, so a problem here is a bug, not something to show.</summary>
    internal Configuration Load() => ConfigYaml.Load("version: 1\nflows:\n" + Flows).Config ?? throw new InvalidOperationException($"Recipe {Id} doesn't load.");

    private static Flow Fill(Flow flow, Dictionary<string, string?> chosen, Dictionary<string, string> labels)
    {
        ParamValue? Filled(ParamValue value) => value switch
        {
            ScalarParam { Text: var text } when chosen.TryGetValue(text, out var key) => key is null ? null : new ScalarParam(key),
            // An entry of a list keeps its place under the need's words ("Then try"), which no device is called: the flow says it is missing.
            ListParam list => new ListParam([.. list.Items.Select(i => Filled(i) ?? new ScalarParam(labels[((ScalarParam)i).Text]))]),
            MapParam map => new MapParam(new(map.Entries.Select(e => (e.Key, Value: Filled(e.Value))).Where(e => e.Value is not null).Select(e => KeyValuePair.Create(e.Key, e.Value!)))),
            _ => value,
        };
        flow = FlowChecks.Map(flow, step => step with
        {
            With = new(step.With.Select(e => (e.Key, Value: Filled(e.Value))).Where(e => e.Value is not null).Select(e => KeyValuePair.Create(e.Key, e.Value!))),
        });
        return flow with
        {
            Inputs = new(flow.Inputs.Select(i => chosen.TryGetValue(i.Value.Default, out var key) ? KeyValuePair.Create(i.Key, i.Value with { Default = key ?? "" }) : i)),
        };
    }
}
