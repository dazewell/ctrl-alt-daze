namespace CtrlAltDaze.Core.Model;

/// <summary>The actions of <c>power.control</c> (D-168) and their words; its "After" is <see cref="LaterTime"/>.</summary>
public static class PowerAfter
{
    public const string ActionParam = "action";

    public const string Sleep = "sleep", Hibernate = "hibernate", ShutDown = "shutDown", Restart = "restart", SignOut = "signOut", Lock = "lock";

    /// <summary>The actions, in the menu's order.</summary>
    public static readonly IReadOnlyList<string> Actions = [Sleep, Hibernate, ShutDown, Restart, SignOut, Lock];

    /// <summary>Shut down, restart and sign out close the apps: "now" still waits a few seconds so it can be cancelled.</summary>
    public static bool ClosesApps(string action) => action is ShutDown or Restart or SignOut;

    /// <summary>The action as a noun, for "Cancel sleep at 01:30".</summary>
    public static string Noun(string action) => action switch
    {
        Hibernate => "hibernate",
        ShutDown => "shut down",
        Restart => "restart",
        SignOut => "sign out",
        Lock => "lock",
        _ => "sleep",
    };

    /// <summary>What each action says in a sentence: "The PC goes to sleep at 01:30".</summary>
    public static string Phrase(string action) => action switch
    {
        Hibernate => "hibernates",
        ShutDown => "shuts down",
        Restart => "restarts",
        SignOut => "signs you out",
        Lock => "locks",
        _ => "goes to sleep",
    };
}
