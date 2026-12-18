# Baloo's Auto Shutdown Toolkit 6.5 (Windows app)

A Windows app that sets up a PC to shut down (or restart) automatically at set times. It also sets the timezone, connects WiFi and syncs the clock. It replaces the batch scripts (v1-v5) and still reads their `config.ini`.

Coded and maintained by Baloo.

## What's new in 6.5

A cleaner, more modern window. No settings changed; your `config.ini` works as it is.

- **Side menu** instead of the small tabs, on white pages with flat buttons.
- **Compact status strip** at the top. Fixed: it showed "Save  apply" without the **&**.
- **One bottom bar:** the buttons and the settings path together, with no empty band.
- **Shorter Schedule page:** one time and seven day buttons. Click **Different time per day** for the full grid. If your days already have different times, the grid opens by itself.
- **Keyboard:**

  | Keys | Does |
  |---|---|
  | Ctrl+S | Save & apply |
  | F5 | Refresh the status, plus WiFi (or History when that page is open) |
  | Ctrl+1 ... Ctrl+7 | Schedule, Network & Time, Power, Demo laptop, Advanced, History, Activity log |
  | Alt+S / Alt+O / Alt+T / Alt+M | Save & apply / Save only / Test warning / More |

- **Screen readers** (e.g. Narrator) read a name for every box, e.g. "Monday time".
- **Windows high contrast** themes are followed: the app then uses only the theme's colours.

## What's new in 6.4

- **Detailed log for performance and debugging.**
  - Every line has the time to the millisecond and the seconds since the log started.
  - Every setup step and every Windows tool the app runs is timed.
  - The log ends with a performance summary: time per step, the slowest step, memory, handles and CPU time.
  - Each log starts with an environment block: Windows version and build, PC model, domain, account, battery, sleep type, disk space.
  - Errors are logged with their full technical details.
  - Crashes are logged too, even when the window is open.
- **Full detail mode** (Advanced tab, `DEBUG_LOG=1`, or `/debug` on the command line) also logs the task's XML, the WiFi networks in range, every startup item checked and the Windows-tip settings it changes (with their old values), and shows them in the Activity log tab.
- **More > Open this session's log** opens the current log in Notepad, with an up-to-date performance summary.
- **Fixes:**
  - The task runs `shutdown.exe` by its full path.
  - A `%` in the shutdown message no longer gets changed by Task Scheduler.
  - Task Scheduler objects are released straight away.
  - A task that repeats every 2+ days, monthly, or at boot is reported, not shown as daily.
  - The clock check ignores time servers that say they are not in sync.
  - *Turn off Modern Standby* is skipped on laptops whose firmware has no other sleep mode.
  - The *no password on wake* option now explains the risk.

## What's new in 6.3

Fixes from a code review. No settings changed; 6.2 `config.ini` files work as they are.

- **Safer rollout folder.** Export asks whether to include the WiFi password file, and adds a `READ ME FIRST - security.txt`. The install script runs as administrator, so the folder must stay where only you or IT can change it.
- **Domain PCs keep the domain's time.** On a domain-joined PC, clock sync uses the domain's time source and ignores the time server setting. This also undoes the time server that 6.0-6.2 set on those PCs.
- **Demo options reach the right person.** Pop-ups, tips and per-user startup apps change for whoever is signed in at the screen. Before, they changed for whatever admin account was typed into the Windows admin prompt.
- **"Keep" names match whole words.** "Intel" now keeps Intel graphics but no longer protects "McAfee Intelligence" or Lenovo "Intelligent Cooling". The log lists every item kept, and which name kept it.
- **Skip next / Resume** change only the pause. Before, they also saved any unfinished edits on other tabs.
- **No more overlapping actions.** *Remove task* can't run during *Save & apply*, and *Cancel a shutdown* no longer freezes the window.
- **Command line:** new exit code `3` for an unexpected error, with a `crash_*.txt` in the logs folder. Before, a crash gave a random code.
- **config.ini is replaced in one step**, so a power cut while saving can't lose it.

## What's new in 6.2

