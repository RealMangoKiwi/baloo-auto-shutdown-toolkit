using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace BalooAutoShutdown
{
    /// <summary>
    /// Builds a folder to copy to other PCs: the app, these settings, the
    /// WiFi profile, and two double-click scripts (install, check status).
    /// </summary>
    public static class Deploy
    {
        public const string InstallScript = "Install on this PC.cmd";
        public const string StatusScript = "Check status.cmd";
        public const string SecurityNote = "READ ME FIRST - security.txt";

        /// <summary>
        /// Returns the files written. includeWifi = false leaves the WiFi
        /// password file out (PCs then need the network saved some other way).
        /// </summary>
        public static List<string> CreatePackage(string targetDir, AppConfig c, bool includeWifi)
        {
            Directory.CreateDirectory(targetDir);
            var written = new List<string>();
            string exe = Application.ExecutablePath;

            Copy(exe, Path.Combine(targetDir, Path.GetFileName(exe)), written);
            Copy(exe + ".config", Path.Combine(targetDir, Path.GetFileName(exe) + ".config"), written);
            string readme = Path.Combine(AppConfig.BaseDir, "README.md");
            if (File.Exists(readme)) Copy(readme, Path.Combine(targetDir, "README.md"), written);

            // The WiFi profile goes next to the app as wifi.xml
            string oldXml = c.WifiXmlFile;
            string oldLogs = c.LogsFolder;
            try
            {
                string xml = c.WifiXmlPath;
                if (includeWifi && xml.Length > 0 && File.Exists(xml))
                {
                    Copy(xml, Path.Combine(targetDir, "wifi.xml"), written);
                    c.WifiXmlFile = "wifi.xml";
                }
                else if (!includeWifi) c.WifiXmlFile = "";
                // A full logs path from this PC may not exist elsewhere
                if (Path.IsPathRooted(c.LogsFolder ?? "")) c.LogsFolder = "logs";
                string cfg = Path.Combine(targetDir, "config.ini");
                c.Save(cfg);
                written.Add(cfg);
            }
            finally
            {
                c.WifiXmlFile = oldXml;
                c.LogsFolder = oldLogs;
            }

            string exeName = Path.GetFileName(exe);
            WriteScript(Path.Combine(targetDir, InstallScript), "install", string.Join("\r\n", new[]
            {
                "echo Setting up automatic shutdown on %COMPUTERNAME% ...",
                "echo.",
                "\"%~dp0" + exeName + "\" /silent",
                "set \"rc=%errorlevel%\"",
                "echo.",
                "if \"%rc%\"==\"0\" echo DONE - automatic shutdown is set up on this PC.",
                "if \"%rc%\"==\"1\" echo PROBLEM - setup ran, but NO shutdown is scheduled. See the logs folder.",
                "if \"%rc%\"==\"2\" echo PROBLEM - config.ini is missing or has errors. See the logs folder.",
                "if \"%rc%\"==\"3\" echo PROBLEM - unexpected error. See the crash_*.txt file in the logs folder.",
                "if \"%rc%\"==\"5\" echo PROBLEM - not running as administrator.",
                "echo.",
                "\"%~dp0" + exeName + "\" /status"
            }), written);
            WriteScript(Path.Combine(targetDir, StatusScript), "status", "\"%~dp0" + exeName + "\" /status", written);
            WriteSecurityNote(Path.Combine(targetDir, SecurityNote), written.Exists(f => Path.GetFileName(f) == "wifi.xml"), written);
            return written;
        }

        // The install script runs whatever .exe is next to it, as administrator.
        // Whoever can change this folder can run anything on every PC it is
        // installed on. The code can't prevent that, so the folder says so.
        private static void WriteSecurityNote(string path, bool hasWifi, List<string> written)
        {
            var lines = new List<string>
            {
                "Baloo's Auto Shutdown Toolkit - deployment folder",
                "",
                "1. 'Install on this PC.cmd' runs the program in this folder as administrator.",
                "   Anyone who can change files in this folder can make it run anything,",
                "   with full rights, on every PC you install it on.",
                "   - Keep it on a USB stick you hold, or a network share that only IT can write to.",
                "   - Do not leave it in a shared folder where store staff can save files.",
                "   - On a share, open it by its \\\\server\\share path, not a mapped drive letter:",
                "     the admin prompt starts a session where mapped drives don't exist."
            };
            if (hasWifi)
            {
                lines.Add("");
                lines.Add("2. wifi.xml contains the WiFi password in plain text.");
                lines.Add("   Anyone who can read this folder can read the password.");
                lines.Add("   Delete the folder (or wifi.xml) when you have finished installing.");
            }
            File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
            written.Add(path);
        }

        private static void Copy(string from, string to, List<string> written)
        {
            if (!File.Exists(from)) return;
            if (!string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
                File.Copy(from, to, true);
            written.Add(to);
        }

        // Batch wrapper that asks for admin rights itself, then runs 'body'
        private static void WriteScript(string path, string what, string body, List<string> written)
        {
            string text = string.Join("\r\n", new[]
            {
                // No delayed expansion: it would strip any '!' from the folder path
                "@echo off",
                "setlocal",
                "title Baloo's Auto Shutdown Toolkit - " + what,
                "fltmc >nul 2>&1 || goto :elevate",   // unlike net session, works with the Server service off
                "pushd \"%~dp0\"",   // cd /d can't enter a \\server\share path
                body,
                "echo.",
                "pause",
                "exit /b",
                ":elevate",
                "echo Asking for administrator rights...",
                "set \"_self=%~f0\"",
                "powershell -NoProfile -ExecutionPolicy Bypass -Command \"Start-Process -FilePath '%_self:'=''%' -Verb RunAs\"",
                "exit /b",
                ""
            });
            File.WriteAllText(path, text, new UTF8Encoding(false));
            written.Add(path);
        }
    }
}
