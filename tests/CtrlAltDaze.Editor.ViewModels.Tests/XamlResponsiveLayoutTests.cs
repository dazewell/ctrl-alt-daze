namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>Guards for the narrow-window layout (F-005, F-014, F-023): the pieces the code-behind rearranges must stay named.</summary>
public sealed class XamlResponsiveLayoutTests
{
    private static string Src(string file)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "CtrlAltDaze.Editor")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!, "src", "CtrlAltDaze.Editor", file));
    }

    [Theory]
    [InlineData("PageGrid")]
    [InlineData("FlowCommandBar")]
    [InlineData("FlowSearchBox")]
    [InlineData("FlowSortBox")]
    [InlineData("FlowShowBox")]
    [InlineData("FlowOrderButton")]
    [InlineData("FlowSelectToggle")]
    [InlineData("PalettePane")]
    [InlineData("InspectorPaneControl")]
    public void ResponsiveElementsAreNamed(string name) =>
        Assert.Contains($"x:Name=\"{name}\"", Src("ShellWindow.xaml"));

    [Fact]
    public void CommandBarHasRowsForTheNarrowLayout()
    {
        var xaml = Src("ShellWindow.xaml");
        var start = xaml.IndexOf("x:Name=\"FlowCommandBar\"", StringComparison.Ordinal);
        var bar = xaml[start..xaml.IndexOf("</Grid.RowDefinitions>", start, StringComparison.Ordinal)];
        Assert.Equal(3, bar.Split("<RowDefinition").Length - 1);
    }

    [Fact]
    public void CardCaptionTrimsWithEllipsisInsteadOfClipping()
    {
        var xaml = Src("ShellWindow.xaml");
        Assert.Contains("Text=\"{x:Bind CaptionLead, Mode=OneWay}\" Style=\"{StaticResource SettingsCardDescription}\" TextWrapping=\"NoWrap\" TextTrimming=\"CharacterEllipsis\" MaxWidth=\"150\"", xaml);
    }

    [Fact]
    public void ShellPolishGuards()
    {
        var xaml = Src("ShellWindow.xaml");
        Assert.Contains("<TitleBar x:Name=\"AppTitleBar\" IsTabStop=\"False\"", xaml); // F-038
        Assert.Contains("AutomationProperties.Name=\"{x:Bind ToggleName, Mode=OneWay}\"", xaml); // F-041
        Assert.DoesNotContain("Title=\"config.yaml changed outside", xaml); // F-035: named in code
        Assert.Contains("Text=\"{x:Bind ViewModel.ManyHint, Mode=OneWay}\"", Src("Inspector/InspectorPane.xaml")); // F-032
    }

    /// <summary>In a narrow window the fixed columns of a row left the flow's name no room at all.</summary>
    [Fact]
    public void ANarrowFlowRowGivesItsMarksUpForTheName()
    {
        var xaml = Src("ShellWindow.xaml");
        Assert.Contains("SizeChanged=\"OnFlowRowSizeChanged\"", xaml);
        Assert.Contains("x:Name=\"RowSlots\"", xaml);
        Assert.Contains("x:Name=\"RowSwitch\"", xaml);
    }

    /// <summary>X-027: a dialog shown another way keeps colours of the theme the app started in.</summary>
    [Fact]
    public void EveryDialogFollowsTheTheme()
    {
        var at = AppContext.BaseDirectory;
        while (at is not null && !Directory.Exists(Path.Combine(at, "src", "CtrlAltDaze.Editor")))
            at = Path.GetDirectoryName(at);
        var separator = Path.DirectorySeparatorChar;
        var plain = Directory.EnumerateFiles(Path.Combine(at!, "src", "CtrlAltDaze.Editor"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{separator}obj{separator}", StringComparison.Ordinal) && !f.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
            .Where(f => Path.GetFileName(f) != "ThemedDialog.cs" && File.ReadAllText(f).Contains("ialog.ShowAsync()", StringComparison.Ordinal));
        Assert.Empty(plain);
    }

    /// <summary>The Undo button says Ctrl+Z, and after a window of the panel the focus is on the panel, not on the canvas.</summary>
    [Fact]
    public void TheWholeFlowPageTakesUndo() =>
        Assert.Contains("x:Name=\"FlowEditorPage\" Grid.Row=\"1\" Visibility=\"Collapsed\" KeyboardAcceleratorPlacementMode=\"Hidden\" KeyDown=\"OnFlowEditorKeyDown\"", Src("ShellWindow.xaml"));

    /// <summary>In a plain row the name and Save took all of it, and Run and the rest were out of the window.</summary>
    [Fact]
    public void TheFlowHeaderMakesRoomForItsCommands()
    {
        var xaml = Src("ShellWindow.xaml");
        var start = xaml.IndexOf("<local:FlowHeaderPanel", StringComparison.Ordinal);
        var header = xaml[start..xaml.IndexOf("</local:FlowHeaderPanel>", start, StringComparison.Ordinal)];
        Assert.Contains("x:Name=\"FlowBreadcrumb\"", header);
        Assert.Contains("x:Name=\"SaveButton\"", header);
        Assert.Contains("x:Name=\"RunButton\"", header);
    }

    [Fact]
    public void WindowHasAMinimumSizeAndDragGhostIsHidden()
    {
        Assert.Contains("PreferredMinimumWidth", Src("WindowPlacementInterop.cs"));
        Assert.Contains("IsContentVisible = false", Src("ShellWindow.xaml.cs"));
    }
}
