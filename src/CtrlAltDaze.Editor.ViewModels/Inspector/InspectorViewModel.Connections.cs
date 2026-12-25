using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>A step or card that "Run something else instead" can link to.</summary>
public sealed record FallbackTarget(string Id, string Title);

// "Run something else instead" and the Connections list (UX §5.4): the user asked how to run a step when another fails and
// couldn't find the edge's context menu, so the inspector offers it on the selected step.
public sealed partial class InspectorViewModel
{
    /// <summary>The edges at the selected step (its card's, for a member), with their conditions.</summary>
    public ObservableCollection<ConnectionViewModel> Connections { get; } = [];

    [ObservableProperty]
    public partial bool HasConnections { get; private set; }

    /// <summary>Steps already in the flow that "Run something else instead" can pick.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FallbackTarget> FallbackTargets { get; private set; } = [];

    /// <summary>"Run something else instead" › a new step: it runs only if the selected one fails.</summary>
    public string? AddFallback(string step) =>
        NodeId is { } id && CanEdit ? _canvas.AddFallback(id, step) : null;

    /// <summary>"Run something else instead" › a step in the flow; a refusal (a loop) changes nothing.</summary>
    public ConnectRefusal LinkFallback(string to) =>
        NodeId is { } id && CanEdit ? _canvas.LinkFallback(id, to) : ConnectRefusal.Unknown;

    private void LoadConnections()
    {
        Connections.Clear();
        FallbackTargets = [];
        if (NodeId is not { } id || Flow is not { } flow || Mode is not (InspectorMode.Step or InspectorMode.Card))
        {
            HasConnections = false;
            return;
        }
        var self = FlowGraph.TopLevel(flow, id);
        ConnectionViewModel Connection(CanvasEdgeViewModel edge, string text) => new(edge.From, edge.To, text, edge.When, _canvas.AnswersOf(edge),
            _canvas.AnswerChoices(edge.From), StepAnswers.Branches(flow, edge.From), _canvas.EvenIfItFails(edge), OnConnectionChanged);
        string Title(string node) => _canvas.Find(node)?.Title ?? node;
        foreach (var edge in _canvas.Edges.Where(e => e.To == self))
            Connections.Add(Connection(edge, $"Runs after {Title(edge.From)}"));
        foreach (var edge in _canvas.Edges.Where(e => e.From == self))
            Connections.Add(Connection(edge, $"{Title(edge.To)} runs after this"));
        HasConnections = Connections.Count > 0;
        FallbackTargets = [.. _canvas.FallbackCandidates(id).Select(n => new FallbackTarget(n.Id, n.Title))];
    }

    private void OnConnectionChanged(ConnectionViewModel connection, LinkOption option)
    {
        if (_loading || !CanEdit || _canvas.Edges.FirstOrDefault(e => e.From == connection.From && e.To == connection.To) is not { } edge)
            return;
        if (option.When == EdgeWhen.Success)
            _canvas.SetAnswers(edge, option.Answers);
        else
            _canvas.SetWhen(edge, option.When);
    }
}
