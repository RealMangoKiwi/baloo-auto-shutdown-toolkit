using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace BalooAutoShutdown
{
    internal static class Program
    {
        public const string AppName = "Baloo's Auto Shutdown Toolkit";

        public static string Version
        {
            get
            {
                Version v = typeof(Program).Assembly.GetName().Version;
                return v.Major + "." + v.Minor;
            }
        }

        // Command line:
        //   /silent  apply config.ini, no window. 0 scheduled, 1 not scheduled, 2 settings invalid
        //   /status  print the task's state.     0 scheduled as configured, 1 not
        //   /remove  delete the task.            0 done
        //   /debug   with any of the above, or the window: full detail log (same as DEBUG_LOG=1)
        //   any: 3 = unexpected error (details on screen and in the log), 5 = not administrator
        /// <summary>Started with /debug: full detail whatever config.ini says.</summary>
        public static bool DebugArg { get; private set; }

        [STAThread]
        private static int Main(string[] args)
        {
            DebugArg = HasArg(args, "debug");
            // Crashes on background threads: log them before .NET ends the process
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Logger l = Logger.Current;
                if (l != null) l.LogException("UNHANDLED (app will close)", e.ExceptionObject as Exception);
            };
            bool silent = HasArg(args, "silent");
            bool status = HasArg(args, "status");
            bool remove = HasArg(args, "remove");
            bool console = silent || status || remove;
            if (console) AttachConsole(ATTACH_PARENT_PROCESS);

            if (!IsAdministrator())
            {
                if (console) Console.WriteLine("Please run as administrator.");
                else MessageBox.Show("Please run this app as administrator.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 5;
            }

            if (status) return Guarded("status", RunStatus);
            if (remove) return Guarded("remove", RunRemove);
            if (silent) return Guarded("silent", RunSilent);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                Logger l = Logger.Current;
                if (l != null) l.Error("Something went wrong: " + e.Exception.Message);
                if (l != null) l.LogException("Unhandled in window", e.Exception);
                MessageBox.Show("Something went wrong:\r\n\r\n" + e.Exception.Message
                                + (l != null ? "\r\n\r\nDetails are in the log:\r\n" + l.FilePath : ""),
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            Application.Run(new MainForm());
            return 0;
        }

        private static bool HasArg(string[] args, string name)
        {
            return args.Any(a => a.TrimStart('/', '-').Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public const int ExitUnexpected = 3;

        /// <summary>
        /// Command-line modes must always end with a documented exit code,
        /// because deployment scripts branch on it. A crash would give a
        /// random .NET code and none of the script's messages.
        /// </summary>
        private static int Guarded(string mode, Func<int> run)
        {
            try
            {
                return run();
            }
            catch (Exception ex)
            {
                string msg = "Unexpected error in /" + mode + ": " + ex.GetType().Name + ": " + ex.Message;
                try { Console.WriteLine("ERROR " + msg); } catch (Exception) { }
                Logger l = Logger.Current;
                if (l != null) { l.Error(msg); l.LogException("/" + mode, ex); }
                try
                {
                    // Best effort: next to the app, in case config.ini itself is the problem
                    string dir = Path.Combine(AppConfig.BaseDir, "logs");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "crash_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".txt"),
                        DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + " " + Environment.MachineName + "\r\n" + ex + "\r\n");
                }
                catch (Exception) { }
                return ExitUnexpected;
            }
        }

        private static int RunStatus()
        {
            AppConfig cfg = AppConfig.Load(AppConfig.DefaultPath);
            TaskStatusInfo s = ShutdownTask.GetStatus(cfg.TaskName);
            Console.WriteLine();
            Console.WriteLine(AppName + " " + Version + " - " + Environment.MachineName);
            if (s.Error != null) { Console.WriteLine("  ERROR reading Task Scheduler: " + s.Error); return 1; }
            if (!s.Exists) { Console.WriteLine("  NOT SET UP - no task called '" + cfg.TaskName + "'."); return 1; }
            Console.WriteLine("  Task      : " + cfg.TaskName + " [" + s.State + "]");
            Console.WriteLine("  Schedule  : " + AppConfig.FormatSchedule(s.DayTimes) + " (" + (s.Restart ? "restart" : "shutdown") + ", " + s.Delay + "s warning)");
            if (s.StartsOn.HasValue && s.StartsOn.Value.Date > DateTime.Today)
                Console.WriteLine("  Paused    : until " + s.StartsOn.Value.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture));
            Console.WriteLine("  Next run  : " + (s.NextRun.HasValue ? s.NextRun.Value.ToString("ddd d MMM yyyy HH:mm", CultureInfo.CurrentCulture) : "none"));
            if (s.LastRun.HasValue)
                Console.WriteLine("  Last run  : " + s.LastRun.Value.ToString("ddd d MMM yyyy HH:mm", CultureInfo.CurrentCulture) + " (result " + s.LastResult + ")");
            string diff = ShutdownTask.Mismatch(s, cfg);
            if (diff != null) Console.WriteLine("  DIFFERENT from config.ini: " + diff);
            if (!s.Enabled) Console.WriteLine("  DISABLED in Task Scheduler.");
            bool ok = s.Enabled && diff == null;
            Console.WriteLine(ok ? "  OK" : "  NEEDS ATTENTION - run the app and click 'Save & apply'.");
            return ok ? 0 : 1;
        }

        private static int RunRemove()
        {
            if (!File.Exists(AppConfig.DefaultPath))
                Console.WriteLine("No config.ini next to the app - using the default task name.");
            AppConfig cfg = AppConfig.Load(AppConfig.DefaultPath);
            bool existed = ShutdownTask.Delete(cfg.TaskName);
            Console.WriteLine(existed ? "Task '" + cfg.TaskName + "' deleted." : "There was no task called '" + cfg.TaskName + "'.");
            try
            {
                foreach (string old in ShutdownTask.DeleteOthers(cfg.TaskName))
                    Console.WriteLine("Task '" + old + "' (old name) deleted.");
            }
            catch (Exception ex) { Console.WriteLine("WARN could not check for tasks under an old name: " + ex.Message); }   // the task itself is gone, so still exit 0
            return 0;
        }

        private const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private static int RunSilent()
        {
            string path = AppConfig.DefaultPath;
            if (!File.Exists(path))
            {
                // First run with no settings: write defaults and stop, so
                // nobody gets a shutdown task they never configured.
                new AppConfig().Save(path);
                return 2;
            }
            AppConfig cfg = AppConfig.Load(path);
            var log = new Logger(cfg.LogsDir) { Verbose = cfg.DebugLog || DebugArg };
            log.Line += (msg, level) => Console.WriteLine((level == LogLevel.Warn ? "WARN  " : level == LogLevel.Error ? "ERROR " : level == LogLevel.Detail ? "    . " : "      ") + msg);
            log.Step(AppName + " " + Version + " - silent run");
            foreach (string p in cfg.LoadProblems) log.Warn("config.ini: " + p);

            var errors = cfg.Validate();
            if (errors.Count > 0)
            {
                foreach (string e in errors) log.Error("config.ini: " + e);
                return 2;
            }
            SetupResult r = new SetupRunner(cfg, log).Run();
            return r.TaskOk ? 0 : 1;
        }

        private static bool IsAdministrator()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
