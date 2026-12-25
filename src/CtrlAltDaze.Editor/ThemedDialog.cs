using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor;

/// <summary>
/// Every dialog of the app shows through here. One that is left at the default theme takes some colours from the theme the app started in, so after
/// Windows went from dark to light its titles were white on white (X-027). It is given the window's theme instead, also while it is open.
/// </summary>
internal static class ThemedDialog
{
    public static async Task<ContentDialogResult> ShowThemedAsync(this ContentDialog dialog)
    {
        if (dialog.XamlRoot?.Content is not FrameworkElement page)
            return await dialog.ShowAsync();
        void Follow(FrameworkElement sender, object? args) => dialog.RequestedTheme = page.ActualTheme;
        Follow(page, null);
        page.ActualThemeChanged += Follow;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            page.ActualThemeChanged -= Follow;
        }
    }
}
