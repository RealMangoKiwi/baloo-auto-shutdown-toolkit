using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BalooAutoShutdown
{
    public sealed class WifiStatus
    {
        public bool AdapterFound;
        public bool Connected;
        public string Ssid = "";
        public string ProfileName = "";
        public string Problem;   // set when Windows refused to say
    }

    public sealed class WifiNetwork
    {
        public string Ssid = "";
        public string ProfileName = "";
        public int Signal;
        public override string ToString() { return Ssid; }
    }

    /// <summary>
    /// WiFi through the Windows Native WiFi API (wlanapi.dll). Unlike
    /// "netsh wlan", the answers don't depend on the Windows language.
    /// </summary>
    public static class Wifi
    {
        private const uint ERROR_ACCESS_DENIED = 5;
        private const uint ERROR_SERVICE_NOT_ACTIVE = 1062;
        private const int OPCODE_CURRENT_CONNECTION = 7;
        private const int STATE_CONNECTED = 1;
        private const int INTERFACE_INFO_SIZE = 532;      // WLAN_INTERFACE_INFO
        private const int AVAILABLE_NETWORK_SIZE = 628;   // WLAN_AVAILABLE_NETWORK
        private const int PROFILE_INFO_SIZE = 516;        // WLAN_PROFILE_INFO
        private const uint WLAN_PROFILE_GET_PLAINTEXT_KEY = 4;

        public const string LocationHint =
            "Windows is hiding WiFi details from apps. Turn on Location services: Settings > Privacy & security > Location.";

        // ---------------- status ----------------

        public static WifiStatus GetStatus()
        {
            var st = new WifiStatus();
            IntPtr h;
            if (!TryOpen(out h, st)) return st;
            try
            {
                foreach (Guid g in Interfaces(h))
                {
                    st.AdapterFound = true;
                    Guid gg = g;
                    int size;
                    IntPtr data;
                    uint r = WlanQueryInterface(h, ref gg, OPCODE_CURRENT_CONNECTION, IntPtr.Zero, out size, out data, IntPtr.Zero);
                    if (r == ERROR_ACCESS_DENIED) { st.Problem = LocationHint; continue; }
                    if (r != 0) continue;   // e.g. not connected
                    try
                    {
                        int state = Marshal.ReadInt32(data, 0);
                        string profile = Marshal.PtrToStringUni(IntPtr.Add(data, 8));
                        string ssid = ReadSsid(data, 520);
                        if (state == STATE_CONNECTED)
                        {
                            st.Connected = true;
                            st.Ssid = ssid;
                            st.ProfileName = profile ?? "";
                            return st;
                        }
                    }
                    finally { WlanFreeMemory(data); }
                }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            return st;
        }

        public static bool IsConnectedTo(string name)
        {
            WifiStatus st = GetStatus();
            return st.Connected && (st.Ssid == name || string.Equals(st.ProfileName, name, StringComparison.OrdinalIgnoreCase));
        }

        // ---------------- networks in range ----------------

        public static List<WifiNetwork> GetNetworks(bool scanFirst, out string problem)
        {
            problem = null;
            var list = new Dictionary<string, WifiNetwork>();
            IntPtr h;
            var st = new WifiStatus();
            if (!TryOpen(out h, st)) { problem = st.Problem; return new List<WifiNetwork>(); }
            try
            {
                List<Guid> ifs = Interfaces(h);
                if (ifs.Count == 0) { problem = "No WiFi adapter found."; return new List<WifiNetwork>(); }
                if (scanFirst)
                {
                    foreach (Guid g in ifs) { Guid gg = g; WlanScan(h, ref gg, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
                    Thread.Sleep(3000);   // scans finish in the background
                }
                foreach (Guid g in ifs)
                {
                    Guid gg = g;
                    IntPtr p;
                    uint r = WlanGetAvailableNetworkList(h, ref gg, 0, IntPtr.Zero, out p);
                    if (r == ERROR_ACCESS_DENIED) { problem = LocationHint; continue; }
                    if (r != 0) continue;
                    try
                    {
                        int n = Marshal.ReadInt32(p, 0);
                        for (int i = 0; i < n; i++)
                        {
                            IntPtr item = IntPtr.Add(p, 8 + i * AVAILABLE_NETWORK_SIZE);
                            string ssid = ReadSsid(item, 512);
                            if (string.IsNullOrEmpty(ssid)) continue;   // hidden network
                            var net = new WifiNetwork
                            {
                                Ssid = ssid,
                                ProfileName = Marshal.PtrToStringUni(item) ?? "",
                                Signal = Marshal.ReadInt32(item, 604)
                            };
                            WifiNetwork old;
                            if (!list.TryGetValue(ssid, out old) || net.Signal > old.Signal
                                || (old.ProfileName.Length == 0 && net.ProfileName.Length > 0))
                                list[ssid] = net;
                        }
                    }
                    finally { WlanFreeMemory(p); }
                }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            return list.Values.OrderByDescending(x => x.Signal).ToList();
        }

        public static List<string> GetProfileNames()
        {
            var names = new List<string>();
            IntPtr h;
            if (!TryOpen(out h, new WifiStatus())) return names;
            try
            {
                foreach (Guid g in Interfaces(h))
                {
                    Guid gg = g;
                    IntPtr p;
                    if (WlanGetProfileList(h, ref gg, IntPtr.Zero, out p) != 0) continue;
                    try
                    {
                        int n = Marshal.ReadInt32(p, 0);
                        for (int i = 0; i < n; i++)
                        {
                            string name = Marshal.PtrToStringUni(IntPtr.Add(p, 8 + i * PROFILE_INFO_SIZE));
                            if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
                        }
                    }
                    finally { WlanFreeMemory(p); }
                }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            return names;
        }

        // ---------------- changes ----------------

        /// <summary>Imports a profile XML for all users. Returns null on success, else the problem.</summary>
        public static string ImportProfile(string xmlPath)
        {
            string xml = File.ReadAllText(xmlPath);
            IntPtr h;
            var st = new WifiStatus();
            if (!TryOpen(out h, st)) return st.Problem ?? "WiFi service not available";
            try
            {
                List<Guid> ifs = Interfaces(h);
                if (ifs.Count == 0) return "No WiFi adapter found";
                string err = null;
                foreach (Guid g in ifs)
                {
                    Guid gg = g;
                    uint reason;
                    uint r = WlanSetProfile(h, ref gg, 0, xml, null, true, IntPtr.Zero, out reason);
                    if (r == 0) return null;
                    err = "WlanSetProfile error " + r + ", reason code " + reason;
                }
                return err;
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        /// <summary>Asks Windows to connect using a saved profile. Returns null if the request was accepted.</summary>
        public static string Connect(string profileName)
        {
            IntPtr h;
            var st = new WifiStatus();
            if (!TryOpen(out h, st)) return st.Problem ?? "WiFi service not available";
            try
            {
                List<Guid> ifs = Interfaces(h);
                if (ifs.Count == 0) return "No WiFi adapter found";
                string err = null;
                foreach (Guid g in ifs)
                {
                    Guid gg = g;
                    var p = new WLAN_CONNECTION_PARAMETERS
                    {
                        wlanConnectionMode = 0,   // use a saved profile
                        strProfile = profileName,
                        pDot11Ssid = IntPtr.Zero,
                        pDesiredBssidList = IntPtr.Zero,
                        dot11BssType = 1,         // infrastructure
                        dwFlags = 0
                    };
                    uint r = WlanConnect(h, ref gg, ref p, IntPtr.Zero);
                    if (r == 0) return null;
                    err = "WlanConnect error " + r + (r == 1168 ? " (no saved profile with that name)" : "");
                }
                return err;
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        /// <summary>
        /// Returns a saved profile as XML, with the password in plain text
        /// (needs admin). Null if there is no such profile; problem says why.
        /// </summary>
        public static string ExportProfile(string profileName, out string problem)
        {
            problem = null;
            IntPtr h;
            var st = new WifiStatus();
            if (!TryOpen(out h, st)) { problem = st.Problem ?? "WiFi service not available"; return null; }
            try
            {
                foreach (Guid g in Interfaces(h))
                {
                    Guid gg = g;
                    uint flags = WLAN_PROFILE_GET_PLAINTEXT_KEY;
                    uint access;
                    IntPtr xml;
                    uint r = WlanGetProfile(h, ref gg, profileName, IntPtr.Zero, out xml, ref flags, out access);
                    if (r != 0) { problem = r == 1168 ? "This PC has no saved WiFi profile called '" + profileName + "'." : "WlanGetProfile error " + r; continue; }
                    try { return Marshal.PtrToStringUni(xml); }
                    finally { WlanFreeMemory(xml); }
                }
                if (problem == null) problem = "No WiFi adapter found.";
                return null;
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        /// <summary>Finds the saved profile to use for a network name.</summary>
        public static string FindProfileFor(string ssid)
        {
            List<string> profiles = GetProfileNames();
            string exact = profiles.FirstOrDefault(p => string.Equals(p, ssid, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            string problem;
            WifiNetwork net = GetNetworks(false, out problem).FirstOrDefault(n => n.Ssid == ssid && n.ProfileName.Length > 0);
            return net != null ? net.ProfileName : null;
        }

        // ---------------- helpers ----------------

        private static bool TryOpen(out IntPtr h, WifiStatus st)
        {
            uint ver;
            uint r;
            try
            {
                r = WlanOpenHandle(2, IntPtr.Zero, out ver, out h);
            }
            catch (DllNotFoundException)
            {
                h = IntPtr.Zero;
                st.Problem = "This PC has no WiFi support installed.";
                return false;
            }
            if (r == 0) return true;
            st.Problem = r == ERROR_SERVICE_NOT_ACTIVE
                ? "WLAN AutoConfig service is not running (no WiFi adapter?)."
                : "Could not open WiFi (error " + r + ").";
            return false;
        }

        private static List<Guid> Interfaces(IntPtr h)
        {
            var res = new List<Guid>();
            IntPtr list;
            if (WlanEnumInterfaces(h, IntPtr.Zero, out list) != 0) return res;
            try
            {
                int n = Marshal.ReadInt32(list, 0);
                for (int i = 0; i < n; i++)
                    res.Add((Guid)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * INTERFACE_INFO_SIZE), typeof(Guid)));
            }
            finally { WlanFreeMemory(list); }
            return res;
        }

        // DOT11_SSID = { ULONG length; UCHAR ssid[32]; }
        private static string ReadSsid(IntPtr basePtr, int offset)
        {
            int len = Marshal.ReadInt32(basePtr, offset);
            if (len <= 0) return "";
            if (len > 32) len = 32;
            var bytes = new byte[len];
            Marshal.Copy(IntPtr.Add(basePtr, offset + 4), bytes, 0, len);
            return Encoding.UTF8.GetString(bytes);
        }

        // ---------------- wlanapi.dll ----------------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_CONNECTION_PARAMETERS
        {
            public int wlanConnectionMode;
            [MarshalAs(UnmanagedType.LPWStr)] public string strProfile;
            public IntPtr pDot11Ssid;
            public IntPtr pDesiredBssidList;
            public int dot11BssType;
            public uint dwFlags;
        }

        [DllImport("wlanapi.dll")]
        private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr pMemory);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanQueryInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, int opCode, IntPtr pReserved,
            out int pdwDataSize, out IntPtr ppData, IntPtr pWlanOpcodeValueType);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanScan(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pDot11Ssid, IntPtr pIeData, IntPtr pReserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetAvailableNetworkList(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags, IntPtr pReserved, out IntPtr ppAvailableNetworkList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetProfileList(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pReserved, out IntPtr ppProfileList);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint WlanSetProfile(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags, string strProfileXml,
            string strAllUserProfileSecurity, bool bOverwrite, IntPtr pReserved, out uint pdwReasonCode);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint WlanGetProfile(IntPtr hClientHandle, ref Guid pInterfaceGuid, string strProfileName, IntPtr pReserved,
            out IntPtr pstrProfileXml, ref uint pdwFlags, out uint pdwGrantedAccess);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanConnect(IntPtr hClientHandle, ref Guid pInterfaceGuid, ref WLAN_CONNECTION_PARAMETERS pConnectionParameters, IntPtr pReserved);
    }
}
