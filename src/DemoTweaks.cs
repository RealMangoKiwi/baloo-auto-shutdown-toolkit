using System;
using System.Collections.Generic;
using System.Management;
using Microsoft.Win32;

namespace BalooAutoShutdown
{
    /// <summary>Settings that make a laptop behave on a shop floor.</summary>
    public static class DemoTweaks
    {
        // ---------------- startup apps + notifications ----------------

        /// <summary>Logs who per-user changes go to. Returns the user, or null when there is nobody to change.</summary>
        public static TargetUser ResolveUser(Logger log)
        {
            TargetUser u = UserHive.Resolve();
            if (!u.Usable) log.Warn(u.Problem ?? "No signed-in user - per-user settings skipped");
            else if (!u.IsCurrent || u.Problem != null) log.Warn(u.Problem ?? ("Per-user settings go to " + u.Name));
            else log.Detail("Per-user settings go to " + u.Name);
            return u.Usable ? u : null;
        }

        public static void DisableStartupApps(AppConfig c, TargetUser user, Logger log)
        {
            List<string> match = Startup.ParseKeywords(c.DemoStartupMatch);
            List<string> keep = Startup.ParseKeywords(c.DemoStartupKeep);
            if (match.Count == 0) { log.Info("Startup apps: no names to match - skipped"); return; }
            if (user == null) log.Warn("Only all-user startup items and scheduled tasks will be changed");

            int off = 0, already = 0, failed = 0;
            List<StartupItem> all = Startup.List(match, user ?? new TargetUser());
            log.Detail("Startup items found: " + all.Count + " (match: " + string.Join(", ", match) + " | keep: " + string.Join(", ", keep) + ")");
            foreach (StartupItem it in all)
            {
                if (!Startup.Matches(it, match))
                {
                    log.Debug("Not matched: " + it.Name + " (" + it.KindText + ", " + (it.Enabled ? "on" : "off") + ") " + it.Command);
                    continue;
                }
                string kept = Startup.KeptBy(it, keep);
                if (kept != null) { log.Detail("Kept (keep list '" + kept + "'): " + it.Name + " (" + it.KindText + ")"); continue; }
                if (!it.Enabled) { already++; continue; }
                string err = Startup.SetEnabled(it, false);
                if (err == null) { off++; log.Ok("Turned off: " + it.Name + " (" + it.KindText + ")"); }
                else { failed++; log.Warn("Could not turn off " + it.Name + " (" + it.KindText + "): " + err); }
            }
            if (off == 0 && failed == 0)
                log.Info("Startup apps: nothing to turn off" + (already > 0 ? " (" + already + " already off)" : " - no matches for: " + string.Join(", ", match)));
            else if (already > 0)
                log.Info(already + " matching item(s) were already off");
        }

        // ---------------- Windows tips and nags ----------------

        private static readonly string[] ContentDeliveryValues =
        {
            "SubscribedContent-310093Enabled",   // "Windows welcome experience" after updates
            "SubscribedContent-338389Enabled",   // tips, tricks and suggestions
            "SubscribedContent-338388Enabled",   // suggestions in Start
            "SubscribedContent-338387Enabled",   // fun facts and tips on the lock screen
            "SubscribedContent-353694Enabled",   // suggested content in Settings
            "SubscribedContent-353696Enabled",
            "SubscribedContent-353698Enabled",   // timeline suggestions
            "SystemPaneSuggestionsEnabled",
            "SoftLandingEnabled",
            "RotatingLockScreenOverlayEnabled"
        };

        public static void QuietWindows(TargetUser user, Logger log)
        {
            if (user == null) { log.Warn("Windows tips: no signed-in user to change - skipped"); return; }
            using (RegistryKey k = user.Root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager"))
                foreach (string v in ContentDeliveryValues)
                {
                    log.Debug("Set " + k.Name + "\\" + v + " = 0 (was " + (k.GetValue(v) ?? "not set") + ")");
                    k.SetValue(v, 0, RegistryValueKind.DWord);
                }
            // "Let's finish setting up your device" screen
            using (RegistryKey k = user.Root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement"))
                k.SetValue("ScoobeSystemSettingEnabled", 0, RegistryValueKind.DWord);
            log.Ok("Windows tips, suggestions and 'finish setting up' screens turned off for " + user.Name);
        }

        // ---------------- brightness ----------------

        public static void MaxBrightness(Logger log)
        {
            // Plugged-in brightness 100% and no auto-dimming, in the power plan...
            Proc.Run(log, "powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEONORMALLEVEL 100");
            Proc.Run(log, "powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_VIDEO ADAPTBRIGHT 0");
            Proc.Run(log, "powercfg.exe", "/setactive SCHEME_CURRENT");
            // ...and right now, on the built-in screen
            try
            {
                int n = 0;
                using (var cls = new ManagementClass(@"root\WMI", "WmiMonitorBrightnessMethods", null))
                    foreach (ManagementObject m in cls.GetInstances())
                        using (m) { m.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)100 }); n++; }
                if (n > 0) log.Ok("Screen brightness 100%, auto-dimming off (when plugged in)");
                else log.Info("No built-in screen to set brightness on (desktop PC?)");
            }
            catch (Exception ex)
            {
                log.Debug("WmiSetBrightness: " + ex.GetType().Name + " " + ex.Message);
                log.Info("Brightness set in the power plan; this screen can't be changed directly (desktop monitor?)");
            }
        }

        // ---------------- sign-in after sleep ----------------

        public static void NoSignInOnWake(TargetUser user, Logger log)
        {
            Proc.Run(log, "powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_NONE CONSOLELOCK 0");
            Proc.Run(log, "powercfg.exe", "/setdcvalueindex SCHEME_CURRENT SUB_NONE CONSOLELOCK 0");
            Proc.Run(log, "powercfg.exe", "/setactive SCHEME_CURRENT");
            // Windows 11 / Modern Standby: Settings > Accounts > Sign-in options > "Never"
            if (user != null)
                using (RegistryKey k = user.Root.CreateSubKey(@"Control Panel\Desktop"))
                    k.SetValue("DelayLockInterval", unchecked((int)0xFFFFFFFF), RegistryValueKind.DWord);
            log.Ok("No password needed when the laptop wakes up");
        }
    }
}