- **Demo laptop tab:**
  - Turns off apps that start with Windows, and their pop-ups, by name. It comes set up for McAfee and Lenovo Vantage / Welcome / Now.
  - Never touches Fn-key and hotkey utilities, or audio and touchpad drivers.
  - Also offers: turn off Windows tips and "finish setting up" screens, full screen brightness, and no password when waking.
- **Fixed for laptop screens.** On 125-150% display scaling, boxes no longer cut text off. The window fits the screen, and the less-used buttons are under **More**.
- **Fixed:** "Remove task" (and the status at the top) wrongly reported an error when no task existed.

## What's new in 6.1

- **A time for each day.** Each day can have its own time, or no shutdown, e.g. Mon-Thu 21:20, Fri-Sat 22:00, Sun off.
- **Pause until a date,** for holidays, stocktake or late events. There's also a one-click **Skip the next shutdown** link at the top of the window.
- **Restart instead of shut down,** for PCs that must stay on but should restart nightly.
- **History tab.** Checks Windows' own records for the last 14 days: was each scheduled shutdown done, missed, or was the PC already off?
- **Save this PC's WiFi profile** with one click (Network tab). No more `netsh` commands.
- **Export for other PCs.** Makes a folder with the app, your settings, the WiFi profile and a double-click installer.
- **`/status` and `/remove` options** for checking or removing the task from a script or remote tool.

## What's in the release zip

| File | What it is |
|---|---|
| `BalooAutoShutdown.exe` | The app. Asks for administrator rights when it starts. |
| `BalooAutoShutdown.exe.config` | Tells Windows which .NET to use. Keep it next to the `.exe`. |
| `config.ini` | Settings. Your old v4/v5/6.0 `config.ini` works too. |
| `wifi.xml` | *(optional)* WiFi profile to install. Create it with **Save from this PC**. |

Needs Windows 10 or 11. Nothing to install: .NET Framework 4.8 is already part of Windows 10 (1903 and later) and Windows 11.

## Using it

1. Double-click `BalooAutoShutdown.exe`, then click **Yes** at the admin prompt.
2. The top of the window shows the next shutdown, e.g. "Next shutdown: Tonight 21:20". The colour means:
   - green: the shutdown task matches your settings;
   - amber: shutdowns are paused, or the task doesn't match your settings (the window says what differs);
   - red: no shutdown is set up.
3. Change the settings, then click **Save & apply**.

| Tab | What's there |
|---|---|
| Schedule | A time per day, shut down or restart, pause until a date, warning seconds and message, battery rule. |
| Network & Time | WiFi network (with Scan), profile file (**Save from this PC**), timezone, time server. |
| Power | Sleep, display, power plan and Modern Standby options. All off by default. |
| Demo laptop | Startup apps and pop-ups to turn off, Windows tips, brightness, sign-in on wake. All off by default. |
| Advanced | Retry counts, logs folder, sound. |
| History | Last 14 days: what happened at each planned shutdown, plus every power event. |
| Activity log | Each step of this session. |

| Button / link | Does |
|---|---|
| Save & apply | Saves `config.ini`, then sets up this PC: timezone, power, demo options, WiFi, clock, task. |
| Save only | Saves `config.ini` without changing the PC. |
| Test warning | Shows the real warning for about 8 seconds, then cancels it. |
| Skip the next shutdown | Pauses until the day after the next shutdown. |
| Resume shutdowns now | Removes the pause. |
| More | Cancel a shutdown that is counting down; remove the task; export for other PCs; open logs, Task Scheduler, or Apps (to uninstall programs). |

### Demo laptops

On the **Demo laptop** tab:

1. Click **Scan this PC**. Everything that starts with Windows is listed. Items matching your names are shown in bold.
2. Either tick items and click **Turn off ticked** (straight away), or tick **When applying, turn off the matching apps** so **Save & apply**, `/silent` and the deployment installer do it on every PC.

It covers four kinds of item:
- startup apps (registry and Startup folder);
- Store apps that start themselves, such as Lenovo Vantage;
- the vendor's own scheduled tasks;
- app notifications (the pop-ups).

Startup apps are switched off the same way Task Manager's **Startup apps** page does it, so they show there as "Disabled" and can be turned back on. Nothing is uninstalled or deleted.

