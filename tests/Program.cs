using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BalooAutoShutdown;
class T
{
    static int fail;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fail++; }
    // Windows refuses File.ReadAllText while the logger holds the file open for writing.
    static string ReadShared(string path) { using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs)) return r.ReadToEnd(); }
    static StartupItem It(string name, string cmd) { return new StartupItem { Name = name, Command = cmd }; }
    static int Main()
    {
        var match = Startup.ParseKeywords(AppConfig.DefaultStartupMatch);
        var keep = Startup.ParseKeywords(AppConfig.DefaultStartupKeep);
        // keep list: whole words only
        Check("Intel keeps Intel graphics path", Startup.KeptBy(It("IGfxTray", @"C:\Program Files\Intel\igfx.exe"), keep) == "Intel");
        Check("Intel keeps IntelGfx (CamelCase)", Startup.ContainsWord("IntelGfxService", "Intel"));
        Check("Intel does NOT keep IntelligentCooling", !Startup.ContainsWord("LenovoIntelligentCooling", "Intel"));
        Check("Intel does NOT keep McAfee Intelligence", Startup.KeptBy(It("McAfee Intelligence", @"C:\Program Files\McAfee\mc-intelligence.exe"), keep) == null);
        Check("Hotkey keeps LenovoHotkeys (plural)", Startup.ContainsWord("LenovoHotkeys", "Hotkey"));
        Check("AMD keeps AMDRSServ", Startup.ContainsWord("AMDRSServ.exe", "AMD"));
        Check("AMD not inside words", !Startup.ContainsWord("Lambda", "AMD") && !Startup.ContainsWord("Camden", "AMD"));
        Check("Elan not inside 'Relaunch'", !Startup.ContainsWord("RelaunchHelper", "Elan"));
        Check("Utility keeps LenovoUtility", Startup.ContainsWord("LenovoUtility", "Utility"));
        // targets
        Check("McAfee WebAdvisor targeted", Startup.IsTarget(It("McAfee WebAdvisor", @"C:\Program Files\McAfee\WebAdvisor\UIHost.exe"), match, keep));
        Check("Lenovo Vantage store app targeted", Startup.IsTarget(It("LenovoCompanion", "E046963F.LenovoCompanion_k1h2ywk1493x8 / Task"), match, keep));
        Check("McAfee Intelligence now targeted (was wrongly kept)", Startup.IsTarget(It("McAfee Intelligence", @"C:\Program Files\McAfee\mc-intelligence.exe"), match, keep));
        Check("Vantage hotkey add-in kept", !Startup.IsTarget(It("Lenovo Vantage Hotkeys", "x"), match, keep));
        Check("Realtek not targeted", !Startup.IsTarget(It("RtkAudUService", @"C:\Windows\System32\RtkAudUService64.exe"), match, keep));
        // config save: replace in place, no .tmp left, reload equal
        string dir = Path.Combine(Path.GetTempPath(), "bas63_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string p = Path.Combine(dir, "config.ini");
        var c = new AppConfig(); c.DayTimes[6] = ""; c.PauseUntil = new DateTime(2026, 12, 27);
        c.Save(p);
        c.ShutdownDelay = 90; c.Save(p);   // second save goes through File.Replace
        var r = AppConfig.Load(p);
        Check("save twice -> reload has latest value", r.ShutdownDelay == 90 && r.DayTimes[6] == "" && r.PauseUntil == new DateTime(2026, 12, 27));
        Check("no leftover .tmp / backup files", Directory.GetFiles(dir).Length == 1);
        Check("reload has no problems", r.LoadProblems.Count == 0 && r.Validate().Count == 0);
        Directory.Delete(dir, true);
        // empty target user lists only machine-wide items, no crash
        Check("List with no user does not throw", Startup.List(match, new TargetUser()) != null);

        // ---------- 6.4: task XML ----------
        var tc = new AppConfig { ShutdownMessage = "Closing at 100% - save work" };
        string xml = ShutdownTask.BuildXml(tc);
        Check("task uses full shutdown.exe path", xml.Contains(@"<Command>%SystemRoot%\System32\shutdown.exe</Command>"));
        Check("% in message can't be expanded", !ShutdownTask.BuildArguments(tc).Contains("%") && ShutdownTask.BuildArguments(tc).Contains("100\uFF05"));
        var rt = typeof(ShutdownTask).GetMethod("ReadTriggers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Func<string, TaskStatusInfo> read = triggers =>
        {
            var doc = System.Xml.Linq.XDocument.Parse("<Task xmlns='http://schemas.microsoft.com/windows/2004/02/mit/task'><Triggers>" + triggers + "</Triggers></Task>");
            var st = new TaskStatusInfo();
            rt.Invoke(null, new object[] { doc, doc.Root.Name.Namespace, st });
            return st;
        };
        var own = read(System.Xml.Linq.XDocument.Parse(xml).Root.Elements().First(e => e.Name.LocalName == "Triggers").Elements().Select(e => e.ToString()).Aggregate("", (a, b) => a + b));
        Check("own task reads back, not unusual", own.Unusual == null && own.DayTimes.All(t => t == "21:20"));
        var daily = read("<CalendarTrigger><StartBoundary>2026-01-01T21:20:00</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>");
        Check("6.0 daily trigger still read as every day", daily.Unusual == null && daily.DayTimes.All(t => t == "21:20"));
        var every2 = read("<CalendarTrigger><StartBoundary>2026-01-01T21:20:00</StartBoundary><ScheduleByDay><DaysInterval>2</DaysInterval></ScheduleByDay></CalendarTrigger>");
        Check("every-2-days flagged, not shown as daily", every2.Unusual == "repeats every 2 days" && every2.DayTimes.All(t => t == ""));
        var boot = read("<BootTrigger><Enabled>true</Enabled></BootTrigger>");
        Check("boot trigger flagged", boot.Unusual == "has a boot trigger");
        every2.Exists = true;
        Check("Mismatch reports unusual schedule", (ShutdownTask.Mismatch(every2, new AppConfig()) ?? "").Contains("repeats every 2 days"));

        // ---------- 6.4: logger ----------
        string ld = Path.Combine(Path.GetTempPath(), "bas64_" + Guid.NewGuid().ToString("N"));
        var log = new Logger(ld);
        var shown = new System.Collections.Generic.List<string>();
        log.Line += (m, l) => shown.Add(l + ":" + m);
        log.Info("hello");
        log.Debug("hidden debug");
        log.Detail("file only");
        using (log.Measure("step A")) System.Threading.Thread.Sleep(30);
        log.Verbose = true;
        log.Debug("visible debug");
        try { throw new InvalidOperationException("boom", new IOException("inner")); }
        catch (Exception ex) { log.LogException("test", ex); }
        log.WriteSummary("test");
        string text = ReadShared(log.FilePath);   // readable while the logger has it open
        Check("lines have ms timestamp and elapsed", System.Text.RegularExpressions.Regex.IsMatch(text, @"\[\d\d:\d\d:\d\d\.\d{3} \+ *\d+\.\d{3}s\]"));
        Check("debug hidden until Verbose", !text.Contains("hidden debug") && text.Contains("visible debug"));
        Check("detail only in window when Verbose", !shown.Any(x => x.Contains("file only")) && shown.Any(x => x == "Detail:visible debug"));
        Check("timing recorded", System.Text.RegularExpressions.Regex.IsMatch(text, @"time: step A \d+ ms"));
        Check("summary lists step and slowest", text.Contains("Performance - test:") && text.Contains("slowest: step A"));
        Check("summary survives missing user32 (Linux)", text.Contains("memory now") || text.Contains("process figures unavailable"));
        Check("exception has type, HRESULT and inner", text.Contains("System.InvalidOperationException HRESULT 0x80131509") && text.Contains("inner: System.IO.IOException"));
        log.AddTiming("window scan", 3000);
        log.ResetCounts();                       // a setup starts
        log.AddTiming("WiFi", 50);
        log.WriteSummary("setup2");
        string t2 = ReadShared(log.FilePath);
        string sum2 = t2.Substring(t2.IndexOf("Performance - setup2:"));
        Check("setup summary excludes earlier window timings", sum2.Contains("slowest: WiFi") && !sum2.Contains("window scan"));
        log.Dispose();
        File.WriteAllText(Path.Combine(ld, "crash_20200101_000000.txt"), "x");
        File.SetLastWriteTime(Path.Combine(ld, "crash_20200101_000000.txt"), DateTime.Now.AddDays(-60));
        Check("cleanup also removes old crash files", Logger.Cleanup(ld, 30) == 1);
        Directory.Delete(ld, true);
        // config key
        var dc = new AppConfig { DebugLog = true };
        string dp = Path.Combine(Path.GetTempPath(), "bas64cfg.ini"); dc.Save(dp);
        var dl = AppConfig.Load(dp); File.Delete(dp);
        Check("DEBUG_LOG round-trips", dl.DebugLog && dl.LoadProblems.Count == 0);
        Check("common time: all same", AppConfig.CommonTime(new[] { "21:20","21:20","21:20","21:20","21:20","21:20","21:20" }) == "21:20");
        Check("common time: weekdays only", AppConfig.CommonTime(new[] { "21:20","21:20","21:20","21:20","21:20","","" }) == "21:20");
        Check("common time: differs -> null", AppConfig.CommonTime(new[] { "21:20","21:20","21:20","21:20","21:20","18:00","" }) == null);
        Check("common time: none set -> empty", AppConfig.CommonTime(new[] { "","","","","","","" }) == "");
        Check("common time: 9:05 equals 09:05", AppConfig.CommonTime(new[] { "9:05","09:05","","","","","" }) == "09:05");
        // ---------- review round 1: Skip next, History verdicts, restart flag ----------
        var wk = new AppConfig { DayTimes = new[] { "21:20","21:20","21:20","21:20","21:20","","" } };
        DateTime fri = new DateTime(2026, 12, 18, 22, 0, 0);   // a Friday, after the shutdown time
        Check("next shutdown: Fri 22:00 -> Mon 21:20", wk.NextShutdown(fri) == new DateTime(2026, 12, 21, 21, 20, 0));
        Check("next shutdown: before today's time -> today", wk.NextShutdown(fri.Date.AddHours(9)) == new DateTime(2026, 12, 18, 21, 20, 0));
        wk.PauseUntil = new DateTime(2026, 12, 22);
        Check("next shutdown: paused until Tue -> Tue 21:20", wk.NextShutdown(fri) == new DateTime(2026, 12, 22, 21, 20, 0));
        wk.PauseUntil = null;
        Check("next shutdown: no days set -> none", new AppConfig { DayTimes = new[] { "","","","","","","" } }.NextShutdown(fri) == null);
        DateTime thu = new DateTime(2026, 12, 17);
        var okDay = History.Summarise(new List<PowerEvent> { new PowerEvent { Time = thu.AddHours(21).AddMinutes(21), ByToolkit = true, IsRequest = true } }, wk, 2, fri);
        Check("history: toolkit shutdown at 21:21 -> Ok", okDay[1].Verdict == DayVerdict.Ok);
        var missed = History.Summarise(new List<PowerEvent> { new PowerEvent { Time = thu.AddHours(8), After = PowerState.On } }, wk, 2, fri);
        Check("history: PC on, no shutdown -> Bad", missed[1].Verdict == DayVerdict.Bad);
        Check("history: later today -> Info", History.Summarise(new List<PowerEvent>(), wk, 1, fri.Date.AddHours(9))[0].Result == "Later today");
        Check("restart flag: /r action", ShutdownTask.IsRestart("/r /f /t 60 /c \"x\""));
        Check("restart flag: ' /r ' in message ignored", !ShutdownTask.IsRestart("/s /f /t 60 /c \"Save work /r now\""));
        var listed = new[] { new KeyValuePair<string, string>("Auto Shutdown", ShutdownTask.Author), new KeyValuePair<string, string>("Shop Shutdown", ShutdownTask.Author),
                             new KeyValuePair<string, string>("OneDrive Update", "Microsoft"), new KeyValuePair<string, string>("shop shutdown", ShutdownTask.Author) };
        var stale = ShutdownTask.StaleTasks(listed, "Shop Shutdown");
        Check("rename cleanup: only our other task", stale.Count == 1 && stale[0] == "Auto Shutdown");
        Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAILED");
        return fail;
    }
}
