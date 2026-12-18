using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace BalooAutoShutdown
{
    public enum StartupKind { RegistryRun, StartupFolder, StoreApp, ScheduledTask, Notifications }

    public sealed class StartupItem
    {
        public StartupKind Kind;
        public string Name = "";
        public string Command = "";
        public bool Enabled = true;
        public bool AllUsers;
        // where the on/off switch lives
        internal RegistryKey Root;
        internal string ApprovedKey;   // StartupApproved key (Run / Run32 / StartupFolder)
        internal string ValueName;     // value under it
        internal string StateKey;      // store-app task key / notifications key
        internal string TaskPath;      // scheduled task path

        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case StartupKind.RegistryRun: return "Startup (registry)";
                    case StartupKind.StartupFolder: return "Startup folder";
                    case StartupKind.StoreApp: return "Store app startup";
                    case StartupKind.ScheduledTask: return "Scheduled task";
                    default: return "Notifications";
                }
            }
        }

        /// <summary>Text the vendor keywords are matched against.</summary>
        public string MatchText { get { return Name + " " + Command; } }
    }

    /// <summary>
    /// Finds what starts with Windows and switches it on/off the same way
    /// Task Manager's Startup tab does (StartupApproved), so it is
    /// reversible and shows as "Disabled" in Task Manager. Nothing is deleted.
    /// Also covers Store apps (e.g. Lenovo Vantage), vendor scheduled tasks
    /// and app notifications (pop-ups).
    /// </summary>
    public static class Startup
    {
        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string Run32Key = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedBase = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        // Under HKCU\Software\Classes, i.e. TargetUser.Classes
        private const string StoreTasks = @"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
        private const string NotifyKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

        /// <summary>Per-user items come from 'user' (the person signed in), not necessarily this process's HKCU.</summary>
        public static List<StartupItem> List(IEnumerable<string> taskKeywords, TargetUser user)
        {
            var items = new List<StartupItem>();
            Try(() => AddRun(items, Registry.LocalMachine, RunKey, "Run", true));
            Try(() => AddRun(items, Registry.LocalMachine, Run32Key, "Run32", true));
            if (user.Usable) Try(() => AddRun(items, user.Root, RunKey, "Run", false));
            Try(() => AddFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Registry.LocalMachine, true));
            if (user.Usable)
            {
                Try(() => AddFolder(items, user.StartupFolder, user.Root, false));
                if (user.Classes != null) Try(() => AddStoreApps(items, user.Classes));
                Try(() => AddNotifications(items, user.Root));
            }
            Try(() => AddTasks(items, taskKeywords.ToList()));
            return items;
        }

        private static void Try(Action a)
        {
            try { a(); } catch (Exception) { /* one unreadable place must not hide the rest */ }
        }

        // ---------------- registry Run keys ----------------

        private static void AddRun(List<StartupItem> items, RegistryKey root, string key, string approvedName, bool allUsers)
        {
            using (RegistryKey k = root.OpenSubKey(key))
            {
                if (k == null) return;
                foreach (string name in k.GetValueNames())
                {
                    if (name.Length == 0) continue;
                    items.Add(new StartupItem
                    {
                        Kind = StartupKind.RegistryRun, Name = name, Command = Convert.ToString(k.GetValue(name)),
                        AllUsers = allUsers, Root = root, ApprovedKey = ApprovedBase + approvedName, ValueName = name,
                        Enabled = ApprovedEnabled(root, ApprovedBase + approvedName, name)
                    });
                }
            }
        }

        private static void AddFolder(List<StartupItem> items, string folder, RegistryKey root, bool allUsers)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (string f in Directory.GetFiles(folder))
            {
                string file = Path.GetFileName(f);
                if (file.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new StartupItem
                {
                    Kind = StartupKind.StartupFolder, Name = Path.GetFileNameWithoutExtension(f), Command = f,
                    AllUsers = allUsers, Root = root, ApprovedKey = ApprovedBase + "StartupFolder", ValueName = file,
                    Enabled = ApprovedEnabled(root, ApprovedBase + "StartupFolder", file)
                });
            }
        }

        // StartupApproved value: 12 bytes. First byte even = enabled, odd = disabled.
        // Missing value = enabled.
        private static bool ApprovedEnabled(RegistryKey root, string key, string name)
        {
            using (RegistryKey k = root.OpenSubKey(key))
            {
                byte[] b = k == null ? null : k.GetValue(name) as byte[];
                return b == null || b.Length == 0 || (b[0] & 1) == 0;
            }
        }

        // ---------------- Store apps (e.g. Lenovo Vantage) ----------------

        private static void AddStoreApps(List<StartupItem> items, RegistryKey classes)
        {
            using (RegistryKey baseKey = classes.OpenSubKey(StoreTasks))
            {
                if (baseKey == null) return;
                foreach (string pkg in baseKey.GetSubKeyNames())
                {
                    using (RegistryKey p = baseKey.OpenSubKey(pkg))
                    {
                        if (p == null) continue;
                        foreach (string task in p.GetSubKeyNames())
                        {
                            using (RegistryKey t = p.OpenSubKey(task))
                            {
                                object state = t == null ? null : t.GetValue("State");
                                if (!(state is int)) continue;
                                int st = (int)state;
                                items.Add(new StartupItem
                                {
                                    Kind = StartupKind.StoreApp, Name = FriendlyPackage(pkg), Command = pkg + " / " + task,
                                    Root = classes, StateKey = StoreTasks + "\\" + pkg + "\\" + task,
                                    // 0 disabled, 1 disabled by user, 2 enabled, 3 disabled by policy, 4 enabled by policy
                                    Enabled = st == 2 || st == 4
                                });
                            }
                        }
                    }
                }
            }
        }

        // ---------------- app notifications (pop-ups) ----------------

        private static void AddNotifications(List<StartupItem> items, RegistryKey root)
        {
            using (RegistryKey baseKey = root.OpenSubKey(NotifyKey))
            {
                if (baseKey == null) return;
                foreach (string app in baseKey.GetSubKeyNames())
                {
                    if (app.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase)) continue;   // Windows' own
                    using (RegistryKey k = baseKey.OpenSubKey(app))
                    {
                        object v = k == null ? null : k.GetValue("Enabled");
                        items.Add(new StartupItem
                        {
                            Kind = StartupKind.Notifications, Name = FriendlyPackage(app), Command = app,
                            Root = root, StateKey = NotifyKey + "\\" + app,
                            Enabled = !(v is int) || (int)v != 0
                        });
                    }
                }
            }
        }

        // "E046963F.LenovoCompanion_k1h2ywk1493x8!App" -> "LenovoCompanion"
        private static string FriendlyPackage(string id)
        {
            string s = id;
            int bang = s.IndexOf('!');
            if (bang > 0) s = s.Substring(0, bang);
            int us = s.LastIndexOf('_');
            if (us > 0 && s.Length - us == 14) s = s.Substring(0, us);   // publisher hash
            int dot = s.IndexOf('.');
            if (dot > 0 && dot < s.Length - 1 && s.Substring(0, dot).All(c => char.IsLetterOrDigit(c)) && s.Substring(0, dot).Any(char.IsDigit))
                s = s.Substring(dot + 1);                                 // publisher id like E046963F.
            return s;
        }

        // ---------------- vendor scheduled tasks ----------------

        private static void AddTasks(List<StartupItem> items, List<string> keywords)
        {
            if (keywords.Count == 0) return;
            Type t = Type.GetTypeFromProgID("Schedule.Service", false);
            if (t == null) return;
            dynamic svc = Activator.CreateInstance(t);
            dynamic root = null;
            try
            {
                svc.Connect();
                root = svc.GetFolder("\\");
                WalkTasks(root, items, keywords, 0);
            }
            finally { ShutdownTask.Release(root); ShutdownTask.Release(svc); }
        }

        private static void WalkTasks(dynamic folder, List<StartupItem> items, List<string> keywords, int depth)
        {
            if (depth > 6) return;
            string fpath = (string)folder.Path;
            // Windows' own tasks are never touched
            if (fpath.StartsWith("\\Microsoft", StringComparison.OrdinalIgnoreCase)) return;
            // Every COM object is released as soon as it's read: a PC has
            // hundreds of tasks, and each one otherwise stays alive until a GC.
            dynamic tasks = null, folders = null;
            try
            {
                tasks = folder.GetTasks(1);   // 1 = include hidden
                foreach (dynamic task in tasks)
                {
                    try
                    {
                        string path = (string)task.Path;
                        if (!keywords.Any(k => path.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        items.Add(new StartupItem
                        {
                            Kind = StartupKind.ScheduledTask, Name = (string)task.Name, Command = path,
                            AllUsers = true, TaskPath = path, Enabled = (bool)task.Enabled
                        });
                    }
                    finally { ShutdownTask.Release(task); }
                }
                folders = folder.GetFolders(0);
                foreach (dynamic sub in folders)
                {
                    try { WalkTasks(sub, items, keywords, depth + 1); }
                    finally { ShutdownTask.Release(sub); }
                }
            }
            catch (Exception) { }
            finally { ShutdownTask.Release(tasks); ShutdownTask.Release(folders); }
        }

        // ---------------- switching ----------------

        /// <summary>Turns an item on or off. Returns null on success, else why not.</summary>
        public static string SetEnabled(StartupItem it, bool enable)
        {
            try
            {
                switch (it.Kind)
                {
                    case StartupKind.RegistryRun:
                    case StartupKind.StartupFolder:
                        using (RegistryKey k = it.Root.CreateSubKey(it.ApprovedKey))
                        {
                            var b = new byte[12];
                            b[0] = (byte)(enable ? 0x02 : 0x03);
                            if (!enable) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
                            k.SetValue(it.ValueName, b, RegistryValueKind.Binary);
                        }
                        break;
                    case StartupKind.StoreApp:
                        using (RegistryKey k = it.Root.OpenSubKey(it.StateKey, true))
                        {
                            if (k == null) return "not found";
                            object cur = k.GetValue("State");
                            if (cur is int && ((int)cur == 3 || (int)cur == 4)) return "set by policy, can't change";
                            k.SetValue("State", enable ? 2 : 1, RegistryValueKind.DWord);
                        }
                        break;
                    case StartupKind.Notifications:
                        using (RegistryKey k = it.Root.CreateSubKey(it.StateKey))
                            k.SetValue("Enabled", enable ? 1 : 0, RegistryValueKind.DWord);
                        break;
                    case StartupKind.ScheduledTask:
                        SetTaskEnabled(it.TaskPath, enable);
                        break;
                }
                it.Enabled = enable;
                return null;
            }
            catch (UnauthorizedAccessException) { return "access denied (the app protects itself)"; }
            catch (Exception ex)
            {
                if ((uint)ex.HResult == 0x80070005) return "access denied (the app protects itself)";
                return ex.Message;
            }
        }

        private static void SetTaskEnabled(string path, bool enable)
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            dynamic root = null, task = null;
            try
            {
                svc.Connect();
                root = svc.GetFolder("\\");
                task = root.GetTask(path);
                task.Enabled = enable;
            }
            finally { ShutdownTask.Release(task); ShutdownTask.Release(root); ShutdownTask.Release(svc); }
        }

        public static bool Matches(StartupItem it, IEnumerable<string> keywords)
        {
            return keywords.Any(k => it.MatchText.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// The "keep" word that protects this item, or null. Keep words must
        /// match a whole word (CamelCase parts count, a plural 's' is fine), so
        /// "Intel" keeps "Intel Graphics" and "IntelGfx" but not
        /// "IntelligentCooling" or a McAfee "Intelligence" component.
        /// </summary>
        public static string KeptBy(StartupItem it, IEnumerable<string> keep)
        {
            string text = it.MatchText;
            foreach (string k in keep)
                if (ContainsWord(text, k)) return k;
            return null;
        }

        /// <summary>Matches the vendor list and is not protected by the keep list.</summary>
        public static bool IsTarget(StartupItem it, IEnumerable<string> match, IEnumerable<string> keep)
        {
            return Matches(it, match) && KeptBy(it, keep) == null;
        }

        public static bool ContainsWord(string text, string word)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(word)) return false;
            int from = 0;
            while (from <= text.Length - word.Length)
            {
                int i = text.IndexOf(word, from, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return false;
                int end = i + word.Length;
                if (end < text.Length && (text[end] == 's' || text[end] == 'S') && word[word.Length - 1] != 's'
                    && IsWordEnd(text, end + 1)) end++;   // plural: "Hotkeys"
                if (IsWordStart(text, i) && IsWordEnd(text, end)) return true;
                from = i + 1;
            }
            return false;
        }

        private static bool IsWordStart(string t, int i)
        {
            if (i == 0) return true;
            char p = t[i - 1], c = t[i];
            if (!char.IsLetterOrDigit(p)) return true;
            if (char.IsLower(p) && char.IsUpper(c)) return true;        // fooBar
            return char.IsDigit(p) != char.IsDigit(c);                   // x64Intel
        }

        private static bool IsWordEnd(string t, int end)
        {
            if (end >= t.Length) return true;
            char p = t[end - 1], c = t[end];
            if (!char.IsLetterOrDigit(c)) return true;
            if (char.IsUpper(c) && (char.IsLower(p) || char.IsUpper(p))) return true;   // IntelGfx, AMDRSServ
            return char.IsDigit(p) != char.IsDigit(c);                   // Intel64
        }

        public static List<string> ParseKeywords(string s)
        {
            return (s ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => x.Trim()).Where(x => x.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
