using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace BalooAutoShutdown
{
    public sealed class TaskStatusInfo
    {
        public bool Exists;
        public bool Enabled;
        public string State = "";
        public DateTime? NextRun;
        public DateTime? LastRun;
        public int LastResult;
        /// <summary>Time per day as the task has it, Monday first; "" = not that day.</summary>
        public string[] DayTimes = { "", "", "", "", "", "", "" };
        /// <summary>Earliest start date of the triggers (later than today = paused).</summary>
        public DateTime? StartsOn;
        public bool Restart;
        public int Delay = -1;
        public string Command = "";
        public bool WakeToRun;
        public bool SkipOnBattery;
        /// <summary>Set when the task has a schedule this app doesn't make (e.g. every 2 days); then it can't be shown as day times.</summary>
        public string Unusual;
        public string Error;
    }

    /// <summary>
    /// Creates, reads and deletes the shutdown task through the Task
    /// Scheduler COM API (built into Windows, no extra libraries).
    /// The task is defined as XML so every setting is set in one step.
    /// </summary>
    public static class ShutdownTask
    {
        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        private const int TASK_CREATE_OR_UPDATE = 6;
        private const int TASK_LOGON_SERVICE_ACCOUNT = 5;
        private const int HRESULT_FILE_NOT_FOUND = unchecked((int)0x80070002);
        /// <summary>
        /// "No such task". .NET turns this COM error into a FileNotFoundException,
        /// not a COMException, so check the error code on any exception.
        /// </summary>
        internal static bool IsNotFound(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
                if (e.HResult == HRESULT_FILE_NOT_FOUND || e is System.IO.FileNotFoundException) return true;
            return false;
        }

        private static readonly string[] XmlDays = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

        public static string BuildArguments(AppConfig c)
        {
            // Task Scheduler expands %NAME% in the arguments, so a plain % would
            // change the message. U+FF05 (fullwidth percent) looks the same.
            string msg = (c.ShutdownMessage ?? "").Replace("\"", "").Replace('%', '\uFF05').Trim();
            if (msg.Length == 0) msg = "Scheduled shutdown";
            return string.Format(CultureInfo.InvariantCulture, "{0} /f /t {1} /c \"{2}\"", c.Restart ? "/r" : "/s", c.ShutdownDelay, msg);
        }

        public static string BuildXml(AppConfig c)
        {
            // A pause is done by starting the triggers on a later date:
            // Task Scheduler does nothing before a trigger's start date.
            DateTime startDate = c.IsPaused ? c.PauseUntil.Value.Date : DateTime.Today;

            // One weekly trigger per distinct time, listing the days that use it
            var triggers = new XElement(Ns + "Triggers");
            foreach (KeyValuePair<string, List<int>> g in c.TimeGroups())
            {
                TimeSpan t;
                AppConfig.TryParseTime(g.Key, out t);
                triggers.Add(new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", startDate.Add(t).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByWeek",
                        new XElement(Ns + "DaysOfWeek", g.Value.Select(d => new XElement(Ns + XmlDays[d]))),
                        new XElement(Ns + "WeeksInterval", "1"))));
            }

            var doc = new XElement(Ns + "Task",
                new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Author", Author),
                    new XElement(Ns + "Description", (c.Restart ? "Restarts" : "Shuts down") + " this PC: " + c.ScheduleText + ". Managed by Baloo's Auto Shutdown Toolkit.")),
                triggers,
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", "S-1-5-18"),          // SYSTEM
                        new XElement(Ns + "RunLevel", "HighestAvailable"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", c.BatteryCheck ? "true" : "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "AllowHardTerminate", "true"),
                    // false on purpose: a missed shutdown must not run the next morning
                    new XElement(Ns + "StartWhenAvailable", "false"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "true"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT10M"),
                    new XElement(Ns + "Priority", "7")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        // Full path: the task runs as SYSTEM, don't depend on its PATH
                        new XElement(Ns + "Command", ShutdownExe),
                        new XElement(Ns + "Arguments", BuildArguments(c)))));

            return doc.ToString();
        }

        /// <summary>True if shutdown.exe args ask for a restart; the /c message is not searched.</summary>
        public static bool IsRestart(string args)
        {
            int ci = args.IndexOf(" /c ", StringComparison.OrdinalIgnoreCase);
            string head = ci >= 0 ? args.Substring(0, ci) : args;
            return (" " + head + " ").IndexOf(" /r ", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public const string ShutdownExe = @"%SystemRoot%\System32\shutdown.exe";

        private static dynamic Connect()
        {
            Type t = Type.GetTypeFromProgID("Schedule.Service", true);
            dynamic svc = Activator.CreateInstance(t);
            try { svc.Connect(); }
            catch (Exception) { Release(svc); throw; }
            return svc;
        }

        /// <summary>
        /// Frees a Task Scheduler COM object now instead of whenever the garbage
        /// collector runs. Without it every status refresh left objects (and an
        /// RPC connection to the Task Scheduler service) open.
        /// </summary>
        internal static void Release(object o)
        {
            try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); }
            catch (Exception) { }
        }

        /// <summary>Marks tasks this toolkit made, so a renamed task can be found and removed.</summary>
        public const string Author = "Baloo's Auto Shutdown Toolkit";

        /// <summary>Names of tasks by this toolkit other than 'keep', from (name, author) pairs.</summary>
        public static List<string> StaleTasks(IEnumerable<KeyValuePair<string, string>> tasks, string keep)
        {
            return tasks.Where(t => t.Value == Author && !string.Equals(t.Key, keep, StringComparison.OrdinalIgnoreCase))
                        .Select(t => t.Key).ToList();
        }

        /// <summary>Deletes this toolkit's tasks in the root folder except 'keep' (left behind by a task rename). Returns their names.</summary>
        public static List<string> DeleteOthers(string keep)
        {
            var found = new List<KeyValuePair<string, string>>();
            dynamic svc = null, folder = null, tasks = null;
            try
            {
                svc = Connect();
                folder = svc.GetFolder("\\");
                tasks = folder.GetTasks(1);   // TASK_ENUM_HIDDEN
                foreach (dynamic t in tasks)
                {
                    try
                    {
                        XDocument x = XDocument.Parse((string)t.Xml);
                        XElement a = x.Descendants(x.Root.Name.Namespace + "Author").FirstOrDefault();
                        found.Add(new KeyValuePair<string, string>((string)t.Name, a != null ? a.Value : ""));
                    }
                    catch (Exception) { }   // a task we can't read is not ours to delete
                    finally { Release(t); }
                }
            }
            finally { Release(tasks); Release(folder); Release(svc); }
            List<string> stale = StaleTasks(found, keep);
            foreach (string name in stale) Delete(name);
            return stale;
        }

        public static void Register(AppConfig c)
        {
            dynamic svc = null, folder = null, task = null;
            try
            {
                svc = Connect();
                folder = svc.GetFolder("\\");
                task = folder.RegisterTask(c.TaskName, BuildXml(c), TASK_CREATE_OR_UPDATE, "SYSTEM", null, TASK_LOGON_SERVICE_ACCOUNT);
            }
            finally { Release(task); Release(folder); Release(svc); }
        }

        /// <summary>Returns false if there was no such task.</summary>
        public static bool Delete(string taskName)
        {
            dynamic svc = null, folder = null;
            try
            {
                svc = Connect();
                folder = svc.GetFolder("\\");
                folder.DeleteTask(taskName, 0);
                return true;
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                return false;
            }
            finally { Release(folder); Release(svc); }
        }

        public static TaskStatusInfo GetStatus(string taskName)
        {
            var s = new TaskStatusInfo();
            dynamic svc = null, folder = null, task = null;
            try
            {
                svc = Connect();
                folder = svc.GetFolder("\\");
                try
                {
                    task = folder.GetTask(taskName);
                }
                catch (Exception ex) when (IsNotFound(ex))
                {
                    return s;
                }

                s.Exists = true;
                s.Enabled = (bool)task.Enabled;
                int state = (int)task.State;
                string[] names = { "Unknown", "Disabled", "Queued", "Ready", "Running" };
                s.State = state >= 0 && state < names.Length ? names[state] : state.ToString(CultureInfo.InvariantCulture);
                s.NextRun = RealDate((DateTime)task.NextRunTime);
                s.LastRun = RealDate((DateTime)task.LastRunTime);
                s.LastResult = (int)task.LastTaskResult;

                XDocument x = XDocument.Parse((string)task.Xml);
                XNamespace ns = x.Root.Name.Namespace;
                ReadTriggers(x, ns, s);
                XElement exec = x.Descendants(ns + "Exec").FirstOrDefault();
                if (exec != null)
                {
                    string args = (string)exec.Element(ns + "Arguments") ?? "";
                    s.Command = ((string)exec.Element(ns + "Command") + " " + args).Trim();
                    s.Restart = IsRestart(args);
                    int ti = args.IndexOf("/t ", StringComparison.OrdinalIgnoreCase);
                    int delay;
                    if (ti >= 0 && int.TryParse(new string(args.Substring(ti + 3).TakeWhile(char.IsDigit).ToArray()), out delay)) s.Delay = delay;
                    else if (ti < 0) s.Delay = 30;   // shutdown.exe's own default
                }
                s.WakeToRun = (string)x.Descendants(ns + "WakeToRun").FirstOrDefault() == "true";
                // Windows' default is true when the element is missing
                string batt = (string)x.Descendants(ns + "DisallowStartIfOnBatteries").FirstOrDefault();
                s.SkipOnBattery = batt == null || batt == "true";
            }
            catch (Exception ex)
            {
                s.Error = ex.Message;
            }
            finally { Release(task); Release(folder); Release(svc); }
            return s;
        }

        /// <summary>Null when the task does what the settings say, otherwise what differs.</summary>
        public static string Mismatch(TaskStatusInfo s, AppConfig c)
        {
            if (!s.Exists) return "no task";
            var diffs = new List<string>();
            if (s.Unusual != null) diffs.Add("task " + s.Unusual);
            for (int d = 0; d < 7; d++)
                if ((s.DayTimes[d] ?? "") != (c.DayTimes[d] ?? ""))
                    diffs.Add(AppConfig.DayShort[d] + ": task " + Show(s.DayTimes[d]) + ", settings " + Show(c.DayTimes[d]));
            if (s.Delay != c.ShutdownDelay) diffs.Add("warning: task " + s.Delay + "s, settings " + c.ShutdownDelay + "s");
            if (s.Restart != c.Restart) diffs.Add("task " + (s.Restart ? "restarts" : "shuts down") + ", settings say " + c.ActionWord);
            DateTime? taskPause = s.StartsOn.HasValue && s.StartsOn.Value.Date > DateTime.Today ? s.StartsOn : null;
            DateTime? cfgPause = c.IsPaused ? c.PauseUntil : null;
            if (taskPause != cfgPause)
                diffs.Add("pause: task " + PauseText(taskPause) + ", settings " + PauseText(cfgPause));
            return diffs.Count == 0 ? null : string.Join("; ", diffs);
        }

        private static string Show(string t)
        {
            return string.IsNullOrEmpty(t) ? "off" : t;
        }

        private static string PauseText(DateTime? d)
        {
            return d.HasValue ? "until " + d.Value.ToString("d MMM", CultureInfo.CurrentCulture) : "none";
        }

        // Reads daily and weekly calendar triggers (also the ones older versions made).
        // Anything else (every N days, monthly, at boot...) is reported as unusual,
        // not shown as if it ran every day.
        private static void ReadTriggers(XDocument x, XNamespace ns, TaskStatusInfo s)
        {
            XElement all = x.Root.Element(ns + "Triggers");
            if (all == null) return;
            var unusual = new List<string>();
            foreach (XElement trig in all.Elements())
            {
                if ((string)trig.Element(ns + "Enabled") == "false") continue;
                if (trig.Name != ns + "CalendarTrigger")
                {
                    unusual.Add("has a " + trig.Name.LocalName.Replace("Trigger", "").ToLowerInvariant() + " trigger");
                    continue;
                }
                XElement byDay = trig.Element(ns + "ScheduleByDay");
                XElement byWeek = trig.Element(ns + "ScheduleByWeek");
                int every;
                if (byDay != null && int.TryParse((string)byDay.Element(ns + "DaysInterval") ?? "1", out every) && every != 1)
                { unusual.Add("repeats every " + every + " days"); continue; }
                if (byWeek != null && int.TryParse((string)byWeek.Element(ns + "WeeksInterval") ?? "1", out every) && every != 1)
                { unusual.Add("repeats every " + every + " weeks"); continue; }
                if (byDay == null && byWeek == null)
                { unusual.Add("has a monthly or one-off schedule"); continue; }
                string sb = (string)trig.Element(ns + "StartBoundary") ?? "";
                int ti = sb.IndexOf('T');
                if (ti < 0 || sb.Length < ti + 6) continue;
                string time = sb.Substring(ti + 1, 5);
                DateTime start;
                if (DateTime.TryParseExact(sb.Substring(0, ti), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start)
                    && (!s.StartsOn.HasValue || start < s.StartsOn.Value))
                    s.StartsOn = start;

                XElement days = trig.Descendants(ns + "DaysOfWeek").FirstOrDefault();
                for (int d = 0; d < 7; d++)
                {
                    bool on = days == null ? trig.Element(ns + "ScheduleByDay") != null : days.Element(ns + XmlDays[d]) != null;
                    if (on && s.DayTimes[d].Length == 0) s.DayTimes[d] = time;
                }
            }
            if (unusual.Count > 0) s.Unusual = string.Join(", ", unusual.Distinct());
        }

        private static DateTime? RealDate(DateTime d)
        {
            // Task Scheduler returns 30/12/1899 for "never"
            return d.Year < 2000 ? (DateTime?)null : d;
        }
    }
}
