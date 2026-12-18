using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BalooAutoShutdown
{
    /// <summary>What the PC can do for sleep, from Windows' own power capabilities.</summary>
    public sealed class PowerCaps
    {
        public bool S3;               // classic sleep available right now
        public bool S4;               // hibernate
        public bool HiberFile;
        public bool ModernStandby;    // "AoAc" (S0 low-power idle)
        public bool Batteries;
    }

    /// <summary>Static facts about the PC for the top of each log, read once and cached.</summary>
    public static class Diagnostics
    {
        private static readonly object Gate = new object();
        private static string _computer;   // "Lenovo 21K... | 16.0 GB | domain: x"
        private static bool? _partOfDomain;

        /// <summary>True for Active Directory domain members; null if WMI couldn't say. Cached: one WMI query per run.</summary>
        public static bool? PartOfDomain
        {
            get { ReadComputer(); return _partOfDomain; }
        }

        /// <summary>Writes everything worth knowing when reading someone else's log.</summary>
        public static void WriteHeader(Logger log, AppConfig c, string configPath)
        {
            var sw = Stopwatch.StartNew();
            var sb = new StringBuilder("Environment:");
            Add(sb, "app", () =>
            {
                string exe = Application.ExecutablePath;
                return Program.AppName + " " + FileVersionInfo.GetVersionInfo(exe).FileVersion + " | " + exe
                       + " | built " + File.GetLastWriteTime(exe).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                       + " | args: " + string.Join(" ", Environment.GetCommandLineArgs(), 1, Environment.GetCommandLineArgs().Length - 1);
            });
            Add(sb, "config", () => File.Exists(configPath)
                ? configPath + " | modified " + File.GetLastWriteTime(configPath).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                  + " | " + new FileInfo(configPath).Length + " bytes | " + c.LoadProblems.Count + " load problem(s)"
                : configPath + " (missing)");
            Add(sb, "windows", WindowsVersion);
            Add(sb, ".NET", () => "CLR " + Environment.Version + ", Framework release " + NetRelease()
                                  + " | " + (Environment.Is64BitProcess ? "64" : "32") + "-bit process on "
                                  + (Environment.Is64BitOperatingSystem ? "64" : "32") + "-bit Windows");
            Add(sb, "computer", () => { ReadComputer(); return Environment.MachineName + " | " + (_computer ?? "?"); });
            Add(sb, "account", () =>
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return id.Name + (id.IsSystem ? " (SYSTEM)" : "")
                           + " | admin " + new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)
                           + " | session " + Process.GetCurrentProcess().SessionId;
            });
            Add(sb, "language", () => "culture " + CultureInfo.CurrentCulture.Name + ", UI " + CultureInfo.CurrentUICulture.Name
                                      + ", OEM code page " + CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            Add(sb, "clock", () => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                                   + " local, " + DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " UTC | "
                                   + TimeZoneInfo.Local.Id + " | up " + Uptime());
            Add(sb, "power", () =>
            {
                PowerStatus p = SystemInformation.PowerStatus;
                string s = p.PowerLineStatus + " power";
                if ((p.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0)
                    s += ", battery " + (int)(p.BatteryLifePercent * 100) + "% (" + p.BatteryChargeStatus + ")";
                else s += ", no battery";
                PowerCaps caps = GetPowerCaps();
                if (caps != null)
                    s += " | sleep: " + (caps.ModernStandby ? "Modern Standby" : caps.S3 ? "S3" : "none")
                         + ", hibernate " + (caps.S4 && caps.HiberFile ? "on" : "off");
                return s;
            });
            Add(sb, "disk", () =>
            {
                var d = new DriveInfo(Path.GetPathRoot(AppConfig.BaseDir));
                return d.Name + " " + (d.AvailableFreeSpace / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB free";
            });
            Add(sb, "log", () => log.FilePath + (log.Verbose ? " | DEBUG detail on" : ""));
            log.Detail(sb.ToString());
            log.Detail("time: environment check " + Logger.Ms(sw.Elapsed.TotalMilliseconds));
        }

        // One failing fact must not lose the others
        private static void Add(StringBuilder sb, string name, Func<string> get)
        {
            string v;
            try { v = get(); } catch (Exception ex) { v = "? (" + ex.Message + ")"; }
            sb.Append("\n  " + name.PadRight(9) + v);
        }

        private static string WindowsVersion()
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (k == null) return Environment.OSVersion.VersionString;
                string product = Convert.ToString(k.GetValue("ProductName"));
                string build = Convert.ToString(k.GetValue("CurrentBuild"));
                // Windows 11 still says "Windows 10" in ProductName
                int b;
                if (int.TryParse(build, out b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");
                return product + " " + k.GetValue("DisplayVersion", k.GetValue("ReleaseId", "")) + " (build " + build + "." + k.GetValue("UBR", 0)
                       + ", " + k.GetValue("EditionID", "") + ")";
            }
        }

        private static string NetRelease()
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                return k == null ? "?" : Convert.ToString(k.GetValue("Release"));
        }

        private static string Uptime()
        {
            TimeSpan t = TimeSpan.FromMilliseconds(GetTickCount64());
            return (int)t.TotalDays + "d " + t.Hours + "h " + t.Minutes + "m";
        }

        private static void ReadComputer()
        {
            lock (Gate)
            {
                if (_computer != null) return;
                try
                {
                    using (var q = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory, PartOfDomain, Domain FROM Win32_ComputerSystem"))
                    using (ManagementObjectCollection all = q.Get())
                        foreach (ManagementObject o in all)
                            using (o)
                            {
                                bool dom = o["PartOfDomain"] is bool && (bool)o["PartOfDomain"];
                                _partOfDomain = dom;
                                ulong ram = o["TotalPhysicalMemory"] is ulong ? (ulong)o["TotalPhysicalMemory"] : 0;
                                _computer = (Convert.ToString(o["Manufacturer"]) + " " + Convert.ToString(o["Model"])).Trim()
                                            + " | " + (ram / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB RAM, "
                                            + Environment.ProcessorCount + " CPU threads | "
                                            + (dom ? "domain " + o["Domain"] : "workgroup " + o["Domain"]);
                            }
                }
                catch (Exception ex)
                {
                    _computer = "WMI unavailable: " + ex.Message;
                }
            }
        }

        // ---------------- power capabilities ----------------

        /// <summary>Null if Windows wouldn't say.</summary>
        public static PowerCaps GetPowerCaps()
        {
            var buf = new byte[SizeOfPowerCapabilities];
            try
            {
                if (CallNtPowerInformation(SystemPowerCapabilities, IntPtr.Zero, 0, buf, (uint)buf.Length) != 0) return null;
            }
            catch (Exception) { return null; }
            // SYSTEM_POWER_CAPABILITIES: one byte per flag, in this order
            return new PowerCaps
            {
                S3 = buf[5] != 0,
                S4 = buf[6] != 0,
                HiberFile = buf[8] != 0,
                ModernStandby = buf[20] != 0,
                Batteries = buf[30] != 0
            };
        }

        /// <summary>
        /// Whether the firmware defines classic S3 sleep (an "_S3_" object in the
        /// ACPI DSDT table). With Modern Standby on, Windows reports S3 as
        /// unavailable even when the firmware has it, so this is the only way to
        /// tell "turned off" from "doesn't exist". Null = couldn't read the table.
        /// </summary>
        public static bool? FirmwareHasS3()
        {
            try
            {
                uint provider = 0x41435049;                                      // 'ACPI'
                uint table = BitConverter.ToUInt32(Encoding.ASCII.GetBytes("DSDT"), 0);
                uint size = GetSystemFirmwareTable(provider, table, IntPtr.Zero, 0);
                if (size == 0 || size > 16 * 1024 * 1024) return null;
                IntPtr mem = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (GetSystemFirmwareTable(provider, table, mem, size) != size) return null;
                    var data = new byte[size];
                    Marshal.Copy(mem, data, 0, (int)size);
                    byte[] needle = Encoding.ASCII.GetBytes("_S3_");
                    for (int i = 0; i + needle.Length <= data.Length; i++)
                        if (data[i] == needle[0] && data[i + 1] == needle[1] && data[i + 2] == needle[2] && data[i + 3] == needle[3])
                            return true;
                    return false;
                }
                finally { Marshal.FreeHGlobal(mem); }
            }
            catch (Exception) { return null; }
        }

        private const int SystemPowerCapabilities = 4;
        private const int SizeOfPowerCapabilities = 76;

        [DllImport("powrprof.dll")]
        private static extern uint CallNtPowerInformation(int informationLevel, IntPtr inputBuffer, uint inputBufferLength,
            [Out] byte[] outputBuffer, uint outputBufferLength);

        [DllImport("kernel32.dll")]
        private static extern uint GetSystemFirmwareTable(uint firmwareTableProviderSignature, uint firmwareTableId, IntPtr buffer, uint bufferSize);

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();
    }
}
