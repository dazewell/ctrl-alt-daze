using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"Answers" of a step that asks (D-194, D-197): the table, and what the question will look like.</summary>
internal sealed partial class AnswersPage : UserControl, IPanelPage
{
    private readonly AnswerTable _table;

    public AnswersPage(InspectorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        var values = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        values.Opening += (_, _) =>
        {
            if (ViewModel.AnswersField is { } field)
                InspectorPane.FillValueMenu(values, field.ValueGroups, ViewModel.AddAnswersFrom);
        };
        var list = new DropDownButton { Content = new TextBlock { Text = "Use a list from an earlier step", TextWrapping = TextWrapping.Wrap }, Flyout = values };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(list, "Use a list from an earlier step");
        ToolTipService.SetToolTip(list, "Each line of the value is one answer");
        _table = new AnswerTable(viewModel.Answers, (menu, row) =>
            InspectorPane.FillRunMenu(menu, step => ViewModel.AddAnswerStep(row, step), ViewModel.AnswerTargets(row), target => ViewModel.LinkAnswer(row, target)), list);
        TableHost.Content = _table;
    }

    public InspectorViewModel ViewModel { get; }

    public UIElement? Extra => null;

    public void Commit()
    {
        if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is TextBox box)
            AnswerTable.Commit(box);
    }

    public void Stack(bool narrow)
    {
        // The table's columns share what there is.
    }

    public void Release()
    {
        _table.Release();
        Bindings.StopTracking();
    }
}