- **Default names turned off:** McAfee, WebAdvisor, Vantage, LenovoCompanion, Lenovo Now, Lenovo Welcome.
- **Default names always kept:** Hotkey, Utility, Audio, Dolby, Realtek, Synaptics, Elan, Intel, AMD, NVIDIA, Security Health. This protects Fn keys, sound and the touchpad.
- **McAfee's own security service** can't be switched off from outside; McAfee protects itself. To get rid of the trial and its pop-ups completely, uninstall it via **More > Open Apps**.
- **Per-user changes** (pop-ups, Windows tips, some startup apps) apply to the person signed in at the screen, even if the admin prompt used a different account. The log names that person. If nobody is signed in (e.g. a deployment tool running as SYSTEM at night), these changes are skipped and the log says so.

### Reading the log

Logs are in the `logs` folder: one `log_yyyyMMdd_HHmmss.txt` per run or window session. More > **Open this session's log** opens the current one.

```
[21:05:02.114 +  0.412s] ======  Setup started on SHOP-PC-07 (...)
[21:05:02.390 +  0.688s]          Environment:
                                    windows  Windows 11 Pro 24H2 (build 26100.2605, Professional)
                                    computer SHOP-PC-07 | LENOVO 21K... | 16.0 GB RAM, 8 CPU threads | workgroup WORKGROUP
                                    power    Online power, battery 87% (High) | sleep: Modern Standby, hibernate off
[21:05:09.871 +  8.169s] [OK]     Connected to C-Wifi@WP
[21:05:09.872 +  8.170s]          WiFi connected after 6.2 s (attempt 1)
[21:05:09.873 +  8.171s]          time: WiFi 6.9 s
...
                                  Performance - setup:
                                    Timezone                       12 ms
                                    WiFi                          6.9 s
                                    Clock sync                   4210 ms
                                    slowest: WiFi
                                    memory now 38.2 MB, peak 41.0 MB ...
```

