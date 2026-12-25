using System.ComponentModel;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"If it fails" (D-194): how often a step tries, how long a try takes, and what happens then.</summary>
internal sealed partial class IfItFailsPage : UserControl, IPanelPage
{
    private readonly CheckBox _forAll = new();

    public IfItFailsPage(InspectorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _forAll.Content = new TextBlock { Text = viewModel.UseForAllText, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(_forAll, viewModel.UseForAllText);
        AutomationProperties.SetHelpText(_forAll, viewModel.UseForAllApplies);
        ToolTipService.SetToolTip(_forAll, viewModel.UseForAllApplies);
        _forAll.Checked += (_, _) => ViewModel.AlsoForAll = true;
        _forAll.Unchecked += (_, _) => ViewModel.AlsoForAll = false;
        ViewModel.PropertyChanged += OnViewModelChanged;
        DrawTries();
    }

    public void Release()
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        Bindings.StopTracking();
    }

    public InspectorViewModel ViewModel { get; }

    public UIElement? Extra => ViewModel.IsStep ? _forAll : null;

    public void Commit()
    {
        if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is TextBox { Tag: SettingBoxViewModel setting } box)
            setting.Text = box.Text;
    }

    public void Stack(bool narrow)
    {
        for (var i = 0; i < TryBoxes.Children.Count; i++)
        {
            Grid.SetColumn((FrameworkElement)TryBoxes.Children[i], narrow ? 0 : i);
            Grid.SetRow((FrameworkElement)TryBoxes.Children[i], narrow ? i : 0);
            TryBoxes.ColumnDefinitions[i].Width = new GridLength(narrow && i > 0 ? 0 : 1, GridUnitType.Star);
        }
        TryBoxes.ColumnSpacing = narrow ? 0 : 16;
        TryBoxes.RowSpacing = narrow ? 8 : 0;
        // Not MaxWidth: a stretched element that can't fill its place stands in the middle of it.
        TimeoutHost.Width = narrow ? double.NaN : 340;
        TimeoutHost.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InspectorViewModel.Tries) or nameof(InspectorViewModel.TriesEnd))
            DrawTries();
    }

    private void DrawTries()
    {
        Strip.Children.Clear();
        Strip.ColumnDefinitions.Clear();
        if (ViewModel.Tries is not { } tries)
            return;
        foreach (var block in tries.Blocks)
        {
            Add(new GridLength(block.Length.TotalSeconds, GridUnitType.Star), block.IsTry ? 6 : 2,
                new Border { Style = (Style)Resources[block.IsTry ? "TryBar" : "PauseBar"], VerticalAlignment = VerticalAlignment.Center });
        }
        if (tries.More)
            Add(GridLength.Auto, 0, new TextBlock { Text = "…", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        StripEnd.Text = $"{Core.Model.Duration.Format(tries.Total)} · {ViewModel.TriesEnd}";

        void Add(GridLength width, double least, FrameworkElement piece)
        {
            Strip.ColumnDefinitions.Add(new ColumnDefinition { Width = width, MinWidth = least });
            Grid.SetColumn(piece, Strip.ColumnDefinitions.Count - 1);
            AutomationProperties.SetAccessibilityView(piece, AccessibilityView.Raw);
            Strip.Children.Add(piece);
        }
    }

    /// <summary>Enter takes what is typed; it never closes the window.</summary>
    private void OnBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Commit();
        e.Handled = true;
    }

    private void OnFallbackMenuOpening(object? sender, object e) =>
        InspectorPane.FillRunMenu(FallbackMenu, step => ViewModel.AddFallback(step), ViewModel.FallbackTargets, target => ViewModel.LinkFallback(target));
}
