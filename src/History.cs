using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BalooAutoShutdown
{
    public enum PowerState { Unknown, On, Off, Asleep }

    public sealed class PowerEvent
    {
        public DateTime Time;
        public string What = "";
        public string Detail = "";
        /// <summary>The PC's state after this event, or Unknown if it doesn't change it.</summary>
        public PowerState After = PowerState.Unknown;
        /// <summary>A shutdown/restart requested by our scheduled task.</summary>
        public bool ByToolkit;
        /// <summary>A shutdown/restart request (event 1074).</summary>
        public bool IsRequest;
    }

    public enum DayVerdict { Ok, Info, Warn, Bad }

    public sealed class HistoryDay
    {
        public DateTime Date;
        public string Scheduled = "";
        public string Result = "";
        public DayVerdict Verdict;
    }

    /// <summary>
    /// Reads Windows' System event log to see whether the scheduled
    /// shutdowns really happened. Uses event IDs and fields, not message
    /// text, so it works on any Windows language.
    /// </summary>
    public static class History
    {
        private const string SystemSid = "S-1-5-18";

        public static List<PowerEvent> ReadEvents(int days)
        {
            long ms = (long)TimeSpan.FromDays(days).TotalMilliseconds;
            string query = "*[System[(EventID=1074 or EventID=6005 or EventID=6006 or EventID=6008 or EventID=41 or EventID=42 or EventID=107)"
                           + " and TimeCreated[timediff(@SystemTime) <= " + ms.ToString(CultureInfo.InvariantCulture) + "]]]";
            var list = new List<PowerEvent>();
            var q = new EventLogQuery("System", PathType.LogName, query);
            using (var reader = new EventLogReader(q))
            {
                for (EventRecord r = reader.ReadEvent(); r != null; r = reader.ReadEvent())
                {
                    using (r)
                    {
                        PowerEvent e = Map(r);
                        if (e != null) list.Add(e);
                    }
                }
            }
            return list.OrderBy(e => e.Time).ToList();
        }

        private static PowerEvent Map(EventRecord r)
        {
            if (!r.TimeCreated.HasValue) return null;
            var e = new PowerEvent { Time = r.TimeCreated.Value };
            string provider = r.ProviderName ?? "";
            bool kernelPower = provider.Equals("Microsoft-Windows-Kernel-Power", StringComparison.OrdinalIgnoreCase);
            bool eventLog = provider.Equals("EventLog", StringComparison.OrdinalIgnoreCase);

            switch (r.Id)
            {
                case 6005:
                    if (!eventLog) return null;
                    e.What = "Windows started";
                    e.After = PowerState.On;
                    return e;
                case 6006:
                    if (!eventLog) return null;
                    e.What = "Windows shut down";
                    e.After = PowerState.Off;
                    return e;
                case 6008:
                    if (!eventLog) return null;
                    e.What = "Previous shutdown was unexpected";
                    e.Detail = "Power cut, crash or power button held";
                    return e;
                case 41:
                    if (!kernelPower) return null;
                    e.What = "Restarted without shutting down cleanly";
                    e.Detail = "Power cut, crash or power button held";
                    return e;
                case 42:
                    if (!kernelPower) return null;
                    e.What = "Went to sleep";
                    e.After = PowerState.Asleep;
                    return e;
                case 107:
                    if (!kernelPower) return null;
                    e.What = "Woke from sleep";
                    e.After = PowerState.On;
                    return e;
                case 1074:
                    // param1 process, param2 computer, param3 reason, param4 code,
                    // param5 type, param6 comment, param7 user
                    string process = Prop(r, 0);
                    string type = Prop(r, 4);
                    string comment = Prop(r, 5);
                    string user = Prop(r, 6);
                    string sid = r.UserId != null ? r.UserId.Value : "";
                    string exe = process;
                    int paren = exe.IndexOf(" (", StringComparison.Ordinal);
                    if (paren > 0) exe = exe.Substring(0, paren);
                    exe = Path.GetFileName(exe.Trim());
                    e.IsRequest = true;
                    e.ByToolkit = exe.Equals("shutdown.exe", StringComparison.OrdinalIgnoreCase) && sid == SystemSid
                                  && !comment.StartsWith("TEST ONLY", StringComparison.OrdinalIgnoreCase);
                    e.What = (e.ByToolkit ? "Scheduled " : "") + (type.Length > 0 ? type : "shutdown") + " requested";
                    e.Detail = "by " + (user.Length > 0 ? user : sid) + " via " + (exe.Length > 0 ? exe : "?")
                               + (comment.Length > 0 ? " - \"" + comment + "\"" : "");
                    return e;
                default:
                    return null;
            }
        }

        private static string Prop(EventRecord r, int i)
        {
            try
            {
                return r.Properties != null && r.Properties.Count > i && r.Properties[i].Value != null
                    ? r.Properties[i].Value.ToString().Trim()
                    : "";
            }
            catch (Exception) { return ""; }
        }

        /// <summary>
        /// One verdict per day, newest first, judged against the current
        /// schedule (the log does not say what the schedule was back then).
        /// </summary>
        public static List<HistoryDay> Summarise(List<PowerEvent> events, AppConfig c, int days, DateTime now)
        {
            var result = new List<HistoryDay>();
            for (int i = 0; i < days; i++)
            {
                DateTime date = now.Date.AddDays(-i);
                var day = new HistoryDay { Date = date };
                string t = c.TimeFor(date);
                TimeSpan ts;
                // The log can't say when a pause was set, so a pause date in the
                // settings only explains a missed day, it never hides one silently
                bool maybePaused = c.PauseUntil.HasValue && date < c.PauseUntil.Value.Date;

                if (!AppConfig.TryParseTime(t, out ts))
                {
                    day.Scheduled = "off";
                    day.Verdict = DayVerdict.Info;
                    PowerEvent req = events.LastOrDefault(e => e.IsRequest && e.Time.Date == date);
                    day.Result = req != null ? "No shutdown planned. Last request " + req.Time.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + req.Detail
                                             : "No shutdown planned";
                    result.Add(day);
                    continue;
                }

                DateTime due = date.Add(ts);
                day.Scheduled = t;
                PowerEvent auto = events.FirstOrDefault(e => e.ByToolkit && e.Time >= due.AddMinutes(-2) && e.Time <= due.AddMinutes(20));
                if (auto != null)
                {
                    int late = (int)Math.Round((auto.Time - due).TotalMinutes);
                    day.Verdict = DayVerdict.Ok;
                    day.Result = "Done at " + auto.Time.ToString("HH:mm", CultureInfo.InvariantCulture) + (late > 1 ? " (" + late + " min late - PC was waking up?)" : "");
                }
                else if (due > now)
                {
                    day.Verdict = DayVerdict.Info;
                    day.Result = "Later today";
                }
                else
                {
                    PowerEvent last = events.LastOrDefault(e => e.After != PowerState.Unknown && e.Time <= due);
                    PowerState state = last != null ? last.After : PowerState.Unknown;
                    if (state == PowerState.Off)
                    {
                        PowerEvent who = events.LastOrDefault(e => e.IsRequest && e.Time <= last.Time && e.Time >= last.Time.AddMinutes(-15));
                        day.Verdict = DayVerdict.Info;
                        day.Result = "PC was already off - shut down at " + last.Time.ToString("HH:mm", CultureInfo.InvariantCulture)
                                     + (last.Time.Date != date ? " on " + last.Time.ToString("ddd d MMM", CultureInfo.CurrentCulture) : "")
                                     + (who != null ? " " + who.Detail : "");
                    }
                    else if (maybePaused && (state == PowerState.On || state == PowerState.Asleep))
                    {
                        day.Verdict = DayVerdict.Info;
                        day.Result = "Not done - shutdowns are paused until " + c.PauseUntil.Value.ToString("ddd d MMM", CultureInfo.CurrentCulture)
                                     + " (if the pause was already set that day)";
                    }
                    else if (state == PowerState.Asleep)
                    {
                        day.Verdict = DayVerdict.Warn;
                        day.Result = "MISSED - PC was asleep and didn't wake. Check that wake timers are allowed in the power plan.";
                    }
                    else if (state == PowerState.On)
                    {
                        day.Verdict = DayVerdict.Bad;
                        day.Result = "MISSED - PC was on but did not shut down. Check the task in Task Scheduler.";
                    }
                    else
                    {
                        day.Verdict = DayVerdict.Info;
                        day.Result = "No records for this day";
                    }
                }
                result.Add(day);
            }
            return result;
        }
    }
}
