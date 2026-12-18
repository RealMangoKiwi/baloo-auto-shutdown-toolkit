using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BalooAutoShutdown
{
    /// <summary>
    /// All settings. Stored in config.ini next to the .exe. Files from the
    /// batch versions (v4/v5) and app 6.0 still load.
    /// </summary>
    public sealed class AppConfig
    {
        public static readonly string[] DayKeys = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };
        public static readonly string[] DayNames = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
        public static readonly string[] DayShort = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

        // [NETWORK]
        public string WifiName = "";
        public string WifiXmlFile = "wifi.xml";
        // [SCHEDULE]
        /// <summary>Shutdown time per day, Monday first. "" = no shutdown that day.</summary>
        public string[] DayTimes = { "21:20", "21:20", "21:20", "21:20", "21:20", "21:20", "21:20" };
        public bool Restart = false;
        /// <summary>No shutdowns before this date (holidays, stocktake). Null = not paused.</summary>
        public DateTime? PauseUntil;
        public string TaskName = "Auto Shutdown";
        public string ShutdownMessage = "Scheduled shutdown by Baloo Toolkit. Save your work now.";
        public int ShutdownDelay = 60;
        public bool BatteryCheck = false;
        // [TIME]
        public string TimeZoneId = "Singapore Standard Time";
        public bool SyncTime = true;
        public string TimeServer = "time.windows.com";
        public int SyncRetries = 3;
        // [RETRY]
        public int MaxWifiRetry = 3;
        public int WifiTimeout = 10;
        // [LOGS]
        public string LogsFolder = "logs";
        public int KeepLogsDays = 30;
        /// <summary>Full detail in the log (task XML, WiFi networks, every startup item...) and in the Activity log tab.</summary>
        public bool DebugLog = false;
        // [FEATURES]
        public bool PlaySound = true;
        // [POWER]
        public bool DisableSleep = false;
        public bool DisableDisplayOff = false;
        public bool HighPerformancePlan = false;
        public bool DisableModernStandby = false;

        // [DEMO] - for demo laptops on the shop floor
        public bool DemoDisableStartup = false;
        public string DemoStartupMatch = DefaultStartupMatch;
        public string DemoStartupKeep = DefaultStartupKeep;
        public bool DemoQuietWindows = false;
        public bool DemoMaxBrightness = false;
        public bool DemoNoSignInOnWake = false;

        public const string DefaultStartupMatch = "McAfee, WebAdvisor, Vantage, LenovoCompanion, Lenovo Now, LenovoNow, Lenovo Welcome, LenovoWelcome";
        public const string DefaultStartupKeep = "Hotkey, Utility, Audio, Dolby, Realtek, Synaptics, Elan, Intel, AMD, NVIDIA, Security Health";

        /// <summary>Problems found while reading the file (bad values, unknown keys).</summary>
        public readonly List<string> LoadProblems = new List<string>();

        // Keys only the batch versions used. Accepted so old files load cleanly.
        private static readonly string[] IgnoredKeys = { "SHOW_NOTIFICATION", "SHOW_MENU", "OPEN_SCHEDULER" };

        // Old one-time-for-all-days keys (v4, v5, app 6.0)
        private string _legacyTime;
        private bool? _legacyWeekdays;
        private bool _sawDayKey;

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string DefaultPath
        {
            get { return Path.Combine(BaseDir, "config.ini"); }
        }

        public string LogsDir
        {
            get { return ResolvePath(string.IsNullOrWhiteSpace(LogsFolder) ? "logs" : LogsFolder); }
        }

        public string WifiXmlPath
        {
            get { return string.IsNullOrWhiteSpace(WifiXmlFile) ? "" : ResolvePath(WifiXmlFile); }
        }

        public string ActionWord
        {
            get { return Restart ? "restart" : "shutdown"; }
        }

        public string ScheduleText
        {
            get { return FormatSchedule(DayTimes); }
        }

        /// <summary>True when a pause date is set and still in the future.</summary>
        public bool IsPaused
        {
            get { return PauseUntil.HasValue && PauseUntil.Value.Date > DateTime.Today; }
        }

        private static string ResolvePath(string p)
        {
            return Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(BaseDir, p));
        }

        /// <summary>Monday = 0 ... Sunday = 6.</summary>
        public static int DayIndex(DateTime d)
        {
            return ((int)d.DayOfWeek + 6) % 7;
        }

        public string TimeFor(DateTime date)
        {
            return DayTimes[DayIndex(date)] ?? "";
        }

        /// <summary>"Mon-Fri 21:20, Sat 22:00, Sun off"</summary>
        public static string FormatSchedule(string[] times)
        {
            if (times.All(string.IsNullOrEmpty)) return "no days";
            if (times.All(t => t == times[0])) return "every day at " + times[0];
            var parts = new List<string>();
            int i = 0;
            while (i < 7)
            {
                int j = i;
                while (j + 1 < 7 && (times[j + 1] ?? "") == (times[i] ?? "")) j++;
                string days = i == j ? DayShort[i] : DayShort[i] + "-" + DayShort[j];
                parts.Add(days + " " + (string.IsNullOrEmpty(times[i]) ? "off" : times[i]));
                i = j + 1;
            }
            return string.Join(", ", parts);
        }

        /// <summary>Distinct times, each with the days (Mon=0) that use it.</summary>
        public SortedDictionary<string, List<int>> TimeGroups()
        {
            var g = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
            for (int d = 0; d < 7; d++)
            {
                string t = DayTimes[d];
                if (string.IsNullOrEmpty(t)) continue;
                List<int> list;
                if (!g.TryGetValue(t, out list)) { list = new List<int>(); g[t] = list; }
                list.Add(d);
            }
            return g;
        }

        /// <summary>The one time shared by every day that has one; "" if no day has one; null if they differ.</summary>
        public static string CommonTime(string[] dayTimes)
        {
            var set = dayTimes.Where(t => !string.IsNullOrEmpty(t)).Select(NormaliseTime).Distinct().ToList();
            return set.Count == 0 ? "" : set.Count == 1 ? set[0] : null;
        }

        /// <summary>Next scheduled shutdown after 'from', taking the pause into account.</summary>
        public DateTime? NextShutdown(DateTime from)
        {
            for (int i = 0; i <= 400; i++)
            {
                DateTime date = from.Date.AddDays(i);
                if (PauseUntil.HasValue && date < PauseUntil.Value.Date) continue;
                TimeSpan t;
                if (!TryParseTime(TimeFor(date), out t)) continue;
                DateTime when = date.Add(t);
                if (when > from) return when;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Loading
        // ------------------------------------------------------------------

        public static AppConfig Load(string path)
        {
            var c = new AppConfig();
            if (!File.Exists(path)) return c;

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    c.LoadProblems.Add("Line ignored (no '='): " + line);
                    continue;
                }
                string key = line.Substring(0, eq).Trim().ToUpperInvariant();
                string val = line.Substring(eq + 1).Trim().Replace("\"", "");
                c.Apply(key, val);
            }

            // Old files have one time for all days (+ optional weekdays-only)
            if (!c._sawDayKey && (c._legacyTime != null || c._legacyWeekdays.HasValue))
            {
                string t = NormaliseTime(c._legacyTime ?? "21:20");
                bool weekdays = c._legacyWeekdays ?? false;
                for (int d = 0; d < 7; d++) c.DayTimes[d] = weekdays && d >= 5 ? "" : t;
            }
            for (int d = 0; d < 7; d++) c.DayTimes[d] = NormaliseTime(c.DayTimes[d] ?? "");
            return c;
        }

        private void Apply(string key, string v)
        {
            if (key.StartsWith("SCHEDULE_", StringComparison.Ordinal))
            {
                int d = Array.IndexOf(DayKeys, key.Substring(9));
                if (d >= 0)
                {
                    string low = v.ToLowerInvariant();
                    DayTimes[d] = low == "off" || low == "-" ? "" : v;
                    _sawDayKey = true;
                    return;
                }
            }
            switch (key)
            {
                case "WIFI_NAME": WifiName = v; break;
                case "WIFI_XML_FILE": WifiXmlFile = v; break;
                case "SHUTDOWN_TIME": _legacyTime = v; break;
                case "SKIP_WEEKENDS": _legacyWeekdays = Flag(key, v, false); break;
                case "SHUTDOWN_ACTION":
                    if (v.Equals("restart", StringComparison.OrdinalIgnoreCase)) Restart = true;
                    else if (v.Equals("shutdown", StringComparison.OrdinalIgnoreCase)) Restart = false;
                    else LoadProblems.Add("SHUTDOWN_ACTION must be shutdown or restart (was '" + v + "') - using shutdown");
                    break;
                case "PAUSE_UNTIL":
                    if (v.Length == 0) { PauseUntil = null; break; }
                    DateTime p;
                    if (DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out p)) PauseUntil = p;
                    else LoadProblems.Add("PAUSE_UNTIL must be a date like 2026-12-31 (was '" + v + "') - ignored");
                    break;
                case "TASK_NAME": TaskName = v; break;
                case "SHUTDOWN_MESSAGE": ShutdownMessage = v; break;
                case "SHUTDOWN_DELAY": ShutdownDelay = Num(key, v, ShutdownDelay); break;
                case "BATTERY_CHECK": BatteryCheck = Flag(key, v, BatteryCheck); break;
                case "TIMEZONE": TimeZoneId = v; break;
                case "SYNC_TIME": SyncTime = Flag(key, v, SyncTime); break;
                case "TIME_SERVER": TimeServer = v; break;
                case "SYNC_RETRIES": SyncRetries = Num(key, v, SyncRetries); break;
                case "MAX_WIFI_RETRY": MaxWifiRetry = Num(key, v, MaxWifiRetry); break;
                case "WIFI_TIMEOUT": WifiTimeout = Num(key, v, WifiTimeout); break;
                case "LOGS_FOLDER": LogsFolder = v; break;
                case "KEEP_LOGS_DAYS": KeepLogsDays = Num(key, v, KeepLogsDays); break;
                case "DEBUG_LOG": DebugLog = Flag(key, v, DebugLog); break;
                case "PLAY_SOUND": PlaySound = Flag(key, v, PlaySound); break;
                case "DISABLE_SLEEP": DisableSleep = Flag(key, v, DisableSleep); break;
                case "DISABLE_DISPLAY_OFF": DisableDisplayOff = Flag(key, v, DisableDisplayOff); break;
                case "HIGH_PERFORMANCE_PLAN": HighPerformancePlan = Flag(key, v, HighPerformancePlan); break;
                case "DISABLE_MODERN_STANDBY": DisableModernStandby = Flag(key, v, DisableModernStandby); break;
                case "DEMO_DISABLE_STARTUP": DemoDisableStartup = Flag(key, v, DemoDisableStartup); break;
                case "DEMO_STARTUP_MATCH": DemoStartupMatch = v; break;
                case "DEMO_STARTUP_KEEP": DemoStartupKeep = v; break;
                case "DEMO_QUIET_WINDOWS": DemoQuietWindows = Flag(key, v, DemoQuietWindows); break;
                case "DEMO_MAX_BRIGHTNESS": DemoMaxBrightness = Flag(key, v, DemoMaxBrightness); break;
                case "DEMO_NO_SIGNIN_ON_WAKE": DemoNoSignInOnWake = Flag(key, v, DemoNoSignInOnWake); break;
                default:
                    if (Array.IndexOf(IgnoredKeys, key) < 0)
                        LoadProblems.Add("Unknown setting ignored (typo?): " + key);
                    break;
            }
        }

        private bool Flag(string key, string v, bool fallback)
        {
            if (v == "1") return true;
            if (v == "0") return false;
            LoadProblems.Add(key + " must be 0 or 1 (was '" + v + "') - using " + (fallback ? "1" : "0"));
            return fallback;
        }

        private int Num(string key, string v, int fallback)
        {
            int n;
            if (int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
            LoadProblems.Add(key + " must be a whole number (was '" + v + "') - using " + fallback);
            return fallback;
        }

        // ------------------------------------------------------------------
        // Validation
        // ------------------------------------------------------------------

        public static bool TryParseTime(string s, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string[] parts = s.Trim().Split(':');
            if (parts.Length != 2) return false;
            int h, m;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out h)) return false;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
            if (parts[1].Length != 2 || h > 23 || m > 59) return false;
            t = new TimeSpan(h, m, 0);
            return true;
        }

        public static string NormaliseTime(string s)
        {
            TimeSpan t;
            return TryParseTime(s, out t) ? t.ToString(@"hh\:mm", CultureInfo.InvariantCulture) : (s ?? "").Trim();
        }

        /// <summary>Returns a list of problems; empty means the settings can be applied.</summary>
        public List<string> Validate()
        {
            var e = new List<string>();
            TimeSpan t;
            for (int d = 0; d < 7; d++)
            {
                if (!string.IsNullOrEmpty(DayTimes[d]) && !TryParseTime(DayTimes[d], out t))
                    e.Add(DayNames[d] + ": time '" + DayTimes[d] + "' must be HH:MM in 24-hour time, e.g. 21:20.");
            }
            if (DayTimes.All(string.IsNullOrEmpty))
                e.Add("Pick at least one day to shut down on (or use 'Remove task' to stop automatic shutdowns).");
            if (string.IsNullOrWhiteSpace(TaskName))
                e.Add("Task name must not be blank.");
            else if (TaskName.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                e.Add("Task name cannot contain \\ / : * ? \" < > |");
            if (ShutdownDelay < 0 || ShutdownDelay > 600) e.Add("Warning time must be 0-600 seconds.");
            if (SyncRetries < 1 || SyncRetries > 20) e.Add("Clock sync attempts must be 1-20.");
            if (MaxWifiRetry < 1 || MaxWifiRetry > 20) e.Add("WiFi attempts must be 1-20.");
            if (WifiTimeout < 1 || WifiTimeout > 120) e.Add("WiFi wait must be 1-120 seconds.");
            if (KeepLogsDays < 0 || KeepLogsDays > 3650) e.Add("Keep logs must be 0-3650 days.");
            if ((ShutdownMessage ?? "").Length > 500) e.Add("Shutdown message must be 500 characters or fewer.");
            if (PauseUntil.HasValue && PauseUntil.Value.Date > DateTime.Today.AddYears(1))
                e.Add("Pause date must be within a year.");
            if (!string.IsNullOrWhiteSpace(TimeZoneId))
            {
                try { TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId); }
                catch (Exception) { e.Add("Timezone '" + TimeZoneId + "' is not known to this PC."); }
            }
            return e;
        }

        // ------------------------------------------------------------------
        // Saving
        // ------------------------------------------------------------------

        public void Save(string path)
        {
            var sb = new StringBuilder();
            Action<string> L = s => sb.Append(s).Append("\r\n");
            Func<bool, string> F = b => b ? "1" : "0";
            Func<int, string> N = n => n.ToString(CultureInfo.InvariantCulture);

            L("; ============================================");
            L("; Baloo's Auto Shutdown Toolkit - config.ini");
            L("; ============================================");
            L("; Saved by the app. You can also edit it in Notepad.");
            L("; Format: KEY=value (no quotes). Lines starting with ; are comments.");
            L("");
            L("[NETWORK]");
            L("; WiFi network name (SSID). Blank = skip WiFi.");
            L("WIFI_NAME=" + Clean(WifiName));
            L("; WiFi profile to import if missing (next to the app, or a full path). Blank = skip.");
            L("WIFI_XML_FILE=" + Clean(WifiXmlFile));
            L("");
            L("[SCHEDULE]");
            L("; Shutdown time per day, 24-hour HH:MM. Blank = no shutdown that day.");
            for (int d = 0; d < 7; d++) L("SCHEDULE_" + DayKeys[d] + "=" + Clean(DayTimes[d]));
            L("; shutdown or restart");
            L("SHUTDOWN_ACTION=" + (Restart ? "restart" : "shutdown"));
            L("; No shutdowns before this date, e.g. 2026-12-27 (holidays). Blank = not paused.");
            L("PAUSE_UNTIL=" + (PauseUntil.HasValue ? PauseUntil.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""));
            L("TASK_NAME=" + Clean(TaskName));
            L("SHUTDOWN_MESSAGE=" + Clean(ShutdownMessage));
            L("; Seconds of warning before shutdown (0-600)");
            L("SHUTDOWN_DELAY=" + N(ShutdownDelay));
            L("; 1 = do not shut down a laptop running on battery");
            L("BATTERY_CHECK=" + F(BatteryCheck));
            L("");
            L("[TIME]");
            L("TIMEZONE=" + Clean(TimeZoneId));
            L("SYNC_TIME=" + F(SyncTime));
            L("; Ignored on domain-joined PCs (they use the domain's time source)");
            L("TIME_SERVER=" + Clean(TimeServer));
            L("SYNC_RETRIES=" + N(SyncRetries));
            L("");
            L("[RETRY]");
            L("MAX_WIFI_RETRY=" + N(MaxWifiRetry));
            L("WIFI_TIMEOUT=" + N(WifiTimeout));
            L("");
            L("[LOGS]");
            L("LOGS_FOLDER=" + Clean(LogsFolder));
            L("; 0 = keep forever");
            L("KEEP_LOGS_DAYS=" + N(KeepLogsDays));
            L("; 1 = full detail for troubleshooting (timings are always logged)");
            L("DEBUG_LOG=" + F(DebugLog));
            L("");
            L("[FEATURES]");
            L("PLAY_SOUND=" + F(PlaySound));
            L("");
            L("[POWER]");
            L("; All off by default. Each one changes the PC's power settings.");
            L("DISABLE_SLEEP=" + F(DisableSleep));
            L("DISABLE_DISPLAY_OFF=" + F(DisableDisplayOff));
            L("HIGH_PERFORMANCE_PLAN=" + F(HighPerformancePlan));
            L("; Registry change, needs a restart. Use with care.");
            L("DISABLE_MODERN_STANDBY=" + F(DisableModernStandby));
            L("");
            L("[DEMO]");
            L("; For demo laptops. All off by default.");
            L("; 1 = turn off startup apps, Store-app startup, vendor scheduled tasks and");
            L(";     notifications whose name contains one of DEMO_STARTUP_MATCH,");
            L(";     except those containing one of DEMO_STARTUP_KEEP. Reversible in Task Manager.");
            L("DEMO_DISABLE_STARTUP=" + F(DemoDisableStartup));
            L("DEMO_STARTUP_MATCH=" + Clean(DemoStartupMatch));
            L("DEMO_STARTUP_KEEP=" + Clean(DemoStartupKeep));
            L("; 1 = no Windows tips, suggestions, welcome or 'finish setting up' screens");
            L("DEMO_QUIET_WINDOWS=" + F(DemoQuietWindows));
            L("; 1 = screen brightness 100% and no auto-dimming when plugged in");
            L("DEMO_MAX_BRIGHTNESS=" + F(DemoMaxBrightness));
            L("; 1 = no password when the laptop wakes from sleep");
            L("DEMO_NO_SIGNIN_ON_WAKE=" + F(DemoNoSignInOnWake));

            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            // Replace swaps the files in one step, so a crash or power cut
            // never leaves the folder without a config.ini
            if (File.Exists(path)) File.Replace(tmp, path, null, true);
            else File.Move(tmp, path);
        }

        private static string Clean(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\"", "").Trim();
        }

        public IEnumerable<string> Describe()
        {
            yield return "WIFI_NAME=" + WifiName + "  WIFI_XML=" + WifiXmlPath;
            yield return "SCHEDULE=" + ScheduleText + " (" + ActionWord + "), warning " + ShutdownDelay + "s, battery check " + BatteryCheck
                         + ", paused until " + (PauseUntil.HasValue ? PauseUntil.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "-")
                         + ", task '" + TaskName + "'";
            yield return "TIMEZONE=" + TimeZoneId + "  SYNC=" + SyncTime + " via '" + TimeServer + "' x" + SyncRetries;
            yield return "WIFI retries=" + MaxWifiRetry + " wait=" + WifiTimeout + "s  LOGS=" + LogsDir + " keep " + KeepLogsDays + "d debug=" + DebugLog;
            yield return "DEMO startupOff=" + DemoDisableStartup + " match='" + DemoStartupMatch + "' keep='" + DemoStartupKeep
                         + "' quiet=" + DemoQuietWindows + " brightness=" + DemoMaxBrightness + " noSignIn=" + DemoNoSignInOnWake;
            yield return "POWER sleepOff=" + DisableSleep + " displayOn=" + DisableDisplayOff + " highPerf=" + HighPerformancePlan + " modernStandbyOff=" + DisableModernStandby;
        }
    }
}