(Example only; your PC's lines will differ.) The number after `+` is seconds since the log started, so a jump between two lines shows where the time went. Lines with `time:` give exact step times.

Turn on **Full detail log** (Advanced tab) before reproducing a problem, then send that log file.

### Reading the History tab

| Result | Meaning |
|---|---|
| **Done at 21:20** (green) | The scheduled task shut the PC down. |
| **PC was already off** | Someone shut it down earlier. Shows when and who. |
| **MISSED - PC was on** (red) | The PC was running but didn't shut down. Check the task. |
| **MISSED - PC was asleep** (amber) | The PC didn't wake up for the shutdown. Allow wake timers in the power plan (Power Options > Sleep > Allow wake timers). |

The History tab judges each day against the **current** schedule, because Windows doesn't record what the schedule was on earlier days.

## Setting up many PCs

1. Set everything up on one PC. On the Network tab, click **Save from this PC** to create `wifi.xml`.
2. Click **Export for other PCs...** and choose a folder, e.g. on a USB stick.
3. On each PC, double-click **`Install on this PC.cmd`** in that folder. It asks for admin rights, applies the settings with no window, and shows the result.
4. To check a PC later, double-click **`Check status.cmd`**.

**Keep the folder safe.** `Install on this PC.cmd` runs the program next to it as administrator. Anyone who can change files in the folder can run anything on every PC you install it on. Use your own USB stick, or a share only IT can write to, never a folder store staff can save into. On a share, run it from the `\\server\share` path, not a mapped drive letter: mapped drives don't exist in the elevated session after the admin prompt. If you included `wifi.xml`, it holds the WiFi password in plain text: delete the folder when you're done.

### Command line

```
BalooAutoShutdown.exe /silent
```

```
BalooAutoShutdown.exe /status
```

```
BalooAutoShutdown.exe /remove
```

| Option | Does | Exit code |
|---|---|---|
| `/silent` | Applies `config.ini`, no window | `0` scheduled, `1` not scheduled, `2` config missing or invalid |
| `/status` | Prints the task's state | `0` scheduled as `config.ini` says, `1` not |
| `/remove` | Deletes the task | `0` |

Add `/debug` to any of them (or start the window with it) for the full detail log, whatever `config.ini` says.

All options return `3` on an unexpected error (details in `logs\crash_*.txt`) and `5` if not run as administrator. When typing these in a Command Prompt, put `start /wait` in front to get the exit code in `%errorlevel%`. Deployment tools (Intune, PDQ, etc.) wait for the app by themselves.

## config.ini schedule keys (new in 6.1)

```
SCHEDULE_MON=21:20
SCHEDULE_TUE=21:20
SCHEDULE_WED=21:20
SCHEDULE_THU=21:20
SCHEDULE_FRI=22:00
SCHEDULE_SAT=22:00
SCHEDULE_SUN=
SHUTDOWN_ACTION=shutdown
PAUSE_UNTIL=
```

- A blank day (or `off`) means no shutdown that day.
- `SHUTDOWN_ACTION` is `shutdown` or `restart`.
- `PAUSE_UNTIL` is a date like `2026-12-27`, or blank.
- Older files with `SHUTDOWN_TIME` and `SKIP_WEEKENDS` are converted automatically when the app saves.
- A file saved by 6.1 no longer works with the batch versions (v4/v5).

## What it does to the PC

| Step | How |
|---|---|
| Demo laptop (all off by default) | Task Manager's startup switch, Store-app startup state, Task Scheduler, notification settings, Windows tip settings, `powercfg` |
| Timezone | `tzutil` |
| Power (all off by default) | `powercfg`, plus one registry value for Modern Standby |
| WiFi | Windows WiFi API: installs the profile, connects, checks the network name. Works on any Windows language. |
| Clock | Sets Windows Time to start automatically, sets the time server (domain PCs: the domain's time source), resyncs, then checks the clock against the time server. |
| Task | Task Scheduler. Runs as SYSTEM and wakes the PC. One trigger per time, on the days that use it. A pause is done by starting the triggers on the pause date. Missed shutdowns are not caught up the next morning. |
| Logs | `logs\log_yyyyMMdd_HHmmss.txt`. Old ones are deleted after the set number of days. |

## Known limits

- **Not code-signed.** Windows SmartScreen may show "Windows protected your PC" the first time (click *More info*, then *Run anyway*). Some antivirus tools may flag an unsigned app that schedules shutdowns. A code-signing certificate fixes both.
- **WiFi names on Windows 11 24H2 and newer:** apps can only see them if Location services are on. If they're off, the app says so.
- **Domain-joined PCs:** the time server setting is ignored; the domain's time source is always used.
- **One copy per PC.** The app keeps one scheduled task per PC. When it sets up, skips, resumes or removes the task, it also deletes any other task it made, so a renamed task never keeps running under its old name. A second copy with a different task name (for example, a weekly restart next to a nightly shutdown) would have its task deleted.

## Building from source

The source is in `src/`. It's a .NET Framework 4.8 WinForms project with no third-party libraries.

- **Visual Studio 2022:** open `src/BalooAutoShutdown.csproj` and build in Release.
- **Command line** (Windows, macOS or Linux with the .NET 8 SDK): run `dotnet build -c Release` in `src/`.

The `.exe` is in `src/bin/Release/net48/`.

**Publishing a release:** on GitHub, open **Releases**, click **Draft a new release**, type a new tag such as `v6.5.0` on `main`, and click **Publish**. The build workflow attaches `BalooAutoShutdown.zip` to it a few minutes later.

| Source file | Contents |
|---|---|
| `Program.cs` | Start-up, admin check, `/silent` `/status` `/remove` |
| `MainForm.cs` | The window |
| `AppConfig.cs` | Reading, checking and saving `config.ini`; the per-day schedule |
| `SetupRunner.cs` | The setup steps, and the clock check |
| `ShutdownTask.cs` | Creating, reading and comparing the scheduled task |
| `History.cs` | Reading Windows' event log and judging each day |
| `Wifi.cs` | Windows WiFi API, including profile export |
| `Deploy.cs` | The "Export for other PCs" folder and its scripts |
| `Startup.cs` | Finding and switching startup apps, Store-app startup, vendor tasks, notifications |
| `DemoTweaks.cs` | Demo laptop settings: tips, brightness, sign-in on wake |
| `Logger.cs` | Log files, and running Windows tools |
