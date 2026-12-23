using System.Text.RegularExpressions;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>
/// A closed InfoBar draws nothing but stays Visible, so a StackPanel still adds its Spacing around it: five closed bars
/// left a 48-DIP gap above every page. Each InfoBar that opens and closes must collapse as well.
/// </summary>
public sealed class XamlInfoBarSpacingTests
{
    private static string EditorDir()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "CtrlAltDaze.Editor")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return Path.Combine(dir!, "src", "CtrlAltDaze.Editor");
    }

    private static string Shell(string file) => File.ReadAllText(Path.Combine(EditorDir(), file));

    [Fact]
    public void ABoundInfoBarCollapsesWhenItCloses()
    {
        var bound = 0;
        foreach (var file in Directory.EnumerateFiles(EditorDir(), "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                continue;
            foreach (Match bar in Regex.Matches(File.ReadAllText(file), @"<InfoBar\s[^>]*>"))
            {
                var open = Regex.Match(bar.Value, @"IsOpen=""(\{x:Bind [^""]+\})""");
                if (!open.Success)
                    continue;
                bound++;
                Assert.True(bar.Value.Contains($"Visibility=\"{open.Groups[1].Value}\""), $"{Path.GetFileName(file)}: {bar.Value}");
            }
        }
        Assert.True(bound > 0, "no bound InfoBar found");
    }

    [Theory]
    [InlineData("ConflictBar")]
    [InlineData("ReloadedBar")]
    public void ABarOpenedInCodeStartsCollapsedAndIsShownInCode(string name)
    {
        Assert.Matches($@"<InfoBar x:Name=""{name}"" Visibility=""Collapsed""", Shell("ShellWindow.xaml"));
        Assert.Contains($"{name}.Visibility = Show(", Shell("ShellWindow.xaml.cs"));
    }
}
