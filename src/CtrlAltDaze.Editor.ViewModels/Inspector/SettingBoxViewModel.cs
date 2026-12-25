using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// A text box of a window for a time or a number that a step sets or takes from its type's default (D-080): the value in effect,
/// Default or Reset under it, and why what was typed can't be used. That text stays until it is put right.
/// </summary>
public sealed partial class SettingBoxViewModel(string title, string help, Func<string, string?> write, Action reset) : ObservableObject
{
    private string _text = "", _shown = "";
    private bool _loading;

    /// <summary>Its window is open. A box that loses the focus as the window goes hands over its text too late: nothing is written then.</summary>
    internal bool IsActive { get; set; }

    public string Title { get; } = title;

    /// <summary>What the setting is, for a screen reader and the tooltip.</summary>
    public string Help { get; } = help;

    public string Text
    {
        get => _text;
        set
        {
            value = (value ?? "").Trim();
            if (_loading || !IsActive || value == _text)
                return;
            _text = value;
            Commit();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    public partial string Placeholder { get; private set; } = "";

    /// <summary>The step's own value, else its type's default.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInherited))]
    public partial bool IsSet { get; private set; }

    public bool IsInherited => !IsSet;

    /// <summary>"Use the default (1 s)".</summary>
    [ObservableProperty]
    public partial string ResetTip { get; private set; } = "";

    public string ResetName => "Reset " + Title;

    /// <summary>Tries a refused text again: another box changed what it depends on.</summary>
    internal void Retry()
    {
        if (HasError)
            Commit();
    }

    /// <summary>Forgets a refused text.</summary>
    internal void Clear()
    {
        Error = "";
        Put(_shown);
    }

    internal void Load(string text, bool isSet, string resetTip, string placeholder = "")
    {
        _shown = text;
        IsSet = isSet;
        ResetTip = resetTip;
        Placeholder = placeholder;
        if (!HasError)
            Put(text);
    }

    [RelayCommand]
    private void Reset()
    {
        Error = "";
        reset();
        Put(_shown);
    }

    private void Commit()
    {
        Error = "";
        Error = write(_text) ?? "";
        if (!HasError)
            Put(_shown); // "2 minutes" reads 2m
    }

    private void Put(string text)
    {
        _loading = true;
        _text = text;
        OnPropertyChanged(nameof(Text));
        _loading = false;
    }

    /// <summary>A time within what a step takes: "2 min", "90 s", "1h30m", a bare number as minutes (D-171).</summary>
    internal static bool ReadTime(string text, out TimeSpan time)
    {
        if (!Duration.TryReadLoose(text, out time) || time > TimeSpan.FromHours(24))
            return false;
        time = TimeSpan.FromMilliseconds(Math.Round(time.TotalMilliseconds)); // as it is stored: 0.0001 s is none
        return true;
    }

    internal static bool ReadCount(string text, out int count) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count);
}
