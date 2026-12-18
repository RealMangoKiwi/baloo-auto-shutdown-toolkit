using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace BalooAutoShutdown
{
    /// <summary>
    /// The person whose per-user settings the demo options change: whoever is
    /// signed in at the screen. That is not always the account the app runs
    /// as. When a staff member types a different admin's password into the
    /// Windows admin prompt, HKCU is that admin's profile, and changing it
    /// does nothing for the demo user.
    /// </summary>
    public sealed class TargetUser
    {
        /// <summary>DOMAIN\user, or "" when nobody can be changed.</summary>
        public string Name = "";
        public string Sid = "";
        /// <summary>The signed-in user is the account this app runs as.</summary>
        public bool IsCurrent;
        /// <summary>Equivalent of HKEY_CURRENT_USER for that user. Null = can't change per-user settings.</summary>
        public RegistryKey Root;
        /// <summary>Equivalent of HKEY_CURRENT_USER\Software\Classes (paths under it have no "Software\Classes\" prefix).</summary>
        public RegistryKey Classes;
        public string StartupFolder = "";
        /// <summary>Why Root is null, or a note worth logging.</summary>
        public string Problem;

        public bool Usable { get { return Root != null; } }
    }

    public static class UserHive
    {
        private static readonly object Gate = new object();
        private static TargetUser _cached;

        /// <summary>
        /// Finds the signed-in user. Registry keys stay open for the life of the
        /// app (one or two handles), because StartupItems keep a reference to
        /// them to switch items later.
        /// </summary>
        public static TargetUser Resolve()
        {
            lock (Gate)
            {
                string mySid, myName;
                bool iAmSystem;
                using (WindowsIdentity me = WindowsIdentity.GetCurrent())
                {
                    mySid = me.User != null ? me.User.Value : "";
                    myName = me.Name;
                    iAmSystem = me.IsSystem;
                }

                string consoleName = ConsoleUserName();
                string consoleSid = null;
                string lookupProblem = null;
                if (consoleName != null)
                {
                    try { consoleSid = new NTAccount(consoleName).Translate(typeof(SecurityIdentifier)).Value; }
                    catch (Exception ex) { lookupProblem = "could not look up '" + consoleName + "': " + ex.Message; }
                }

                // Nobody at the screen, or we can't tell who: only our own profile is safe to change
                if (consoleSid == null)
                {
                    if (iAmSystem)
                        return new TargetUser
                        {
                            Problem = "Running as SYSTEM and " + (lookupProblem ?? "nobody is signed in")
                                      + " - per-user settings skipped. Run the app while the demo user is signed in."
                        };
                    TargetUser self = Current(mySid);
                    if (lookupProblem != null) self.Problem = "Signed-in user unknown (" + lookupProblem + "); changing " + self.Name + " instead.";
                    return self;
                }

                if (string.Equals(consoleSid, mySid, StringComparison.OrdinalIgnoreCase))
                    return Current(mySid);

                if (_cached != null && _cached.Sid == consoleSid) return _cached;

                var t = new TargetUser { Name = consoleName, Sid = consoleSid, IsCurrent = false };
                try
                {
                    t.Root = Registry.Users.OpenSubKey(consoleSid, true);
                    t.Classes = Registry.Users.OpenSubKey(consoleSid + "_Classes", true);
                }
                catch (Exception ex)
                {
                    t.Root = null;
                    t.Problem = "Can't open the registry of " + consoleName + ": " + ex.Message;
                    return t;
                }
                if (t.Root == null)
                {
                    t.Problem = "The registry of " + consoleName + " is not loaded - per-user settings skipped.";
                    return t;
                }
                t.StartupFolder = StartupFolderOf(t.Root, consoleSid);
                t.Problem = "This app runs as " + myName + "; per-user settings go to the signed-in user " + consoleName + ".";
                _cached = t;
                return t;
            }
        }

        private static TargetUser Current(string sid)
        {
            RegistryKey classes = null;
            try { classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true); } catch (Exception) { }
            return new TargetUser
            {
                Name = Environment.UserDomainName + "\\" + Environment.UserName,
                Sid = sid,
                IsCurrent = true,
                Root = Registry.CurrentUser,
                Classes = classes,
                StartupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup)
            };
        }

        // "Shell Folders" holds the expanded paths Explorer last used; good enough
        // for another user, whose %APPDATA% we can't expand from this process.
        private static string StartupFolderOf(RegistryKey root, string sid)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders"))
                {
                    string p = k == null ? null : k.GetValue("Startup") as string;
                    if (!string.IsNullOrEmpty(p) && p.IndexOf('%') < 0) return p;
                }
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + sid))
                {
                    string profile = k == null ? null : Environment.ExpandEnvironmentVariables(Convert.ToString(k.GetValue("ProfileImagePath")));
                    if (!string.IsNullOrEmpty(profile))
                        return Path.Combine(profile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup");
                }
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>DOMAIN\user signed in at the physical screen, or null.</summary>
        private static string ConsoleUserName()
        {
            try
            {
                uint session = WTSGetActiveConsoleSessionId();
                if (session == 0xFFFFFFFF) return null;
                string user = Query(session, WTSUserName);
                if (string.IsNullOrEmpty(user)) return null;
                string domain = Query(session, WTSDomainName);
                return string.IsNullOrEmpty(domain) ? user : domain + "\\" + user;
            }
            catch (Exception)
            {
                return null;   // wtsapi32 missing (Server Core) etc.
            }
        }

        private static string Query(uint session, int infoClass)
        {
            IntPtr buf;
            uint bytes;
            if (!WTSQuerySessionInformationW(IntPtr.Zero, session, infoClass, out buf, out bytes) || buf == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(buf); }
            finally { WTSFreeMemory(buf); }
        }

        private const int WTSUserName = 5;
        private const int WTSDomainName = 7;

        [DllImport("kernel32.dll")]
        private static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSQuerySessionInformationW(IntPtr hServer, uint sessionId, int wtsInfoClass, out IntPtr ppBuffer, out uint pBytesReturned);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr pMemory);
    }
}
