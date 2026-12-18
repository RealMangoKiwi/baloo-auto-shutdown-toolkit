using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace BalooAutoShutdown
{
    public sealed class SetupResult
    {
        public bool TaskOk;
        public int Warnings;
        public int Errors;
    }

    /// <summary>
    /// The full setup, in order: timezone, power, WiFi, clock sync,
    /// shutdown task, log cleanup. A failing step is logged and the
    /// rest still run; the shutdown task does not need the others.
    /// </summary>
    public sealed class SetupRunner
    {
        private readonly AppConfig _c;
        private readonly Logger _log;

        public SetupRunner(AppConfig c, Logger log)
        {
            _c = c;
            _log = log;
        }

        public SetupResult Run()
        {
            var total = Stopwatch.StartNew();
            _log.ResetCounts();
            _log.Step("Setup started on " + Environment.MachineName + " (" + Environment.OSVersion.VersionString + ")");
            Diagnostics.WriteHeader(_log, _c, AppConfig.DefaultPath);
            foreach (string line in _c.Describe()) _log.Detail(line);

            Safe("Timezone", DoTimezone);
            Safe("Power settings", DoPower);
            Safe("Demo laptop", DoDemo);
            Safe("WiFi", DoWifi);
            Safe("Clock sync", DoTimeSync);
            bool taskOk = false;
            Safe("Shutdown task", () => { taskOk = DoTask(); });
            Safe("Log cleanup", () =>
            {
                int n = Logger.Cleanup(_c.LogsDir, _c.KeepLogsDays);
                if (n > 0) _log.Info("Deleted " + n + " old log file(s)");
            });

            if (taskOk)
                _log.Step("Done - " + _c.ActionWord + " scheduled: " + _c.ScheduleText
                          + (_log.Warnings > 0 ? " (" + _log.Warnings + " warning(s), see above)" : ""));
            else
                _log.Step("Done - NO shutdown is scheduled. See the errors above.");

            _log.Detail("Setup took " + Logger.Ms(total.Elapsed.TotalMilliseconds) + ": " + _log.Warnings + " warning(s), " + _log.Errors + " error(s)");
            _log.WriteSummary("setup");
            return new SetupResult { TaskOk = taskOk, Warnings = _log.Warnings, Errors = _log.Errors };
        }

        private void Safe(string name, Action step)
        {
            using (_log.Measure(name))
            {
                try { step(); }
                catch (Exception ex)
                {
                    _log.Error(name + " failed: " + ex.Message);
                    _log.LogException(name, ex);
                }
            }
        }

        // ---------------- 1. timezone ----------------

        private void DoTimezone()
        {
            if (string.IsNullOrWhiteSpace(_c.TimeZoneId)) { _log.Info("Timezone: not set - left as is"); return; }
            TimeZoneInfo.ClearCachedData();
            string current = TimeZoneInfo.Local.Id;
            if (string.Equals(current, _c.TimeZoneId, StringComparison.OrdinalIgnoreCase))
            {
                _log.Ok("Timezone already " + _c.TimeZoneId);
                return;
            }
            ProcResult r = Proc.Run(_log, "tzutil.exe", "/s \"" + _c.TimeZoneId + "\"");
            TimeZoneInfo.ClearCachedData();
            if (r.Ok) _log.Ok("Timezone changed from " + current + " to " + _c.TimeZoneId);
            else _log.Warn("Could not set timezone '" + _c.TimeZoneId + "'");
        }

        // ---------------- 2. power ----------------

        private void DoPower()
        {
            bool any = false;
            if (_c.HighPerformancePlan)
            {
                any = true;
                if (Proc.Run(_log, "powercfg.exe", "/setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c").Ok)
                    _log.Ok("Power plan: High Performance");
                else
                    _log.Warn("High Performance plan not available on this PC - left as is");
            }
            if (_c.DisableSleep)
            {
                any = true;
                Proc.Run(_log, "powercfg.exe", "/change standby-timeout-ac 0");
                Proc.Run(_log, "powercfg.exe", "/change standby-timeout-dc 0");
                Proc.Run(_log, "powercfg.exe", "/hibernate off");
                _log.Ok("Sleep and hibernate off (this also turns off Fast Startup)");
            }
            if (_c.DisableDisplayOff)
            {
                any = true;
                Proc.Run(_log, "powercfg.exe", "/change monitor-timeout-ac 0");
                Proc.Run(_log, "powercfg.exe", "/change monitor-timeout-dc 0");
                _log.Ok("Display stays on");
            }
            if (_c.DisableModernStandby)
            {
                any = true;
                DisableModernStandby();
            }
            if (!any) _log.Info("Power settings: no changes (all off in settings)");
        }

        // Turning Modern Standby off on a laptop whose firmware has no classic
        // (S3) sleep leaves it unable to sleep at all, so check first.
        private void DisableModernStandby()
        {
            PowerCaps caps = Diagnostics.GetPowerCaps();
            object current = null;
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
                if (k != null) current = k.GetValue("PlatformAoAcOverride");
            _log.Detail("Power capabilities: " + (caps == null ? "unknown"
                : "ModernStandby=" + caps.ModernStandby + " S3=" + caps.S3 + " S4=" + caps.S4 + " batteries=" + caps.Batteries)
                + ", PlatformAoAcOverride=" + (current ?? "(not set)"));

            if (caps != null && !caps.ModernStandby)
            {
                _log.Ok(current is int && (int)current == 0
                    ? "Modern Standby already off"
                    : "This PC doesn't use Modern Standby - nothing to change");
                return;
            }
            bool? s3 = Diagnostics.FirmwareHasS3();
            _log.Detail("Firmware S3 sleep (ACPI _S3_): " + (s3.HasValue ? s3.Value.ToString() : "could not read"));
            if (s3 == false)
            {
                _log.Warn("Modern Standby NOT turned off: this laptop's firmware has no classic sleep, so it could no longer sleep at all."
                          + " Use 'Never sleep' instead if sleep is the problem.");
                return;
            }
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
                k.SetValue("PlatformAoAcOverride", 0, RegistryValueKind.DWord);
            // The firmware check is a best guess: some firmware lists S3 but never enables it
            _log.Warn("Modern Standby disabled - takes effect after a restart"
                      + (s3 == null ? ". Could not check the firmware for classic sleep." : ". The firmware check is a best guess.")
                      + " If the laptop won't sleep after the restart, delete HKLM\\SYSTEM\\CurrentControlSet\\Control\\Power\\PlatformAoAcOverride and restart.");
        }

        // ---------------- 2b. demo laptop ----------------

        private void DoDemo()
        {
            if (!_c.DemoDisableStartup && !_c.DemoQuietWindows && !_c.DemoMaxBrightness && !_c.DemoNoSignInOnWake)
            {
                _log.Info("Demo laptop options: all off - skipped");
                return;
            }
            bool perUser = _c.DemoDisableStartup || _c.DemoQuietWindows || _c.DemoNoSignInOnWake;
            TargetUser user = perUser ? DemoTweaks.ResolveUser(_log) : null;
            if (_c.DemoDisableStartup) DemoTweaks.DisableStartupApps(_c, user, _log);
            if (_c.DemoQuietWindows) DemoTweaks.QuietWindows(user, _log);
            if (_c.DemoMaxBrightness) DemoTweaks.MaxBrightness(_log);
            if (_c.DemoNoSignInOnWake) DemoTweaks.NoSignInOnWake(user, _log);
        }

        // ---------------- 3. WiFi ----------------

        private void DoWifi()
        {
            string name = (_c.WifiName ?? "").Trim();
            if (name.Length == 0) { _log.Info("WiFi: no network set - skipped"); return; }

            WifiStatus st = Wifi.GetStatus();
            _log.Detail("WiFi now: adapter " + st.AdapterFound + ", connected " + st.Connected
                        + (st.Connected ? " to '" + st.Ssid + "' (profile '" + st.ProfileName + "')" : "")
                        + (st.Problem != null ? ", problem: " + st.Problem : ""));
            if (!st.AdapterFound)
            {
                _log.Warn("WiFi skipped: " + (st.Problem ?? "no WiFi adapter found"));
                return;
            }

            string xml = _c.WifiXmlPath;
            if (xml.Length > 0)
            {
                if (File.Exists(xml))
                {
                    string err = Wifi.ImportProfile(xml);
                    if (err == null) _log.Ok("WiFi profile imported from " + Path.GetFileName(xml));
                    else _log.Warn("Could not import " + Path.GetFileName(xml) + ": " + err);
                }
                else _log.Detail("No WiFi profile file at " + xml + " - import skipped");
            }

            if (Wifi.IsConnectedTo(name)) { _log.Ok("Already connected to " + name); return; }

            string profile = Wifi.FindProfileFor(name) ?? name;
            _log.Detail("Using saved profile '" + profile + "'");
            var waited = Stopwatch.StartNew();
            for (int attempt = 1; attempt <= _c.MaxWifiRetry; attempt++)
            {
                _log.Info("Connecting to " + name + " - attempt " + attempt + " of " + _c.MaxWifiRetry);
                string err = Wifi.Connect(profile);
                if (err != null) _log.Detail(err);
                for (int s = 0; s < _c.WifiTimeout; s++)
                {
                    Thread.Sleep(1000);
                    if (Wifi.IsConnectedTo(name))
                    {
                        _log.Ok("Connected to " + name);
                        _log.Detail("WiFi connected after " + Logger.Ms(waited.Elapsed.TotalMilliseconds) + " (attempt " + attempt + ")");
                        return;
                    }
                }
            }
            WifiStatus now = Wifi.GetStatus();
            if (_log.Verbose)
            {
                // What the PC can see helps tell "out of range" from "wrong password"
                string problem;
                var nets = Wifi.GetNetworks(false, out problem);
                _log.Debug("Networks in range: " + (nets.Count == 0 ? "none" + (problem != null ? " (" + problem + ")" : "")
                    : string.Join(", ", nets.Select(n => n.Ssid + " " + n.Signal + "%" + (n.ProfileName.Length > 0 ? " [saved]" : "")))));
                _log.Debug("Saved profiles: " + string.Join(", ", Wifi.GetProfileNames()));
            }
            _log.Warn("Could not connect to " + name + " after " + _c.MaxWifiRetry + " tries"
                      + (now.Connected ? " (connected to '" + now.Ssid + "' instead)" : "")
                      + (now.Problem != null ? ". " + now.Problem : ""));
        }

        // ---------------- 4. clock sync ----------------

        private void DoTimeSync()
        {
            if (!_c.SyncTime) { _log.Info("Clock sync: off in settings - skipped"); return; }

            // Windows Time is "Manual (trigger start)" by default and stops itself
            Proc.Run(_log, "sc.exe", "config w32time start= auto");
            using (var sc = new ServiceController("w32time"))
            {
                if (sc.Status != ServiceControllerStatus.Running)
                {
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                }
            }
            string server = (_c.TimeServer ?? "").Trim();
            bool? domain = Diagnostics.PartOfDomain;
            if (domain == null)
            {
                // Can't tell: changing the time source could break a domain PC's sign-in
                _log.Warn("Could not check whether this PC is in a domain (WMI not answering) - time source left as it is" + (server.Length > 0 ? " (TIME_SERVER ignored)" : ""));
                server = "";
            }
            else if (domain.Value)
            {
                // A domain PC must take its time from the domain controllers:
                // Kerberos sign-in fails when clocks drift more than 5 minutes.
                // Also undoes a manual peer list set by toolkit 6.0-6.2.
                _log.Info("PC is in a domain - using the domain's time source" + (server.Length > 0 ? " (TIME_SERVER ignored)" : ""));
                Proc.Run(_log, "w32tm.exe", "/config /syncfromflags:domhier /update");
                Thread.Sleep(2000);
                server = "";
            }
            else if (server.Length > 0)
            {
                Proc.Run(_log, "w32tm.exe", "/config /manualpeerlist:\"" + server + "\" /syncfromflags:manual /update");
                Thread.Sleep(2000);
            }

            // On a domain the internet check may be blocked; then the w32tm
            // result below is used instead
            string checkServer = FirstHost(server.Length > 0 ? server : "time.windows.com");
            for (int attempt = 1; attempt <= _c.SyncRetries; attempt++)
            {
                ProcResult r = Proc.Run(_log, "w32tm.exe", "/resync /force");
                // Check the clock against the time server ourselves; w32tm's
                // exit code and text can't be trusted (it exits 0 on failure)
                TimeSpan? offset = Sntp.Offset(checkServer, 3000);
                if (offset.HasValue)
                {
                    _log.Detail("Clock offset vs " + checkServer + ": " + offset.Value.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "s");
                    if (Math.Abs(offset.Value.TotalSeconds) < 5)
                    {
                        _log.Ok("Clock is correct (within " + Math.Abs(offset.Value.TotalSeconds).ToString("0.0", CultureInfo.InvariantCulture) + "s of " + checkServer + ")");
                        return;
                    }
                }
                else if (r.Ok && r.Output.IndexOf("did not", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    _log.Ok("Clock synced (could not double-check: time server not reachable directly)");
                    return;
                }
                if (attempt < _c.SyncRetries) Thread.Sleep(3000);
            }
            _log.Warn("Clock sync failed after " + _c.SyncRetries + " tries - check the network / time server");
        }

        private static string FirstHost(string peers)
        {
            // "time.windows.com,0x9 pool.ntp.org" -> "time.windows.com"
            string first = peers.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? peers;
            int comma = first.IndexOf(',');
            return comma > 0 ? first.Substring(0, comma) : first;
        }

        // ---------------- 5. task ----------------

        private bool DoTask()
        {
            _log.Debug("Task XML:\n" + ShutdownTask.BuildXml(_c));
            ShutdownTask.Register(_c);
            TaskStatusInfo s = ShutdownTask.GetStatus(_c.TaskName);
            if (!s.Exists)
            {
                _log.Error("The task was not found after creating it" + (s.Error != null ? ": " + s.Error : ""));
                return false;
            }
            _log.Ok("Task ready: " + AppConfig.FormatSchedule(s.DayTimes) + ", " + (s.Restart ? "restart" : "shutdown")
                    + ", " + _c.ShutdownDelay + "s warning" + (s.NextRun.HasValue ? ". Next: " + s.NextRun.Value.ToString("ddd dd MMM HH:mm", CultureInfo.CurrentCulture) : ""));
            if (_c.IsPaused)
                _log.Warn("Paused: no " + _c.ActionWord + " before " + _c.PauseUntil.Value.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture));
            _log.Detail("Action: " + s.Command);
            try
            {
                foreach (string old in ShutdownTask.DeleteOthers(_c.TaskName))
                    _log.Info("Task name changed - removed old task '" + old + "'");
            }
            catch (Exception ex) { _log.Warn("Could not check for an old task under another name: " + ex.Message); }
            string diff = ShutdownTask.Mismatch(s, _c);
            if (diff != null) _log.Warn("The task doesn't match the settings: " + diff);
            if (!s.Enabled) { _log.Warn("The task is disabled in Task Scheduler"); return false; }
            return true;
        }
    }

    /// <summary>Minimal SNTP client, only used to check the clock is right.</summary>
    public static class Sntp
    {
        public static TimeSpan? Offset(string host, int timeoutMs)
        {
            try
            {
                IPAddress addr = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (addr == null) return null;
                var req = new byte[48];
                req[0] = 0x1B;   // version 3, client mode
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = timeoutMs;
                    udp.Connect(new IPEndPoint(addr, 123));
                    var sw = Stopwatch.StartNew();
                    DateTime sent = DateTime.UtcNow;
                    udp.Send(req, req.Length);
                    IPEndPoint ep = null;
                    byte[] resp = udp.Receive(ref ep);
                    sw.Stop();
                    if (resp.Length < 48) return null;
                    int leap = resp[0] >> 6, mode = resp[0] & 7, stratum = resp[1];
                    // Only trust a server reply (mode 4) from a synchronised server:
                    // leap 3 = "clock not synchronised", stratum 0 = "kiss-o'-death" (go away)
                    if (mode != 4 || leap == 3 || stratum < 1 || stratum > 15) return null;
                    ulong secs = ((ulong)resp[40] << 24) | ((ulong)resp[41] << 16) | ((ulong)resp[42] << 8) | resp[43];
                    ulong frac = ((ulong)resp[44] << 24) | ((ulong)resp[45] << 16) | ((ulong)resp[46] << 8) | resp[47];
                    if (secs == 0) return null;
                    double ms = secs * 1000.0 + frac * 1000.0 / 4294967296.0;
                    DateTime server = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
                    DateTime local = sent.AddMilliseconds(sw.Elapsed.TotalMilliseconds / 2);
                    return server - local;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
