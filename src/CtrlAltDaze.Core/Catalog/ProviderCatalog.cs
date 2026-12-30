using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Catalog;

/// <summary>
/// Every step type the engine knows, compiled in (D-006). Glyphs from UX 5.3.
/// </summary>
public static class ProviderCatalog
{
    private const string Audio = "E767", Bluetooth = "E702", Display = "E7F4", Process = "E756", Script = "E943",
        Http = "E774", TelegramGlyph = "E724",Tv = "E8B2", Service = "E912", Wait = "E823", Message = "E8BD", Flag = "E7C1", File = "E8A5", RunFlow = "E768", MenuGlyph = "E700", AskGlyph = "E897", PickGlyph = "E8FD",
        Network = "E701", Power = "E83F", Pc = "E7F8", Clock = "E787", Drive = "EDA2", TextGlyph = "E8D2", StopGlyph = "E71A", Saved = "E74E";

    /// <summary>The fact id of <c>BluetoothConnectedProbe</c> (D-081).</summary>
    public const string BluetoothConnected = "bluetooth.connected";

    public const string TelegramSendId = "telegram.send";

    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);

    /// <summary>In the check steps' help, the way to "wait until" (D-186). For a check that is a step of its own; as an "Only if" condition (D-175) it neither fails nor waits.</summary>
    public const string WaitUntilHelp = "Fails when it isn't. To wait until it is, use a Wait step.";

    /// <summary>D-161: off applies the screens without Windows saving them, so a restart comes back to the saved ones.</summary>
    private static readonly ParamSpec Remember = new("remember", ParamKind.Boolean, "Keep after a restart")
    {
        Default = "true", OffCaption = "Until a restart",
        Help = "Off: Windows goes back to the screens it had before when the PC restarts or a screen is plugged in again. "
            + "Turn it off for a TV, so the PC always starts on your desk screen.",
    };

    /// <summary>D-181: flags and saved values are forgotten when the engine exits unless the step that sets them says so.</summary>
    private static readonly ParamSpec Keep = new("remember", ParamKind.Boolean, "Keep after a restart")
    {
        Default = "false", Help = "Off: forgotten when Ctrl Alt Daze or the PC restarts. The step that set it last decides.",
    };

    /// <summary>UX §5.4.</summary>
    private static readonly ValueList<ParamExample> PowerShellExamples =
    [
        new("Open a website", "Start-Process 'https://example.com'"),
        new("Start an app and wait", "Start-Process notepad -Wait"),
        new("Close an app", "Stop-Process -Name 'Spotify' -ErrorAction SilentlyContinue"),
        new("Lock the PC", "rundll32.exe user32.dll,LockWorkStation"),
        new("Put the PC to sleep", "rundll32.exe powrprof.dll,SetSuspendState 0,1,0"),
        new("Switch to the Balanced power plan", "powercfg /setactive SCHEME_BALANCED"),
        new("Turn on dark mode", "Set-ItemProperty 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize' AppsUseLightTheme 0"),
        new("Fail unless an app is running", "if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { exit 1 }"),
    ];

    /// <summary>What a program or script gives even when it fails (D-129).</summary>
    private static readonly ValueSpec ExitCode = new("exitCode", ValueKind.Number, "Exit code") { OnFailure = true, Help = "The number it ended with; 0 usually means it worked" };


    /// <summary>The checks that read a fact and say it in a sentence (D-081, D-118): each gives <c>result</c> (D-129).</summary>
    private static readonly HashSet<string> ResultSteps = new(StringComparer.Ordinal)
    {
        "audio.check", "bluetooth.check", "process.check", "service.check", "file.check", "file.space", "display.count",
        "android.check", "display.check", "flag.check",
        "network.wifi", "network.cable", "network.internet", "network.metered", "network.vpn", "network.reach",
        "power.source", "power.battery", "pc.idle", "pc.locked", "pc.lockKey", "time.check", "value.check",
    };

    private static readonly ValueSpec Result = new("result", ValueKind.Text, "Result")
    {
        OnFailure = true, Help = "What the check found, in a sentence (\"The battery is at 20%\")",
    };

    /// <summary>What a program or script printed: the last 1,000 characters, read only when a later step uses it.</summary>
    private static readonly ValueSpec Output = new("output", ValueKind.Text, "Output")
    {
        Sensitive = true, Help = "What it printed (the last 1,000 characters). Only read when a later step uses it",
    };

    public static ValueList<ProviderDescriptor> All { get; } = [.. Declared().Select(d => d with
    {
        Values =
        [
            .. d.Reports.Select(name => StepReports.Spec(d.FindParam(name)!)), // what it set (D-177)
            .. d.Values,
            .. ResultSteps.Contains(d.Id) ? [Result] : d.Answers ? AnswerValues : (ValueSpec[])[],
        ],
    })];

    /// <summary>What was there before the step changed it (D-177), written so the same setting of a later step puts it back.</summary>
    private static ValueSpec Previous(ValueKind kind, string title, string help) => new(StepReports.Previous, kind, title) { Help = help };

    /// <summary>What every step that asks gives (D-174), so changing where the answers come from keeps the steps after it working.</summary>
    private static ValueSpec[] AnswerValues =>
    [
        new(Prompts.AnswerValue, ValueKind.Text, "Answer") { Help = "Yes or No, the value of the answer chosen, or the short name of the device or flow picked" },
        new(Prompts.AnswerTextValue, ValueKind.Text, "Answer as shown") { Help = "The words of the answer chosen, like \"1 hour\" when it gives 1h" },
    ];

    private static ValueList<ProviderDescriptor> Declared() =>
    [
        new("audio.setDefault", "Set default device", Audio, Short,
        [
            Ref("device", "Audio device", LibraryKind.Audio),
            new("roles", ParamKind.Choice, "Use for") { Choices = ["all", "console", "communications"], Captions = ["Everything", "Media and system sounds", "Calls only"], Default = "all" },
        ])
        {
            Resources = ["audio"],
            Conditions = [new ConditionSpec("notDefault", "It isn't the default", "audio.isDefault", false)],
            Values =
            [
                new ValueSpec("device", ValueKind.Device, "Device") { Library = LibraryKind.Audio, Help = "The Library name of the device it made the default" },
                // D-130: a later Set default device can put it back. Only a device in the Library can be given.
                new ValueSpec("previous", ValueKind.Device, "Previous default") { Library = LibraryKind.Audio, Help = "The device that was the default before, if it's in your Library" },
            ],
        },
        new("audio.check", "Check default device", Audio, Short,
        [
            Ref("device", "Audio device", LibraryKind.Audio),
            new("is", ParamKind.Choice, "Is") { Choices = ["default", "notDefault"], Captions = ["It is the default", "It isn't the default"], Default = "default", Help = WaitUntilHelp },
        ]),
        new("audio.setVolume", "Set volume", Audio, Short,
        [
            Ref("device", "Audio device", LibraryKind.Audio, required: false, help: "Empty = the current default device."),
            new("percent", ParamKind.WholeNumber, "Volume (%)") { Required = true, Min = 0, Max = 100 },
        ])
        { Reports = ["device", "percent"], Values = [Previous(ValueKind.Number, "Volume before (%)", "How loud it was before; use it in a later Set volume to put it back")], Resources = ["audio"] },
        new("audio.mute", "Mute or unmute", Audio, Short,
        [
            Ref("device", "Audio device", LibraryKind.Audio, required: false, help: "Empty = the current default device."),
            new("muted", ParamKind.Boolean, "Muted") { Default = "true", OffCaption = "Not muted" },
        ])
        { Reports = ["device", "muted"], Values = [Previous(ValueKind.Text, "Muted before", "Yes or No; use it in a later Mute or unmute to put it back")], Resources = ["audio"] },
        new("audio.media", "Control media", Audio, Short,
        [
            new("action", ParamKind.Choice, "Action")
            {
                Choices = ["playPause", "play", "pause", "stop", "next", "previous"],
                Captions = ["Play or pause", "Play", "Pause", "Stop", "Next track", "Previous track"],
                Default = "playPause", Help = "Goes to the app that is playing on this PC. It can't tell whether anything played.",
            },
        ])
        { Reports = ["action"], Keywords = "play pause next previous track music video media key" },
        new("bluetooth.connect", "Connect", Bluetooth, TimeSpan.FromSeconds(20),
            [Ref("device", "Bluetooth device", LibraryKind.Bluetooth)])
        {
            Resources = ["bluetooth:{device}"],
            Conditions = [new ConditionSpec("disconnected", "It isn't connected", BluetoothConnected, false)],
            Values = [new ValueSpec("device", ValueKind.Device, "Device") { Library = LibraryKind.Bluetooth, Help = "The Library name of the device it connected" }],
        },
        new("bluetooth.disconnect", "Disconnect", Bluetooth, TimeSpan.FromSeconds(20),
            [Ref("device", "Bluetooth device", LibraryKind.Bluetooth)])
        {
            Resources = ["bluetooth:{device}"],
            Conditions = [new ConditionSpec("connected", "It's connected", BluetoothConnected, true)],
            Values = [new ValueSpec("device", ValueKind.Device, "Device") { Library = LibraryKind.Bluetooth, Help = "The Library name of the device it disconnected" }],
        },
        // Read-only: takes the device's lock so it answers after a Connect that is still running.
        new("bluetooth.check", "Check connection", Bluetooth, Short,
        [
            Ref("device", "Bluetooth device", LibraryKind.Bluetooth),
            new("is", ParamKind.Choice, "Is") { Choices = ["connected", "disconnected"], Captions = ["It's connected", "It isn't connected"], Default = "connected", Help = WaitUntilHelp },
        ])
        { Resources = ["bluetooth:{device}"] },
        new("display.topology", "Project screens", Display, Short,
        [
            new("mode", ParamKind.Choice, "Mode") { Required = true, Choices = ["internal", "clone", "extend", "external"], Captions = ["This PC only", "Duplicate", "Extend", "Second screen only"] },
        ])
        { Reports = ["mode"], Values = [Previous(ValueKind.Text, "Mode before", "How the screens were before; use it in a later Project screens to put it back")], Resources = ["display"] },
        new("display.outputs", "Use only these screens", Display, Short,
        [
            new("outputs", ParamKind.TextList, "Screens")
            {
                Required = true, Help = "The others are turned off.", Suggest = ParamSuggest.Devices("displays"),
            },
            Remember,
        ])
        { Reports = ["outputs"], Values = [Previous(ValueKind.Text, "Screens before", "The screens that were on, one per line; use it as the only screen in a later Use only these screens")], Resources = ["display"] },
        new("display.layout", "Restore screen layout", Display, Short,
            [Ref("layout", "Layout", LibraryKind.Display, help: "A layout captured with cad capture-display-layout."), Remember])
        { Reports = ["layout"], Values = [new ValueSpec(StepReports.Previous, ValueKind.Device, "Layout before") { Library = LibraryKind.Display, Help = "The layout in your Library that the screens matched before, if one did" }], Resources = ["display"] },
        new("display.screensOff", "Turn screens off", Display, Short,
        [
            new("mouseWakes", ParamKind.Boolean, "Moving the mouse wakes them")
            {
                Default = "false",
                Help = "Off: moving the mouse shows only black (on OLED, black pixels stay off); a click or a key "
                    + "brings the desktop back. On: any input wakes them.",
            },
            new("keepAwake", ParamKind.Boolean, "Keep the PC awake while they're off")
            {
                Default = "true", OffCaption = "The PC may sleep",
                Help = "The PC doesn't go to sleep on its own until a click or a key brings the desktop back, so "
                    + "downloads and other work go on. Closing the lid or the power button still puts it to sleep. "
                    + "On laptops that sleep when the screen goes off (Modern Standby), the screens stay on but black "
                    + "instead: on OLED, black pixels are off.",
            },
        ])
        {
            Resources = ["display"],
            Keywords = "monitor power sleep blank",
        },
        // Read-only (D-077): compares the screens on now with a captured layout; changes nothing.
        new("display.check", "Check layout", Display, Short,
        [
            Ref("layout", "Layout", LibraryKind.Display, help: "A layout captured with cad capture-display-layout."),
            new("is", ParamKind.Choice, "Is") { Choices = ["matches", "differs"], Captions = ["The screens match it", "The screens differ from it"], Default = "matches", Help = WaitUntilHelp },
        ])
        { Resources = ["display"] },
        new("display.count", "Check screen count", Display, Short,
        [
            new("count", ParamKind.WholeNumber, "Screens") { Default = "2", Min = 1, Max = 16 },
            new("is", ParamKind.Choice, "Is") { Choices = ["atLeast", "fewer"], Captions = ["At least this many are on", "Fewer are on"], Default = "atLeast", Help = WaitUntilHelp },
        ])
        {
            Keywords = "monitor external second screens how many",
            Values = [new ValueSpec("count", ValueKind.Number, "Screens on") { OnFailure = true, Help = "How many screens are on" }],
        },
        new("process.run", "Run program", Process, TimeSpan.FromSeconds(30),
        [
            new("path", ParamKind.FilePath, "Program") { Required = true, Fixed = true },
            new("args", ParamKind.TextList, "Arguments") { Fill = FillRule.Argument, Help = "One argument per line. A value from an earlier step stays one argument, whatever it holds." },
            new("cwd", ParamKind.FolderPath, "Start in") { Fill = FillRule.Argument },
            new("wait", ParamKind.Boolean, "Wait until it exits") { Default = "true", OffCaption = "Doesn't wait" },
            new("exitCodes", ParamKind.TextList, "Exit codes that mean success") { When = new("wait", ["true"]), Default = "0" },
        ])
        {
            Conditions = [new ConditionSpec("notRunning", "It isn't running", "process.running", false)],
            Values = [ExitCode, Output],
        },
        new("process.open", "Open file or address", Process, TimeSpan.FromSeconds(30),
        [
            new("target", ParamKind.Text, "File, folder or address")
            {
                Required = true, Fill = FillRule.Target,
                Help = "Opens in the app that handles it, without waiting. A value from an earlier step stays part of the name or address, never a command.",
                Examples =
                [
                    new("A web page", "https://example.com"),
                    new("A Steam game", "steam://rungameid/730"),
                    new("Windows settings", "ms-settings:display"),
                    new("A folder", @"%USERPROFILE%\Downloads"),
                ],
            },
        ])
        { Reports = ["target"], Keywords = "launch website url link document folder default app steam" },
        new("process.close", "Close program", Process, TimeSpan.FromSeconds(30),
        [
            new("program", ParamKind.Text, "Program") { Required = true, Fill = FillRule.Argument, Help = "Its name or path, like Spotify or Spotify.exe. Not running counts as done." },
            new("force", ParamKind.Duration, "End it after")
            {
                Default = "10s", Help = "It is asked to close first; if it is still there after this long, it is ended (with the programs it started). The step itself gives up after 30 s.",
            },
        ])
        { Reports = ["program"], Values = [Previous(ValueKind.Text, "Was running before", "Yes or No")] },
        new("process.check", "Check program", Process, Short,
        [
            new("program", ParamKind.Text, "Program") { Required = true, Fill = FillRule.Argument, Help = "Its name or path, like Spotify or Spotify.exe." },
            new("is", ParamKind.Choice, "Is") { Choices = ["running", "notRunning"], Captions = ["Running", "Not running"], Default = "running", Help = WaitUntilHelp },
        ]) { Keywords = "running is" },
        new(PowerShellId, "Run PowerShell", Script, TimeSpan.FromSeconds(60),
            [new("script", ParamKind.MultilineText, "Script")
            {
                Required = true, Fixed = true, Examples = PowerShellExamples,
                Help = "Values from earlier steps are not pasted into the script: read them as $env:DAZE_<STEP>_<VALUE>, like $env:DAZE_BT_DEVICE.",
            }])
        {
            Values = [ExitCode, Output],
        },
        new("http.request", "Send web request", Http, Short,
        [
            new("url", ParamKind.Text, "Address")
            {
                Required = true, Examples = [new("Sunshine: close the running app", "https://localhost:47990/api/apps/close")],
                Fill = FillRule.Url,
            },
            new("method", ParamKind.Choice, "Method") { Choices = ["GET", "POST", "PUT", "PATCH", "DELETE"], Default = "GET" },
            new("headers", ParamKind.TextMap, "Headers") { Examples = [new("JSON", "Content-Type: application/json")] },
            new("body", ParamKind.MultilineText, "Body") { Fill = FillRule.Body, Examples = [new("JSON", "{ \"key\": \"value\" }")] },
            new("credential", ParamKind.Text, "Sign in with")
            {
                Fixed = true,
                Help = "Name of a saved credential; the secret stays in Windows Credential Manager.",
                Suggest = ParamSuggest.Devices("credentials"),
            },
        ])
        {
            Values =
            [
                new ValueSpec("status", ValueKind.Number, "Status code") { OnFailure = true, Help = "The number the server answered with (200 = fine)" },
                new ValueSpec("body", ValueKind.Text, "Response") { Sensitive = true, Help = "What the server sent back (the first 1,000 characters, or 64 KB when a Get from text reads it). Only read when a later step uses it" },
            ],
        },
        // D-158: a Telegram bot's key stays in Credential Manager; the editor's "Set up Telegram" fills bot and chat.
        new(TelegramSendId, "Send Telegram message", TelegramGlyph, Short,
        [
            new("bot", ParamKind.Text, "Bot")
            {
                Required = true, Fixed = true, SetsUpTelegram = true, Suggest = ParamSuggest.Devices("credentials"),
                Help = "The saved name of your bot's key; Set up Telegram makes it. The key stays in Windows Credential Manager.",
            },
            new("chat", ParamKind.Text, "Chat")
            {
                Required = true,
                Help = "Set up Telegram fills it in: your chat's or group's number, or a channel's @name.",
            },
            new("text", ParamKind.MultilineText, "Message")
            {
                Required = true, 
                Examples = [new("Flow finished", "{@flow} finished at {@time}"), new("What started it", "{@flow} started by {@trigger}")],
            },
            new("silent", ParamKind.Boolean, "Send silently") { Default = "false", Help = "It arrives without a sound." },
        ])
        { Keywords = "telegram chat phone message notify bot" },
        // Android order (REVIEW F6): connect, apps, sequence and keys, media and sound, screen, wake/sleep.
        new("android.connect", "Connect", Tv, TimeSpan.FromSeconds(20),
            [Ref("device", "Android device", LibraryKind.Android)])
        { Reports = ["device"], Resources = ["adb:{device}"] },
        new("android.start", "Start app", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("app", ParamKind.Text, "App")
            {
                Required = true, Help = "Pick one from the list, or type its package name (like com.spotify.music).",
                Suggest = ParamSuggest.Devices(ParamSuggest.AndroidApps),
            },
        ])
        { Reports = ["device", "app"], Resources = ["adb:{device}"] },
        new("android.stop", "Stop app", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("app", ParamKind.Text, "App")
            {
                Required = true, Help = "Pick one from the list, or type its package name (like com.spotify.music). Not running counts as done.",
                Suggest = ParamSuggest.Devices(ParamSuggest.AndroidApps),
            },
        ])
        { Reports = ["device", "app"], Resources = ["adb:{device}"] },
        new("android.open", "Open address", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("address", ParamKind.Text, "Address")
            {
                Required = true, Help = "Opens in the app that handles it.", Fill = FillRule.Url,
                Examples = [new("A web page", "https://example.com"), new("A YouTube video", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")],
            },
        ])
        { Reports = ["device", "address"], Resources = ["adb:{device}"] },
        new("android.switchInput", "Switch input", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("input", ParamKind.Choice, "Input")
            {
                Choices = ["hdmi1", "hdmi2", "hdmi3", "hdmi4", "tuner"],
                Captions = ["HDMI 1", "HDMI 2", "HDMI 3", "HDMI 4", "TV tuner"], Default = "hdmi1",
                Help = "For TVs with Android TV or Google TV. Already on it counts as done.",
            },
        ])
        { Reports = ["device", "input"], Resources = ["adb:{device}"], Keywords = "tv hdmi source input port tuner" },
        new("android.input", "Play sequence", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("input", ParamKind.Text, "Sequence")
            {
                Required = true, Help = "One of the key sequences saved with the Android device. Its keys are sent in order.",
                Suggest = ParamSuggest.Config(ParamSuggest.AndroidSequences),
            },
        ])
        { Reports = ["device", "input"], Resources = ["adb:{device}"] },
        new("android.keys", "Send keys", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("keys", ParamKind.TextList, "Keys")
            {
                Required = true, Help = "Sent in order. Drag a key by its handle, or press Alt+Up or Alt+Down on it, to move it.",
                Suggest = ParamSuggest.Static("androidKeys", AndroidKeys.Names), Ordered = true,
            },
        ])
        { Resources = ["adb:{device}"] },
        new("android.media", "Control media", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("action", ParamKind.Choice, "Action")
            {
                Choices = ["playPause", "play", "pause", "stop", "next", "previous", "fastForward", "rewind"],
                Captions = ["Play or pause", "Play", "Pause", "Stop", "Next track", "Previous track", "Fast forward", "Rewind"],
                Default = "playPause", Help = "Goes to the app that is playing.",
            },
        ])
        { Reports = ["device", "action"], Resources = ["adb:{device}"], Keywords = "play pause next previous track music video" },
        new("android.setVolume", "Set volume", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("stream", ParamKind.Choice, "Volume of")
            {
                Choices = ["media", "ring", "alarm", "notification", "system"],
                Captions = ["Media", "Ringtone", "Alarms", "Notifications", "System sounds"], Default = "media",
            },
            new("percent", ParamKind.WholeNumber, "Volume (%)") { Required = true, Min = 0, Max = 100, Help = "A share of the device's own range." },
        ])
        { Reports = ["device", "percent"], Values = [Previous(ValueKind.Number, "Volume before (%)", "How loud it was before; use it in a later Set volume to put it back")], Resources = ["adb:{device}"] },
        new("android.changeVolume", "Change volume", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("direction", ParamKind.Choice, "Direction") { Choices = ["up", "down"], Captions = ["Louder", "Quieter"], Default = "up" },
            new("times", ParamKind.WholeNumber, "Steps") { Min = 1, Max = 30, Default = "1", Help = "How many times the volume key is pressed." },
        ])
        { Reports = ["device", "direction", "times"], Resources = ["adb:{device}"] },
        new("android.mute", "Mute or unmute", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("muted", ParamKind.Boolean, "Muted") { Default = "true", OffCaption = "Not muted" },
        ])
        { Reports = ["device", "muted"], Resources = ["adb:{device}"] },
        new("android.setBrightness", "Set brightness", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("percent", ParamKind.WholeNumber, "Brightness (%)") { Required = true, Min = 0, Max = 100, Help = "Turns automatic brightness off." },
        ])
        { Reports = ["device", "percent"], Values = [Previous(ValueKind.Number, "Brightness before (%)", "How bright it was before; use it in a later Set brightness to put it back")], Resources = ["adb:{device}"] },
        new("android.wake", "Wake", Tv, TimeSpan.FromSeconds(20),
            [Ref("device", "Android device", LibraryKind.Android)])
        { Reports = ["device"], Resources = ["adb:{device}"] },
        new("android.sleep", "Sleep", Tv, TimeSpan.FromSeconds(20),
            [Ref("device", "Android device", LibraryKind.Android)])
        { Reports = ["device"], Resources = ["adb:{device}"] },
        // Read-only, and only asks an adb that is already running: it never starts one (D-077).
        new("android.check", "Check connection", Tv, TimeSpan.FromSeconds(20),
        [
            Ref("device", "Android device", LibraryKind.Android),
            new("is", ParamKind.Choice, "Is") { Choices = ["connected", "disconnected"], Captions = ["It's connected", "It isn't connected"], Default = "connected", Help = WaitUntilHelp },
        ])
        { Resources = ["adb:{device}"] },
        new("service.start", "Start service", Service, TimeSpan.FromSeconds(30),
            [new("name", ParamKind.Text, "Service") { Required = true, Suggest = ParamSuggest.Devices("services") }])
        {
            Reports = ["name"], Values = [Previous(ValueKind.Text, "Was running before", "Yes or No")],
            Resources = ["service:{name}"],
            Conditions = [new ConditionSpec("stopped", "It isn't running", "service.running", false)],
        },
        new("service.stop", "Stop service", Service, TimeSpan.FromSeconds(30),
            [new("name", ParamKind.Text, "Service") { Required = true, Suggest = ParamSuggest.Devices("services") }])
        {
            Reports = ["name"], Values = [Previous(ValueKind.Text, "Was running before", "Yes or No")],
            Resources = ["service:{name}"],
            Conditions = [new ConditionSpec("running", "It's running", "service.running", true)],
        },
        new("service.check", "Check service", Service, Short,
        [
            new("name", ParamKind.Text, "Service") { Required = true, Suggest = ParamSuggest.Devices("services") },
            new("is", ParamKind.Choice, "Is") { Choices = ["running", "stopped"], Captions = ["Running", "Stopped"], Default = "running", Help = WaitUntilHelp },
        ]),
        new("file.check", "Check file", File, Short,
        [
            new("path", ParamKind.Text, "File or folder") { Required = true, Fill = FillRule.Argument, Help = "A full path; %VARIABLES% work." },
            new("is", ParamKind.Choice, "Is") { Choices = ["exists", "missing"], Captions = ["It exists", "It's missing"], Default = "exists", Help = WaitUntilHelp },
        ]) { Keywords = "folder exists" },
        new("file.space", "Check free space", Drive, Short,
        [
            new("drive", ParamKind.Text, "Drive or folder") { Fill = FillRule.Argument, Default = "C:", Help = "Like C: or D:\\Backups; %VARIABLES% work." },
            new("gb", ParamKind.WholeNumber, "Free space (GB)") { Default = "10", Min = 1, Max = 1_000_000 },
            new("is", ParamKind.Choice, "Is") { Choices = ["atLeast", "below"], Captions = ["At least this much is free", "Less is free"], Default = "atLeast", Help = WaitUntilHelp },
        ])
        {
            Keywords = "disk drive storage full",
            Values = [new ValueSpec("free", ValueKind.Number, "Free space (GB)") { OnFailure = true, Help = "How many GB are free" }],
        },
        new("network.wake", "Wake over network", Network, TimeSpan.FromSeconds(15),
        [
            new("mac", ParamKind.Text, "Hardware (MAC) address")
            {
                Required = true, 
                Help = "Of the PC or device to wake, like aa:bb:cc:dd:ee:ff (dashes or aabb.ccdd.eeff work too). Sent on every network this PC is connected to. It must be set up to wake on the network.",
                Examples = [new("With colons", "aa:bb:cc:dd:ee:ff"), new("With dashes", "aa-bb-cc-dd-ee-ff")],
            },
        ]) { Keywords = "wol wake on lan magic packet power on turn on nas server" },
        // Network, power, PC and time checks (D-118): read-only, one read when the step runs.
        new("network.wifi", "Check Wi-Fi", Network, Short,
        [
            new("network", ParamKind.Text, "Network") { Suggest = ParamSuggest.Devices("wifi"), Help = "The Wi-Fi network's name. Empty = any Wi-Fi network." },
            new("is", ParamKind.Choice, "Is") { Choices = ["connected", "notConnected"], Captions = ["Connected", "Not connected"], Default = "connected", Help = WaitUntilHelp },
        ])
        {
            Keywords = "wifi wlan ssid wireless home office",
            Values = [new ValueSpec("network", ValueKind.Text, "Wi-Fi network") { OnFailure = true, Help = "The name of the Wi-Fi network it is connected to" }],
        },
        new("network.cable", "Check network cable", Network, Short,
        [
            new("is", ParamKind.Choice, "Is") { Choices = ["connected", "notConnected"], Captions = ["Connected", "Not connected"], Default = "connected", Help = WaitUntilHelp },
        ]) { Keywords = "ethernet lan wired dock" },
        new("network.internet", "Check internet", Network, Short,
        [
            new("is", ParamKind.Choice, "Is")
            {
                Choices = ["online", "offline"], Captions = ["Reachable", "Not reachable"], Default = "online",
                Help = "Uses Windows' own internet check; nothing is sent. " + WaitUntilHelp,
            },
        ]) { Keywords = "online offline connected web" },
        new("network.metered", "Check metered connection", Network, Short,
        [
            new("is", ParamKind.Choice, "Is")
            {
                Choices = ["metered", "notMetered"], Captions = ["Metered", "Not metered"], Default = "metered",
                Help = "Metered as set in Windows, or roaming, or over the data limit. " + WaitUntilHelp,
            },
        ]) { Keywords = "data limit hotspot mobile roaming" },
        new("network.vpn", "Check VPN", Network, Short,
        [
            new("name", ParamKind.Text, "VPN") { Help = "Part of the VPN adapter's name, like WireGuard. Empty = any VPN." },
            new("is", ParamKind.Choice, "Is") { Choices = ["connected", "notConnected"], Captions = ["Connected", "Not connected"], Default = "connected", Help = WaitUntilHelp },
        ]) { Keywords = "tunnel work remote" },
        // T24.8 (D-140): one probe, only when the step runs: a TCP connect, a web request or a ping, then closed.
        new("network.reach", "Check address", Network, TimeSpan.FromSeconds(30),
        [
            new("address", ParamKind.Text, "Address")
            {
                Required = true, 
                Help = "host:port connects to that port, a web address (http:// or https://) asks for the page, a host name alone pings it. Only this one probe is sent.",
                Examples = [new("A port", "nas:445"), new("A web page", "https://example.com"), new("A ping", "192.168.1.1")],
            },
            new("is", ParamKind.Choice, "Is") { Choices = ["reachable", "notReachable"], Captions = ["Reachable", "Not reachable"], Default = "reachable", Help = WaitUntilHelp },
            new("status", ParamKind.Text, "Web answers that count")
            {
                Help = "For a web address: like 200-299 or 200, 401. Empty = any answer counts.",
                Examples = [new("Any good answer", "200-299")],
            },
            new("method", ParamKind.Choice, "Ask for") { Choices = ["GET", "HEAD"], Captions = ["The page (GET)", "Only its headers (HEAD)"], Default = "GET", Help = "For a web address. Nothing of the page is kept." },
            new("timeout", ParamKind.Duration, "Give up after") { Default = "5s", Help = "1 to 20 s for an answer." },
        ])
        {
            Keywords = "ping reachable online up server nas port tcp connect website host answer",
            Values =
            [
                new ValueSpec("ms", ValueKind.Number, "Answer time (ms)") { OnFailure = true, Help = "How long the answer took, in milliseconds" },
                new ValueSpec("status", ValueKind.Number, "Status code") { OnFailure = true, Help = "The number a web address answered with (200 = fine)" },
            ],
        },
        new("pc.keys", "Press keys", Pc, Short,
        [
            new("keys", ParamKind.TextList, "Keys")
            {
                Required = true, Ordered = true, RecordsKeys = true, Suggest = ParamSuggest.Static("pcKeys", Input.KeyChord.Examples),
                Help = "Pressed in order, like Ctrl+Shift+M, F11 or Enter. Drag a key by its handle, or press Alt+Up or Alt+Down on it, to move it.",
            },
            new("program", ParamKind.Text, "Send to")
            {
                Fill = FillRule.Argument,
                Help = "Empty = the app in front. A program's name, like Teams or Teams.exe, brings its window to the front first.",
            },
        ])
        { Resources = ["keyboard"], Keywords = "hotkey shortcut keyboard keystroke send press key chord type app window" },
        // D-159: reads the state first, presses only when it must; no app needs to be in front.
        new("pc.setLockKey", "Set lock key", Pc, Short,
        [
            LockKeyParam(),
            new("state", ParamKind.Choice, "Turn") { Choices = ["on", "off", "toggle"], Captions = ["On", "Off", "The other way"], Default = "on" },
        ]) { Reports = ["key", "state"], Values = [Previous(ValueKind.Text, "State before", "On or Off; use it in a later Set lock key to put it back")], Resources = ["keyboard"], Keywords = "num lock numlock caps lock capslock scroll lock scrolllock number pad numpad toggle keyboard led" },
        // D-168: a timer, not a wait: the run ends at once and one engine-wide timer does the action later.
        new(PowerControlId, "Control power", Power, Short,
        [
            new(PowerAfter.ActionParam, ParamKind.Choice, "Do")
            {
                Choices = [.. PowerAfter.Actions], Captions = ["Sleep", "Hibernate", "Shut down", "Restart", "Sign out", "Lock"], Default = PowerAfter.Sleep,
                Help = "Shut down, Restart and Sign out ask open apps to close; an app with unsaved work can hold them up.",
            },
            new(LaterTime.Param, ParamKind.Text, "After")
            {
                Default = "0", 
                Help = "0 = now; else like 30m, 1h, 1h30m or 2 hours, up to 24 hours. Cancel or Off stops a timer that is set. "
                    + "A value works too, like the answer of an Ask step with your own choices.",
                Examples = [new("In an hour", "1h"), new("The answer of an Ask step", "{ask.answer}"), new("Stop the timer", "cancel")],
            },
            new(LaterTime.WarnParam, ParamKind.Boolean, "Warn a minute before") { Default = "true", OffCaption = "No warning", Help = "A message a minute before, when the timer is longer than that." },
        ])
        {
            Resources = ["power"], Reports = [PowerAfter.ActionParam],
            Keywords = "sleep timer suspend standby hibernate shut down shutdown restart reboot sign out log off logoff lock later delay night power off",
            Values = [new ValueSpec("at", ValueKind.Text, "At") { Help = "The time it happens, like 01:30; empty when it happens now or is cancelled" }],
        },
        new("pc.lockKey", "Check lock key", Pc, Short,
        [
            LockKeyParam(),
            new("is", ParamKind.Choice, "Is") { Choices = ["on", "off"], Captions = ["On", "Off"], Default = "on", Help = WaitUntilHelp },
        ]) { Keywords = "num lock numlock caps lock capslock scroll lock scrolllock number pad numpad keyboard" },
        new("power.source", "Check power", Power, Short,
        [
            new("is", ParamKind.Choice, "Is") { Choices = ["pluggedIn", "onBattery"], Captions = ["Plugged in", "On battery"], Default = "pluggedIn", Help = WaitUntilHelp },
        ]) { Keywords = "ac charger plugged battery laptop" },
        new("power.battery", "Check battery", Power, Short,
        [
            new("percent", ParamKind.WholeNumber, "Charge (%)") { Default = "20", Min = 1, Max = 100 },
            new("is", ParamKind.Choice, "Is") { Choices = ["atLeast", "below"], Captions = ["At least this much", "Below this"], Default = "atLeast", Help = WaitUntilHelp },
        ])
        {
            Keywords = "charge level low laptop",
            Values = [new ValueSpec("percent", ValueKind.Number, "Battery (%)") { OnFailure = true, Help = "The charge it read" }],
        },
        new("pc.idle", "Check idle time", Pc, Short,
        [
            new("for", ParamKind.Duration, "No input for") { Default = "5m", Help = "Time since the last key press or mouse move." },
            new("is", ParamKind.Choice, "Is") { Choices = ["idle", "active"], Captions = ["Idle at least this long", "Used more recently"], Default = "idle", Help = WaitUntilHelp },
        ])
        {
            Keywords = "away inactive afk keyboard mouse",
            Values = [new ValueSpec("idle", ValueKind.Text, "Idle time") { OnFailure = true, Help = "How long since the last key press or mouse move, like 1h 5m" }],
        },
        new("pc.locked", "Check locked", Pc, Short,
        [
            new("is", ParamKind.Choice, "Is") { Choices = ["locked", "unlocked"], Captions = ["Locked", "Unlocked"], Default = "locked", Help = WaitUntilHelp },
        ]) { Keywords = "lock screen signed away" },
        new("time.check", "Check time", Clock, Short,
        [
            new("days", ParamKind.Choice, "Days") { Choices = ["daily", "weekdays", "weekends"], Captions = ["Every day", "Monday to Friday", "Saturday and Sunday"], Default = "daily" },
            new("from", ParamKind.Text, "From") { Help = "Like 07:00. Empty, with To empty = all day." },
            new("to", ParamKind.Text, "To") { Help = "Like 22:30. Earlier than From = past midnight." },
            new("is", ParamKind.Choice, "Is") { Choices = ["inside", "outside"], Captions = ["Now is in this time", "Now is outside it"], Default = "inside", Help = WaitUntilHelp },
        ]) { Keywords = "time of day weekday weekend night morning hours schedule" },
        new(WaitId, "Wait", Wait, TimeSpan.FromHours(1),
        [
            new(WaitUntil.ModeParam, ParamKind.Choice, "Wait")
            {
                Fixed = true, Choices = [WaitUntil.Time, WaitUntil.Until], Captions = ["For a time", "Until something is true"], Default = WaitUntil.Time,
            },
            new("duration", ParamKind.Duration, "How long") { Required = true, When = new(WaitUntil.ModeParam, [WaitUntil.Time]) },
            new(WaitUntil.LimitParam, ParamKind.Duration, "Wait at most")
            {
                Default = WaitUntil.DefaultLimit, When = new(WaitUntil.ModeParam, [WaitUntil.Until]),
                Help = "The step fails if it still isn't true by then. Up to 24 hours.",
            },
        ])
        {
            Reports = ["duration"],
            Keywords = "until condition when ready delay pause",
            Values = [new ValueSpec(WaitUntil.WaitedValue, ValueKind.Text, "Waited") { OnFailure = true, Help = "How long it waited, like 12s" }],
        },
        new("notify", "Show message", Message, Short,
        [
            new("text", ParamKind.Text, "Message") { Required = true },
            new("sound", ParamKind.Boolean, "Play the notification sound") { Default = "true", OffCaption = "No sound" },
        ]),
        // T23.7 (DESIGN §9): one composed text, set once per run, that several later steps use as {id.text}. Not a variable.
        new(MakeTextId, "Make text", TextGlyph, Short,
        [
            new(StepValues.MakeTextParam, ParamKind.MultilineText, "Text")
            {
                Required = true, 
                Help = "Put values from earlier steps together once; later steps use the result as one value.",
                Examples = [new("A device and the time", "{bt.device} at {@time}")],
            },
        ])
        {
            Keywords = "compose join combine value string",
            Values = [new ValueSpec(StepValues.MakeTextParam, ValueKind.Text, "Text") { Help = "The text it made" }],
        },
        // T25.2 (D-144): takes one part of a text (a web answer, a file's text); fails with a sentence when it isn't there.
        new(ExtractId, "Get from text", TextGlyph, Short,
        [
            new("text", ParamKind.MultilineText, "Text")
            {
                Required = true, LongText = true,
                Help = "The text to take a part of, usually a value from an earlier step, like a web answer. Up to 64 KB.",
                Examples = [new("A web answer", "{web.body}")],
            },
            new("by", ParamKind.Choice, "Take")
            {
                Choices = ["json", "pattern", "between", "line"],
                Captions = ["A field of JSON", "A pattern (the first match)", "What is between two texts", "One line"],
                Default = "json",
                Help = "Fails with a sentence when the part isn't there, so a link for \"if it fails\" is the else.",
            },
            new("find", ParamKind.Text, "Look for")
            {
                
                Help = "A field like data.items[0].name; a pattern (its first group, else the whole match); the text before the part you want; or a line number, starting at 1.",
                Examples = [new("A JSON field", "data.items[0].name"), new("A number", "(\\d+)"), new("A line", "2")],
            },
            new("until", ParamKind.Text, "Up to")
            {
                When = new("by", ["between"]), Help = "The text after the part you want. Empty = to the end. Upper and lower case count.",
                Examples = [new("Between tags", "</b>")],
            },
        ])
        {
            Keywords = "extract parse json field regex pattern match substring between line split answer response web text",
            Values =
            [
                new ValueSpec("text", ValueKind.Text, "The part") { Help = "What was taken (the first 1,000 characters)" },
                new ValueSpec("number", ValueKind.Number, "The part as a number") { Help = "Only when the part is a number" },
            ],
        },
        // T24.3 (D-137): compares two texts that take values; fails when it doesn't hold, so the failure link is the "else".
        new(ValueCheckId, "Check value", TextGlyph, Short,
        [
            new("value", ParamKind.Text, "Value")
            {
                
                Help = "What to check, usually a value from an earlier step. Spaces at the ends don't count.",
                Examples = [new("An answer", "{ask.answer}"), new("A web status", "{web.status}")],
            },
            new("is", ParamKind.Choice, "Is")
            {
                Choices = ["is", "isNot", "contains", "doesNotContain", "startsWith", "endsWith", "isEmpty", "isNotEmpty", "atLeast", "below"],
                Captions = ["Is", "Isn't", "Contains", "Doesn't contain", "Starts with", "Ends with", "Is empty", "Isn't empty", "Is at least (numbers)", "Is below (numbers)"],
                Default = "is",
                Help = "Fails when it isn't, so a link for \"if it fails\" is the else. Numbers compare as numbers (5 is 5.0); at least and below need numbers.",
            },
            new("to", ParamKind.Text, "To") { When = new("is", ["isEmpty", "isNotEmpty"]) { Not = true }, Help = "What to compare with." },
            new("ignoreCase", ParamKind.Boolean, "Ignore upper and lower case") { Default = "true", OffCaption = "Exact case" },
        ])
        { Keywords = "if compare equal condition branch text number answer status contains" },
        new("flag.set", "Set flag", Flag, Short,
        [
            new("name", ParamKind.Text, "Flag") { Required = true, Suggest = ParamSuggest.Config(ParamSuggest.Flags) },
            new("value", ParamKind.Boolean, "On") { Default = "true", OffCaption = "Off" },
            Keep,
        ])
        { Reports = ["name", "value"], Values = [Previous(ValueKind.Text, "On before", "Yes or No; use it in a later Set flag to put it back")] },
        // Saved values (D-181): a text any flow can read later; the same store as flags, on disk only when asked.
        new(SaveValueId, "Save value", Saved, Short,
        [
            new("name", ParamKind.Text, "Name") { Required = true, Suggest = ParamSuggest.Config(ParamSuggest.SavedValues), Help = "Get saved value finds it by this name, in any flow." },
            new("value", ParamKind.Text, "Value")
            {
                Help = "Usually a value from an earlier step. Empty = forget what was saved.",
                Examples = [new("The answer of an Ask step", "{ask.answer}")],
            },
            Keep,
        ])
        {
            Keywords = "remember store variable keep setting choice last persist",
            Reports = ["value"],
            Values = [Previous(ValueKind.Text, "Saved before", "What was saved under this name before; empty when nothing was")],
        },
        new(SavedValueId, "Get saved value", Saved, Short,
        [
            new("name", ParamKind.Text, "Name") { Required = true, Suggest = ParamSuggest.Config(ParamSuggest.SavedValues) },
            new("default", ParamKind.Text, "When nothing is saved") { Help = "What it gives then. Empty = nothing." },
        ])
        {
            Keywords = "remember read load variable keep setting choice last persist",
            Values = [new ValueSpec("value", ValueKind.Text, "Saved value") { Help = "What was saved, else what \"When nothing is saved\" says" }],
        },
        new("flag.check", "Check flag", Flag, Short,
        [
            new("name", ParamKind.Text, "Flag") { Required = true, Suggest = ParamSuggest.Config(ParamSuggest.Flags) },
            new("value", ParamKind.Boolean, "Is on") { Default = "true", OffCaption = "Is off", Help = WaitUntilHelp },
        ]),
        // No resources: the step holds no lock while it waits; the called flow's steps take their own (D-062).
        new(RunFlowId, "Run flow", RunFlow, TimeSpan.FromMinutes(10),
        [
            new("flow", ParamKind.Text, "Flow")
            {
                Required = true, Suggest = ParamSuggest.Config(ParamSuggest.Flows), RefersTo = ConfigRef.Flow, Fixed = true,
            },
            new("wait", ParamKind.Boolean, "Wait for it to finish")
            {
                Fixed = true, Default = "true", OffCaption = "Doesn't wait",
                Help = "On: steps after this wait for it, and its result decides what runs next. Off: it starts on its own, and this flow carries on at once.",
            },
            // Once per item (D-180): one after the other, each a call of its own; {@item} in the inputs is the item.
            new(FlowEach.Param, ParamKind.TextList, "For each")
            {
                LongText = true, When = new("wait", ["true"]),
                Help = "Runs it once for each item, in order (up to 50). Put the item in one of its inputs below. An item that is a value gives one item per line of it.",
                Examples = [new("Two programs", "notepad"), new("A list from an Ask step", "{ask.answer}")],
            },
            new(FlowEach.StopAtParam, ParamKind.Choice, "Stop before the end")
            {
                Choices = [FlowEach.Never, FlowEach.AtFailure, FlowEach.AtSuccess],
                Captions = ["No, do every item", "When one doesn't work", "When one works"], Default = FlowEach.Never,
                When = new(FlowEach.Param, [""]) { Not = true },
                Help = "When one works: this step works as soon as one item does. Else it fails if any item didn't work. Try again only does the items that didn't.",
            },
            // Input name → a Library key of that input's kind, or this flow's own $name (D-064); missing = its default.
            new(FlowInputs.Param, ParamKind.TextMap, "Inputs")
            {
                Fixed = true, // each entry is checked and filled against the called flow's input (CheckPassedInputs, CallAsync)
                Help = "What each of its inputs gets. Inputs not given use that flow's defaults.",
                Examples = [new("Another device", "output: sony")],
            },
            // Repeat (T27.6, D-151): only while it waits; the last round decides the step.
            new(FlowRepeat.RepeatParam, ParamKind.WholeNumber, "Repeat (times)")
            {
                Default = "1", Min = 1, Max = FlowRepeat.MaxRounds, When = new(FlowEach.Param, [""]), // needs "wait" too, through For each
                Help = "Runs it up to this many times (1 to 50). Each time has its own time limit.",
            },
            new(FlowRepeat.UntilParam, ParamKind.Choice, "Stop repeating when")
            {
                Choices = [FlowRepeat.UntilWorks, FlowRepeat.UntilFails], Captions = ["It works", "It doesn't work"], Default = FlowRepeat.UntilWorks,
                When = new(FlowRepeat.RepeatParam, ["1"]) { Not = true },
                Help = "It works: try again until it does. It doesn't work: run it every time until one fails. The last time decides this step.",
            },
            new(FlowRepeat.PauseParam, ParamKind.Duration, "Wait between")
            {
                Default = "0s", When = new(FlowRepeat.RepeatParam, ["1"]) { Not = true, Or = new(FlowEach.Param, [""]) { Not = true } }, Help = "0 to 10m before each time after the first.",
            },
            // Later (D-179): only when it doesn't wait. One timer per flow; the run that set it ends at once.
            new(LaterTime.Param, ParamKind.Text, "After")
            {
                When = new("wait", ["false"]),
                Help = "Empty or 0 = now; else like 30m, 1h, 1h30m or 2 hours, up to 24 hours. A new time replaces one that is set for the same flow; "
                    + "Cancel or Off stops it, and so does the tray menu. Exiting Ctrl Alt Daze or restarting the PC forgets it.",
                Examples = [new("In an hour", "1h"), new("The answer of an Ask step", "{ask.answer}"), new("Stop the timer", "cancel")],
            },
            new(LaterTime.WarnParam, ParamKind.Boolean, "Warn a minute before")
            {
                Default = "true", OffCaption = "No warning", When = new(LaterTime.Param, ["", "0"]) { Not = true }, Help = "A message a minute before, when After is longer than that.",
            },
        ])
        {
            Keywords = "later delay timer schedule start call subflow each every item list loop repeat",
            Values = [new ValueSpec("at", ValueKind.Text, "At") { Help = "The time it starts, like 01:30; empty when it starts now or is cancelled" }],
        },
        // No resources yet: T12.4 decides how menus serialize (the presenter's gate, DESIGN §3.2).
        new(MenuShowId, "Show menu", MenuGlyph, TimeSpan.FromMinutes(10),
        [
            new("items", ParamKind.TextList, "Flows")
            {
                Required = true, Ordered = true, Suggest = ParamSuggest.Config(ParamSuggest.Flows), RefersTo = ConfigRef.Flow, Fixed = true,
                Help = "1 to 12 flows, in menu order. Keys 1 to 9 pick the first nine.",
            },
            new("title", ParamKind.Text, "Title") { Help = "Empty = this flow's name." },
            new("layout", ParamKind.Choice, "Layout") { Choices = ["list", "grid"], Captions = ["List", "Grid"], Default = "list" },
            new("size", ParamKind.Choice, "Size")
            {
                Choices = ["normal", "large"], Captions = ["Normal", "Large"], Default = "normal", Help = "Large is for a screen across the room.",
            },
            new("closeAfter", ParamKind.Duration, "Close after")
            {
                Default = "30s", Help = "5 s to 10 min with no input; any input starts the count again.",
            },
            new("wait", ParamKind.Boolean, "Wait for it to finish")
            {
                Fixed = true, Default = "false",
                Help = "On: this step waits for the picked flow and takes its result. Off: the picked flow starts on its own.",
            },
        ])
        {
            Answers = true,
        },
        // No resources: the prompt waits for a person, never for a device (D-107).
        new(PromptAskId, "Ask", AskGlyph, TimeSpan.FromMinutes(11),
        [
            new("mode", ParamKind.Choice, "Kind")
            {
                Fixed = true, Choices = [Prompts.Confirm, Prompts.Choose], Captions = ["Yes or No", "Choose"], Default = Prompts.Confirm,
                Help = "Yes or No: Yes goes on; No fails the step, unless a connection is for No. Choose: pick one of 2 to 12 answers.",
            },
            new("question", ParamKind.Text, "Question") { Required = true },
            new("choices", ParamKind.TextList, "Answers")
            {
                Ordered = true, When = new("mode", [Prompts.Choose]), Help = "2 to 12 answers, in order. \"1 hour = 1h\" shows 1 hour and gives 1h. Keys 1 to 9 pick the first nine.",
            },
            new("flag", ParamKind.Text, "Remember the answer in flag")
            {
                Suggest = ParamSuggest.Config(ParamSuggest.Flags),
                Help = "Yes turns the flag on, No off. For Choose, the flag \"name:answer\" turns on and the others off, so \"Check flag\" can branch on it.",
            },
            new("timeout", ParamKind.Duration, "Wait")
            {
                Default = "30s", Help = "5 s to 10 min for an answer.",
            },
            new("onTimeout", ParamKind.Choice, "No answer")
            {
                Choices = [Prompts.Stop, Prompts.UseDefault, Prompts.Skip], Captions = ["Stop the flow", "Use the default answer", "Carry on without it"],
                Help = "Empty = stop the flow (its history says \"No answer\"), so a run nobody is there for never waits.",
            },
            new("default", ParamKind.Text, "Default answer")
            {
                When = new("onTimeout", [Prompts.UseDefault]), Help = "Yes or no, or one of the answers.",
            },
        ])
        {
            Answers = true,
        },
        // A person picks a Library item; later steps use it as "$result:<id>" (D-117). No resources, like Ask.
        new(PromptPickId, "Pick device", PickGlyph, TimeSpan.FromMinutes(11),
        [
            new("kind", ParamKind.Choice, "Pick")
            {
                Fixed = true, Choices = [.. PickResults.KindWords], Captions = ["Audio device", "Bluetooth device", "Screen layout", "Android device", "Bound device"],
                Default = "audio", Help = "Lists your Library's items of this kind. Later steps can use the one picked.",
            },
            new("question", ParamKind.Text, "Question") { Help = "Empty = \"Pick an audio device\" (or the kind you chose)." },
            new("timeout", ParamKind.Duration, "Wait")
            {
                Default = "30s", Help = "5 s to 10 min for an answer.",
            },
            new("onTimeout", ParamKind.Choice, "No answer")
            {
                Choices = [Prompts.Stop, Prompts.UseDefault], Captions = ["Stop the flow", "Use the default"],
                Help = "Empty = stop the flow (its history says \"No answer\"), so a run nobody is there for never waits.",
            },
            new("default", ParamKind.Text, "Default")
            {
                Fixed = true, LibraryFrom = "kind", Help = "The Library item to use when nobody answers, and the one shown first.",
            },
        ])
        {
            Answers = true,
            Values = [new ValueSpec("device", ValueKind.Device, "Device") { Help = "The Library name of the one picked" }],
        },
        // T24.1, D-133: no resources, nothing to wait for; the guard after a check.
        new(StopFlowId, "Stop flow", StopGlyph, Short,
        [
            new("mode", ParamKind.Choice, "Stop")
            {
                Fixed = true, Choices = ["quiet", "failed"], Captions = ["Quietly", "As failed"], Default = "quiet",
                Help = "Quietly: nothing is shown and it isn't a problem. As failed: the flow counts as not finished, with your message.",
            },
            new("message", ParamKind.Text, "Message")
            {
                Help = "Shown in the run's history, and as the reason when it stops as failed.",
                Examples = [new("Say why", "Not at home")],
            },
        ])
        {
            Keywords = "guard end exit quit cancel abort halt return only if",
        },
    ];

    /// <summary>The <c>wait</c> step type; its time limit follows its length (D-171).</summary>
    public const string WaitId = "wait";

    /// <summary>The <c>flow.stop</c> step type (T24.1, D-133).</summary>
    public const string StopFlowId = "flow.stop";

    /// <summary>The <c>power.control</c> step type (D-168).</summary>
    public const string PowerControlId = "power.control";

    /// <summary>The <c>prompt.pick</c> step type (D-117).</summary>
    public const string PromptPickId = "prompt.pick";

    /// <summary>The <c>prompt.ask</c> step type (M20, D-107).</summary>
    public const string PromptAskId = "prompt.ask";

    /// <summary>The <c>menu.show</c> step type (M12, D-054).</summary>
    public const string MenuShowId = "menu.show";

    /// <summary>The <c>script.powershell</c> step type: gets earlier values as environment variables (D-129).</summary>
    public const string PowerShellId = "script.powershell";

    /// <summary><c>menu.show</c>'s item count and <c>closeAfter</c> range (DESIGN §2.1).</summary>
    public const int MaxMenuItems = 12;

    public static readonly TimeSpan MinCloseAfter = TimeSpan.FromSeconds(5), MaxCloseAfter = TimeSpan.FromMinutes(10);

    /// <summary>The <c>flow.run</c> step type (D-061, D-062).</summary>
    public const string RunFlowId = "flow.run";

    /// <summary>Make text (T23.7): gives its filled <c>text</c> setting as the value <c>text</c>.</summary>
    public const string MakeTextId = "text.make";

    public const string ValueCheckId = "value.check";

    /// <summary>Save value and Get saved value (D-181).</summary>
    public const string SaveValueId = "value.save", SavedValueId = "value.saved";

    /// <summary>Get from text (T25.2).</summary>
    public const string ExtractId = "text.extract";

    /// <summary>Check address (T24.8).</summary>
    public const string ReachId = "network.reach";

    /// <summary>
    /// The read-only check steps (D-081, D-118): they change nothing and fail when the fact isn't what was chosen.
    /// <c>cad check</c> runs only these.
    /// </summary>
    public static IReadOnlySet<string> Checks { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "audio.check", "bluetooth.check", "display.check", "display.count", "process.check", "android.check", "service.check",
        "file.check", "file.space", "flag.check", "network.wifi", "network.cable", "network.internet", "network.metered",
        "network.vpn", "network.reach", "power.source", "power.battery", "pc.idle", "pc.locked", "pc.lockKey", "time.check", "value.check",
    };

    public static ProviderDescriptor? Find(string id) => All.FirstOrDefault(d => d.Id == id);

    private static ParamSpec LockKeyParam() =>
        new("key", ParamKind.Choice, "Key") { Choices = ["numLock", "capsLock", "scrollLock"], Captions = ["Num Lock", "Caps Lock", "Scroll Lock"], Default = "numLock" };

    private static ParamSpec Ref(string name, string title, LibraryKind kind, bool required = true, string? help = null) =>
        new(name, ParamKind.LibraryRef, title) { Library = kind, Required = required, Help = help };
}
