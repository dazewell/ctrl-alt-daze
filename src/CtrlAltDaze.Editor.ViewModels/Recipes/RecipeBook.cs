using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Recipes;

/// <summary>
/// The recipes "New flow › From a recipe" offers (D-182). Each shows blocks working together, and every one is loaded and validated by a test.
/// Rules: nothing that starts by itself changes the PC (it only shows a message), power actions ask first, and an answer that cancels has a line of its own.
/// </summary>
public static class RecipeBook
{
    public static IReadOnlyList<Recipe> All { get; } =
    [
        new("close-programs", "Close every program in a list",
            "Closes each program on the list, one after the other, and says which ones didn't close. Change the list under How often in the step.",
            """
              close-programs:
                name: Close programs
                nodes:
                  - { id: each, step: flow.run, name: Close each program, with: { flow: close-one-program, forEach: [Spotify, Discord, Steam], inputs: { program: "{@item}" } }, onFailure: skip }
                  - { id: failed, step: notify, with: { text: "Still open: {each.itemsFailed}" }, after: [{ id: each, when: failure }] }
              close-one-program:
                name: Close one program
                tray: { show: false }
                inputs:
                  program: { kind: text, name: Program, default: "" }
                nodes:
                  - { id: close, step: process.close, with: { program: "{$program}" } }
            """) { Keywords = "quit exit apps kill for each" },
        new("open-set", "Open a set of pages and folders",
            "Opens everything on the list, one after the other. Put your own web pages, files and folders under How often in the step.",
            """
              open-set:
                name: Open my set
                nodes:
                  - { id: each, step: flow.run, name: Open each one, with: { flow: open-one, forEach: ["https://calendar.google.com", "https://mail.google.com", "%USERPROFILE%\\Documents"], inputs: { target: "{@item}" }, pause: 1s } }
              open-one:
                name: Open one thing
                tray: { show: false }
                inputs:
                  target: { kind: text, name: File or address, default: "" }
                nodes:
                  - { id: open, step: process.open, with: { target: "{$target}" } }
            """) { Keywords = "work morning start websites urls for each" },
        new("first-headphones", "Connect the first headphones that answer",
            "Tries your headphones in order and stops at the first that connects.",
            """
              first-headphones:
                name: Connect headphones
                nodes:
                  - { id: each, step: flow.run, name: Try each one, with: { flow: connect-one, forEach: [need-first, need-second], stopAt: works, inputs: { device: "{@item}" } }, onFailure: skip }
                  - { id: yes, step: notify, with: { text: "Connected: {each.itemsWorked}", sound: false }, after: [each] }
                  - { id: no, step: notify, with: { text: "No headphones answered" }, after: [{ id: each, when: failure }] }
              connect-one:
                name: Connect one device
                tray: { show: false }
                inputs:
                  device: { kind: bluetooth, name: Bluetooth device, default: need-first }
                nodes:
                  - { id: bt, step: bluetooth.connect, with: { device: $device } }
            """) { Needs = [new("first", LibraryKind.Bluetooth, "Try first"), new("second", LibraryKind.Bluetooth, "Then try")], Keywords = "bluetooth for each earbuds" },
        new("headphones", "Connect headphones and use them",
            "Connects the headphones, then makes them the default sound device.",
            """
              headphones:
                name: Headphones on
                nodes:
                  - { id: bt, step: bluetooth.connect, with: { device: need-bluetooth }, retry: { count: 2, delay: 3s } }
                  - { id: out, step: audio.setDefault, with: { device: need-audio }, after: [bt] }
            """) { Needs = [new("bluetooth", LibraryKind.Bluetooth, "Headphones"), new("audio", LibraryKind.Audio, "Their sound device")], Keywords = "bluetooth audio" },
        new("pick-output", "Pick where the sound goes",
            "Asks which sound device to use, sets it and says which it was.",
            """
              pick-output:
                name: Pick sound device
                nodes:
                  - { id: pick, step: prompt.pick, with: { kind: audio, question: "Where should the sound go?" } }
                  - { id: out, step: audio.setDefault, with: { device: "$result:pick" }, after: [pick] }
                  - { id: told, step: notify, with: { text: "Sound goes to {pick.device}", sound: false }, after: [out] }
            """) { Keywords = "audio speakers headphones ask choose output" },
        new("mute-for", "Mute for a while",
            "Asks how long, mutes the PC, then puts the sound back as it was. Change the times in the Ask step.",
            """
              mute-for:
                name: Mute for a while
                nodes:
                  - { id: ask, step: prompt.ask, with: { mode: choose, question: "Mute for how long?", choices: ["10 minutes = 10m", "30 minutes = 30m", "1 hour = 1h"] } }
                  - { id: mute, step: audio.mute, with: { muted: true }, after: [ask] }
                  - { id: wait, step: wait, with: { duration: "{ask.answer}" }, after: [mute] }
                  - { id: back, step: audio.mute, with: { muted: "{mute.previous|false}" }, after: [wait] }
            """) { Keywords = "sound silence quiet timer" },
        new("volume-menu", "Choose a volume by name",
            "Asks for Quiet, Normal or Loud and sets the volume. Each answer is a word and the number it stands for.",
            """
              volume-menu:
                name: Volume
                nodes:
                  - { id: ask, step: prompt.ask, with: { mode: choose, question: "How loud?", choices: ["Quiet = 15", "Normal = 40", "Loud = 75"] } }
                  - { id: set, step: audio.setVolume, with: { percent: "{ask.answer}" }, after: [ask] }
            """) { Keywords = "sound level menu" },
        new("timer", "Timer that remembers your last choice",
            "Asks for a time and starts with the one you chose last, even after a restart. Then it waits and tells you.",
            """
              timer:
                name: Timer
                nodes:
                  - { id: last, step: value.saved, with: { name: timer length, default: 10m } }
                  - { id: ask, step: prompt.ask, with: { mode: choose, question: "Tell me in…", choices: ["5 minutes = 5m", "10 minutes = 10m", "25 minutes = 25m", "1 hour = 1h"], onTimeout: use-default, default: "{last.value}" }, after: [last] }
                  - { id: keep, step: value.save, with: { name: timer length, value: "{ask.answer}", remember: true }, after: [ask] }
                  - { id: wait, step: wait, with: { duration: "{ask.answer}" }, after: [keep] }
                  - { id: done, step: notify, with: { text: "Time's up: {ask.answerText}" }, after: [wait] }
            """) { Keywords = "pomodoro reminder alarm saved value keep" },
        new("focus", "Focus mode, on and off",
            "Run it once to start focusing, again to stop. It remembers which one is next, even after a restart. Add your own steps to both sides.",
            """
              focus:
                name: Focus mode
                nodes:
                  - { id: is, step: flag.check, with: { name: focus }, onFailure: skip }
                  - { id: off, step: flag.set, with: { name: focus, value: false, remember: true }, after: [is] }
                  - { id: loud, step: audio.mute, with: { muted: false }, after: [off] }
                  - { id: ended, step: notify, with: { text: "Focus is over", sound: false }, after: [loud] }
                  - { id: on, step: flag.set, with: { name: focus, value: true, remember: true }, after: [{ id: is, when: failure }] }
                  - { id: quiet, step: audio.mute, with: { muted: true }, after: [on] }
                  - { id: started, step: notify, with: { text: "Focus started", sound: false }, after: [quiet] }
            """) { Keywords = "toggle switch flag work" },
        new("sleep-timer", "Sleep timer",
            "Asks when the PC should sleep. It warns a minute before. Run it again to cancel, or use Cancel in the tray menu.",
            """
              sleep-timer:
                name: Sleep timer
                nodes:
                  - { id: ask, step: prompt.ask, with: { mode: choose, question: "Sleep after…", choices: ["30 minutes = 30m", "1 hour = 1h", "2 hours = 2h", "Cancel the timer = cancel"] } }
                  - { id: sleep, step: power.control, with: { action: sleep, after: "{ask.answer}" }, after: [ask] }
                  - { id: cancel, step: power.control, name: Cancel the timer, with: { action: sleep, after: cancel }, after: [{ id: ask, answer: cancel }] }
                  - { id: off, step: notify, with: { text: "The sleep timer is off", sound: false }, after: [cancel] }
            """) { Keywords = "power off night later delay" },
        new("power-menu", "Power menu",
            "Asks what to do: sleep, restart, shut down or lock. It happens a few seconds later, so you can still cancel it from the tray.",
            """
              power-menu:
                name: Power menu
                nodes:
                  - { id: ask, step: prompt.ask, with: { mode: choose, question: "What should the PC do?", choices: ["Lock = lock", "Sleep = sleep", "Restart = restart", "Shut down = shutDown"] } }
                  - { id: do, step: power.control, with: { action: "{ask.answer}", after: 10s }, after: [ask] }
            """) { Keywords = "shutdown restart reboot lock sleep" },
        new("good-night", "Good night",
            "Asks first, then pauses the music and puts the PC to sleep a minute later.",
            """
              good-night:
                name: Good night
                nodes:
                  - { id: ask, step: prompt.ask, with: { question: "Put the PC to sleep?" } }
                  - { id: pause, step: audio.media, with: { action: pause }, after: [ask] }
                  - { id: sleep, step: power.control, with: { action: sleep, after: 1m }, after: [pause] }
            """) { Keywords = "bed evening power" },
        new("movie", "Movie on the TV",
            "Shows the picture on the second screen only and sends the sound there. Run Back to the desk afterwards.",
            """
              movie:
                name: Movie on the TV
                nodes:
                  - { id: screens, step: display.topology, with: { mode: external } }
                  - { id: sound, step: audio.setDefault, with: { device: need-tv }, after: [screens], retry: { count: 3, delay: 2s } }
              desk:
                name: Back to the desk
                nodes:
                  - { id: screens, step: display.topology, with: { mode: extend } }
                  - { id: sound, step: audio.setDefault, with: { device: need-desk }, after: [screens], retry: { count: 3, delay: 2s } }
            """) { Needs = [new("tv", LibraryKind.Audio, "TV sound"), new("desk", LibraryKind.Audio, "Desk sound")], Keywords = "television screen display couch" },
        new("tv-app", "Wake the TV and open an app",
            "Wakes an Android TV and starts the app you pick from its list in the step.",
            """
              tv-app:
                name: Start TV
                nodes:
                  - { id: wake, step: android.wake, with: { device: need-tv } }
                  - { id: app, step: android.start, with: { device: need-tv, app: com.google.android.youtube.tv }, after: [wake] }
            """) { Needs = [new("tv", LibraryKind.Android, "Android TV")], Keywords = "television youtube netflix" },
        new("wait-internet", "Say when the internet is back",
            "Checks every minute for up to ten minutes, then tells you either way.",
            """
              wait-internet:
                name: Wait for the internet
                nodes:
                  - { id: net, step: network.internet, retry: { count: 10, delay: 60s }, onFailure: skip }
                  - { id: back, step: notify, with: { text: "The internet is back" }, after: [net] }
                  - { id: still, step: notify, with: { text: "Still no internet after ten minutes" }, after: [{ id: net, when: failure }] }
            """) { Keywords = "network online offline connection" },
        new("site-check", "Check that my sites answer",
            "Asks each address on the list and names the ones that don't answer. Put your own under How often in the step.",
            """
              site-check:
                name: Check my sites
                nodes:
                  - { id: each, step: flow.run, name: Check each address, with: { flow: check-one-site, forEach: ["https://github.com", "https://example.com"], inputs: { address: "{@item}" } }, onFailure: skip }
                  - { id: ok, step: notify, with: { text: "All sites answer", sound: false }, after: [each] }
                  - { id: down, step: notify, with: { text: "No answer from: {each.itemsFailed}" }, after: [{ id: each, when: failure }] }
              check-one-site:
                name: Check one site
                tray: { show: false }
                inputs:
                  address: { kind: text, name: Address, default: "https://example.com" }
                nodes:
                  - { id: reach, step: network.reach, with: { address: "{$address}" } }
            """) { Keywords = "web server nas monitor ping for each" },
        new("break", "Remind me to take a break",
            "Every hour, only while you are using the PC, it shows a message.",
            """
              break:
                name: Take a break
                triggers:
                  - { every: 1h }
                onlyIf:
                  - { step: pc.idle, with: { for: 5m, is: active } }
                nodes:
                  - { id: say, step: notify, with: { text: "Time to stand up for a minute" } }
            """) { Keywords = "schedule hourly health" },
        new("battery-low", "Warn when the battery is low",
            "Looks every 15 minutes and tells you when the PC is on battery and under 25%.",
            """
              battery-low:
                name: Battery is low
                triggers:
                  - { every: 15m }
                onlyIf:
                  - { step: power.source, with: { is: onBattery } }
                  - { step: power.battery, with: { percent: 25, is: below } }
                nodes:
                  - { id: say, step: notify, with: { text: "The battery is low: plug in soon" } }
            """) { Keywords = "laptop charge power schedule" },
        new("disk-space", "Warn when the disk is nearly full",
            "Once a day it checks drive C: and tells you when less than 20 GB is free.",
            """
              disk-space:
                name: Disk is nearly full
                triggers:
                  - { at: "12:00" }
                nodes:
                  - { id: space, step: file.space, with: { drive: "C:", gb: 20 }, onFailure: skip }
                  - { id: say, step: notify, with: { text: "Drive C: has less than 20 GB free" }, after: [{ id: space, when: failure }] }
            """) { Keywords = "drive storage schedule daily" },
        new("welcome", "Say hello when I unlock the PC",
            "On weekday mornings it shows a message when you unlock the PC. Add the steps that start your day.",
            """
              welcome:
                name: Good morning
                triggers:
                  - { on: session.unlock }
                onlyIf:
                  - { step: time.check, with: { days: weekdays, from: "06:00", to: "11:00" } }
                nodes:
                  - { id: say, step: notify, with: { text: "Good morning. It's {@time}", sound: false } }
            """) { Keywords = "event login start day" },
    ];

    /// <summary>The recipes whose title, help or keywords hold every word of <paramref name="query"/>, in the book's order.</summary>
    public static IReadOnlyList<Recipe> Search(string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. All.Where(r => words.All(w => $"{r.Title} {r.Help} {r.Keywords}".Contains(w, StringComparison.CurrentCultureIgnoreCase)))];
    }
}
