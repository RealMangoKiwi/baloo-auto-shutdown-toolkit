using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;

namespace BalooAutoShutdown
{
    /// <summary>Detail is new in 6.4 and only reaches the window/console in debug mode.</summary>
    public enum LogLevel { Info, Step, Ok, Warn, Error, Detail }

    /// <summary>
    /// Writes log_yyyyMMdd_HHmmss.txt and raises an event for the window.
    /// Every line has the clock time to the millisecond and the time since
    /// the log started, so slow steps stand out. Timed blocks (Measure) are
    /// collected and written as a performance summary.
    /// </summary>
    public sealed class Logger : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<KeyValuePair<string, double>> _timings = new List<KeyValuePair<string, double>>();
        private StreamWriter _w;

        public string FilePath { get; private set; }
        public int Warnings { get; private set; }
        public int Errors { get; private set; }
        /// <summary>Debug mode: extra detail in the file, and detail lines also go to the window/console.</summary>
        public bool Verbose { get; set; }
        public event Action<string, LogLevel> Line;

        /// <summary>The newest logger, for crash handlers that have no other way to reach one.</summary>
        public static Logger Current { get; private set; }

        public Logger(string dir)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            try
            {
                Directory.CreateDirectory(dir);
                FilePath = Path.Combine(dir, "log_" + stamp + ".txt");
                Open();
            }
            catch (Exception)
            {
                // Folder not writable: fall back to %TEMP% so we still have a log
                FilePath = Path.Combine(Path.GetTempPath(), "BalooAutoShutdown_" + stamp + ".txt");
                try { Open(); } catch (Exception) { _w = null; }
            }
            Current = this;
        }

        // One open file instead of open/append/close per line: with antivirus
        // scanning every open, that was the slowest part of a detailed log.
        // FileShare.ReadWrite so the log can be read in Notepad while running.
        private void Open()
        {
            var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            _w = new StreamWriter(fs, new UTF8Encoding(true)) { AutoFlush = true, NewLine = "\r\n" };
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_w != null) { try { _w.Dispose(); } catch (Exception) { } _w = null; }
            }
            if (ReferenceEquals(Current, this)) Current = null;
        }

        /// <summary>Starts a fresh run: counts and timings (so a summary never mixes in earlier window work).</summary>
        public void ResetCounts()
        {
            Warnings = 0; Errors = 0;
            lock (_lock) _timings.Clear();
        }

        public void Info(string m) { Write(LogLevel.Info, m); }
        public void Step(string m) { Write(LogLevel.Step, m); }
        public void Ok(string m) { Write(LogLevel.Ok, m); }
        public void Warn(string m) { Warnings++; Write(LogLevel.Warn, m); }
        public void Error(string m) { Errors++; Write(LogLevel.Error, m); }

        /// <summary>Goes to the file (command output and other detail). In debug mode also to the window.</summary>
        public void Detail(string m)
        {
            if (string.IsNullOrWhiteSpace(m)) return;
            Append(Stamp() + "         " + Indent(m.Trim()));
            if (Verbose) Raise(m.Trim(), LogLevel.Detail);
        }

        /// <summary>Only written in debug mode (large or very frequent detail).</summary>
        public void Debug(string m)
        {
            if (Verbose) Detail(m);
        }

        /// <summary>Logs an exception with everything needed to look it up: type, HRESULT, inner exceptions, stack.</summary>
        public void LogException(string what, Exception ex)
        {
            if (ex == null) return;
            var sb = new StringBuilder(what + ": " + ex.GetType().FullName + " HRESULT 0x" + ex.HResult.ToString("X8", CultureInfo.InvariantCulture));
            for (Exception i = ex.InnerException; i != null; i = i.InnerException)
                sb.Append("\n  inner: " + i.GetType().FullName + " 0x" + i.HResult.ToString("X8", CultureInfo.InvariantCulture) + " " + i.Message);
            sb.Append("\n" + ex);
            Detail(sb.ToString());
        }

        /// <summary>
        /// Times a block: using (log.Measure("WiFi")) { ... }. The time goes to
        /// the file and into the performance summary.
        /// </summary>
        public IDisposable Measure(string what)
        {
            return new Timer(this, what);
        }

        public void AddTiming(string what, double ms)
        {
            lock (_lock) _timings.Add(new KeyValuePair<string, double>(what, ms));
            Detail("time: " + what + " " + Ms(ms));
        }

        /// <summary>Writes the timed blocks since the last summary, plus this process's memory/handle use.</summary>
        public void WriteSummary(string title)
        {
            List<KeyValuePair<string, double>> t;
            lock (_lock) { t = new List<KeyValuePair<string, double>>(_timings); _timings.Clear(); }
            var sb = new StringBuilder("Performance - " + title + ":");
            double total = 0;
            foreach (var kv in t)
            {
                sb.Append("\n  " + kv.Key.PadRight(28) + Ms(kv.Value).PadLeft(10));
                total += kv.Value;
            }
            if (t.Count > 0)
            {
                sb.Append("\n  " + "(sum)".PadRight(28) + Ms(total).PadLeft(10));
                var slowest = t.OrderByDescending(x => x.Value).First();
                sb.Append("\n  slowest: " + slowest.Key);
            }
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    sb.Append("\n  memory now " + Mb(p.WorkingSet64) + ", peak " + Mb(p.PeakWorkingSet64) + ", private " + Mb(p.PrivateMemorySize64)
                              + "; managed heap " + Mb(GC.GetTotalMemory(false)));
                    sb.Append("\n  handles " + p.HandleCount + ", threads " + p.Threads.Count
                              + ", GDI objects " + GetGuiResources(p.Handle, 0) + ", USER objects " + GetGuiResources(p.Handle, 1));
                    sb.Append("\n  CPU time " + Ms(p.TotalProcessorTime.TotalMilliseconds) + ", GC runs gen0/1/2 "
                              + GC.CollectionCount(0) + "/" + GC.CollectionCount(1) + "/" + GC.CollectionCount(2));
                }
            }
            catch (Exception ex) { sb.Append("\n  (process figures unavailable: " + ex.Message + ")"); }
            Detail(sb.ToString());
        }

        private void Write(LogLevel level, string msg)
        {
            string tag;
            switch (level)
            {
                case LogLevel.Ok: tag = "[OK]   "; break;
                case LogLevel.Warn: tag = "[WARN] "; break;
                case LogLevel.Error: tag = "[ERROR]"; break;
                case LogLevel.Step: tag = "====== "; break;
                default: tag = "       "; break;
            }
            Append(Stamp() + tag + " " + Indent(msg));
            Raise(msg, level);
        }

        private void Raise(string msg, LogLevel level)
        {
            var h = Line;
            if (h == null) return;
            try { h(msg, level); }
            catch (Exception) { /* a closed window must not stop the setup */ }
        }

        // [10:25:03.412 +12.345s]
        private string Stamp()
        {
            return "[" + DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " +"
                   + _clock.Elapsed.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture).PadLeft(7) + "s] ";
        }

        private static string Indent(string m)
        {
            const string pad = "\r\n                                   ";
            return m.Replace("\r\n", "\n").Replace("\n", pad);
        }

        internal static string Ms(double ms)
        {
            return ms >= 10000 ? (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s"
                               : ms.ToString("0", CultureInfo.InvariantCulture) + " ms";
        }

        private static string Mb(long bytes)
        {
            return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        private void Append(string text)
        {
            lock (_lock)
            {
                try
                {
                    if (_w != null) _w.WriteLine(text);
                    else File.AppendAllText(FilePath, text + "\r\n", Encoding.UTF8);
                }
                catch (Exception) { /* logging must never stop the setup */ }
            }
        }

        /// <summary>Deletes this app's own log_*.txt and crash_*.txt files older than the given days.</summary>
        public static int Cleanup(string dir, int days)
        {
            if (days <= 0 || !Directory.Exists(dir)) return 0;
            int n = 0;
            DateTime cutoff = DateTime.Now.AddDays(-days);
            foreach (string f in Directory.GetFiles(dir, "log_*.txt").Concat(Directory.GetFiles(dir, "crash_*.txt")))
            {
                try
                {
                    if (File.GetLastWriteTime(f) < cutoff) { File.Delete(f); n++; }
                }
                catch (Exception) { }
            }
            return n;
        }

        private sealed class Timer : IDisposable
        {
            private readonly Logger _log;
            private readonly string _what;
            private readonly Stopwatch _sw = Stopwatch.StartNew();
            private bool _done;

            public Timer(Logger log, string what) { _log = log; _what = what; }

            public void Dispose()
            {
                if (_done) return;
                _done = true;
                _log.AddTiming(_what, _sw.Elapsed.TotalMilliseconds);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetGuiResources(IntPtr hProcess, int uiFlags);
    }

    public sealed class ProcResult
    {
        public int ExitCode;
        public string Output;
        public bool Ok { get { return ExitCode == 0; } }
    }

    /// <summary>Runs Windows command-line tools hidden and captures their output.</summary>
    public static class Proc
    {
        public static ProcResult Run(string exe, string args, int timeoutMs = 60000)
        {
            string path = Path.Combine(Environment.SystemDirectory, exe);
            var psi = new ProcessStartInfo(File.Exists(path) ? path : exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            try
            {
                // Console tools write in the OEM code page
                Encoding enc = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                psi.StandardOutputEncoding = enc;
                psi.StandardErrorEncoding = enc;
            }
            catch (Exception) { }

            using (var p = Process.Start(psi))
            {
                var so = p.StandardOutput.ReadToEndAsync();
                var se = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch (Exception) { }
                    return new ProcResult { ExitCode = -1, Output = exe + " timed out" };
                }
                p.WaitForExit();
                return new ProcResult { ExitCode = p.ExitCode, Output = (so.Result + "\n" + se.Result).Trim() };
            }
        }

        /// <summary>Runs a tool, writes its output to the log file, returns the result.</summary>
        public static ProcResult Run(Logger log, string exe, string args, int timeoutMs = 60000)
        {
            log.Detail("> " + exe + " " + args);
            var sw = Stopwatch.StartNew();
            ProcResult r;
            try { r = Run(exe, args, timeoutMs); }
            catch (Exception ex)
            {
                // e.g. the tool is missing on this Windows edition
                log.LogException("Could not start " + exe, ex);
                return new ProcResult { ExitCode = -2, Output = ex.Message };
            }
            log.Detail(r.Output);
            log.Detail("exit code " + r.ExitCode + " after " + Logger.Ms(sw.Elapsed.TotalMilliseconds));
            return r;
        }
    }
}
