// NetDot - a tray dot that answers two questions at a glance.
//
//   Centre dot   GREEN  the internet answered in the latest check (one check every 5 seconds)
//                RED    it did not (no ping reply from 1.1.1.1 or 8.8.8.8, and no TCP connection either)
//                GREY   still checking (only for a moment after NetDot starts)
//   Ring         the Wi-Fi you are on: a colour picked by the first letter of the network's name,
//                A = Amethyst, B = Blue, C = Caramel ... Z = Zambezi (full list in Palette below).
//                No ring     -> not on Wi-Fi (Ethernet, or disconnected); the dot is bigger then
//                White ring  -> on Wi-Fi, but Windows did not reveal the network's name
//
// Hover over the dot for details; click it for the menu.
//
// Install.cmd builds this file with the C# compiler that ships inside Windows (.NET Framework 4.x),
// so the code sticks to C# 5. To change a setting, edit Config below and run Install.cmd again.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NetDot")]
[assembly: AssemblyDescription("Tray dot: is the internet up, and which Wi-Fi am I on")]
[assembly: AssemblyProduct("NetDot")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace NetDot
{
    static class Config
    {
        public const string AppName = "NetDot";
        public const int CheckEveryMs = 5000;

        // Pinged in order; the first reply wins (Cloudflare and Google public DNS).
        public static readonly string[] PingTargets = { "1.1.1.1", "8.8.8.8" };
        public const int PingTimeoutMs = 1000;

        // Some networks block ping, so a plain TCP connection is the last try before calling it offline.
        public const string TcpTarget = "1.1.1.1";
        public const int TcpPort = 443;
        public const int TcpTimeoutMs = 1500;

        // Centre dot: the internet
        public static readonly Color Online = Color.FromArgb(0x22, 0xC5, 0x5E);
        public static readonly Color Offline = Color.FromArgb(0xEF, 0x44, 0x44);
        public static readonly Color Checking = Color.FromArgb(0x9C, 0xA3, 0xAF);

        // Ring: the Wi-Fi (its colour comes from Palette), plus the lines that keep it readable
        public static readonly Color NameHidden = Color.White;
        public static readonly Color Separator = Color.FromArgb(0x1C, 0x1C, 0x1C);            // between ring and dot
        public static readonly Color EdgeOnDarkTaskbar = Color.FromArgb(150, 255, 255, 255); // so dark rings show
        public static readonly Color EdgeOnLightTaskbar = Color.FromArgb(120, 0, 0, 0);      // so pale rings show
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool firstInstance;
            Mutex single;
            try { single = new Mutex(true, @"Local\NetDot.Tray", out firstInstance); }
            catch (UnauthorizedAccessException) { return; } // another copy is running as administrator
            using (single)
            {
                if (!firstInstance) return; // already running
                try { Native.SetProcessDPIAware(); } catch (Exception) { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Application.Run(new TrayApp());
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // One check = is the internet reachable + which Wi-Fi are we on. Runs on a worker thread.
    // ---------------------------------------------------------------------------------------------

    sealed class CheckResult
    {
        public int Id;
        public DateTime At;
        public bool Online;
        public long LatencyMs = -1;
        public string Via;
        public bool OnWifi;
        public string WifiName;     // null when Windows did not reveal it
        public bool NameHidden;     // on Wi-Fi, but the name could not be read
    }

    static class Checker
    {
        public static volatile bool NetworkChanged;

        // Reading the Wi-Fi name counts as location use on Windows 11, so it's re-read only when the
        // Wi-Fi adapter's addresses change (i.e. you switched networks) or every 10 minutes - not every 5 s.
        static string wifiFingerprint;
        static DateTime wifiReadAt;
        static bool cachedOnWifi, cachedNameHidden;
        static string cachedWifiName;

        public static CheckResult Run(int id)
        {
            CheckResult r = new CheckResult();
            r.Id = id;
            r.At = DateTime.Now;
            CheckInternet(r);
            CheckWifi(r);
            return r;
        }

        static void CheckInternet(CheckResult r)
        {
            foreach (string host in Config.PingTargets)
            {
                try
                {
                    using (Ping ping = new Ping())
                    {
                        PingReply reply = ping.Send(host, Config.PingTimeoutMs);
                        if (reply != null && reply.Status == IPStatus.Success)
                        {
                            r.Online = true;
                            r.LatencyMs = reply.RoundtripTime;
                            r.Via = host;
                            return;
                        }
                    }
                }
                catch (Exception) { } // no route, adapter down... try the next target
            }

            try
            {
                using (TcpClient tcp = new TcpClient())
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    IAsyncResult ar = tcp.BeginConnect(Config.TcpTarget, Config.TcpPort, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(Config.TcpTimeoutMs) && tcp.Connected)
                    {
                        tcp.EndConnect(ar);
                        r.Online = true;
                        r.LatencyMs = sw.ElapsedMilliseconds;
                        r.Via = "TCP " + Config.TcpTarget + ":" + Config.TcpPort;
                    }
                }
            }
            catch (Exception) { }
        }

        static void CheckWifi(CheckResult r)
        {
            string fingerprint = WifiFingerprint();
            bool upToDate = fingerprint != null && fingerprint == wifiFingerprint && !NetworkChanged
                            && (DateTime.UtcNow - wifiReadAt).TotalMinutes < 10;
            if (!upToDate)
            {
                NetworkChanged = false;
                ReadWifi(out cachedOnWifi, out cachedWifiName, out cachedNameHidden);
                wifiFingerprint = fingerprint;
                wifiReadAt = DateTime.UtcNow;
            }
            r.OnWifi = cachedOnWifi;
            r.WifiName = cachedWifiName;
            r.NameHidden = cachedNameHidden;
        }

        static void ReadWifi(out bool onWifi, out string name, out bool nameHidden)
        {
            onWifi = false;
            name = null;
            nameHidden = false;

            string ssid;
            Guid ifGuid;
            WlanState state = Wlan.Query(out ssid, out ifGuid);
            if (state == WlanState.Connected)
            {
                onWifi = true;
                name = ssid;
                return;
            }
            if (state == WlanState.NotConnected) return;

            // Windows 11 24H2+ withholds the Wi-Fi name from apps when location access is off, and the
            // Wi-Fi API can also just fail. Fall back to the network profile name, which Windows takes
            // from the SSID (a duplicate gets a " 2" suffix, which doesn't change the first letter).
            NetworkInterface wifi = FindWifiAdapter(ifGuid);
            if (wifi == null && state != WlanState.Denied) return;
            onWifi = true;
            name = wifi == null ? null : ProfileName(wifi.Name);
            nameHidden = name == null;
        }

        // Cheap summary of the connected Wi-Fi adapters (no location access needed). It changes when you
        // connect, disconnect or switch networks.
        static string WifiFingerprint()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    IPInterfaceProperties ip = ni.GetIPProperties();
                    sb.Append(ni.Id).Append('|').Append(ip.DnsSuffix).Append('|');
                    foreach (GatewayIPAddressInformation gateway in ip.GatewayAddresses)
                        sb.Append(gateway.Address).Append(',');
                    sb.Append('|');
                    foreach (UnicastIPAddressInformation address in ip.UnicastAddresses)
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork)
                            sb.Append(address.Address).Append(',');
                    sb.Append(';');
                }
                return sb.ToString();
            }
            catch (Exception) { return null; } // forces a fresh read
        }

        static NetworkInterface FindWifiAdapter(Guid preferred)
        {
            string want = preferred == Guid.Empty ? null : preferred.ToString("B");
            NetworkInterface fallback = null;
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (want != null && string.Equals(ni.Id, want, StringComparison.OrdinalIgnoreCase)) return ni;
                if (fallback == null && HasGateway(ni)) fallback = ni;
            }
            return fallback;
        }

        static bool HasGateway(NetworkInterface ni)
        {
            try { return ni.GetIPProperties().GatewayAddresses.Count > 0; }
            catch (Exception) { return false; }
        }

        static string ProfileName(string alias)
        {
            string name = null;
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\StandardCimv2");
                ObjectQuery query = new ObjectQuery("SELECT Name, InterfaceAlias FROM MSFT_NetConnectionProfile");
                System.Management.EnumerationOptions options = new System.Management.EnumerationOptions();
                options.Timeout = TimeSpan.FromSeconds(3);
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query, options))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementBaseObject mo in results)
                    {
                        using (mo)
                        {
                            if (name == null && string.Equals(mo["InterfaceAlias"] as string, alias, StringComparison.OrdinalIgnoreCase))
                                name = mo["Name"] as string;
                        }
                    }
                }
            }
            catch (Exception) { }
            return string.IsNullOrEmpty(name) ? null : name;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Native Wi-Fi API (wlanapi.dll): the SSID of the connected network.
    // Structures are read by byte offset instead of declaring them in full.
    // ---------------------------------------------------------------------------------------------

    enum WlanState { Connected, NotConnected, Denied, Unavailable }

    static class Wlan
    {
        [DllImport("wlanapi.dll")]
        static extern int WlanOpenHandle(int clientVersion, IntPtr reserved, out int negotiatedVersion, out IntPtr clientHandle);
        [DllImport("wlanapi.dll")]
        static extern int WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        static extern int WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);
        [DllImport("wlanapi.dll")]
        static extern int WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved,
                                             out int dataSize, out IntPtr data, out int opcodeValueType);
        [DllImport("wlanapi.dll")]
        static extern void WlanFreeMemory(IntPtr memory);

        const int ErrorAccessDenied = 5;
        const int OpcodeCurrentConnection = 7;   // wlan_intf_opcode_current_connection
        const int StateConnected = 1;            // wlan_interface_state_connected
        const int ListHeaderSize = 8;            // WLAN_INTERFACE_INFO_LIST: dwNumberOfItems, dwIndex
        const int InterfaceInfoSize = 532;       // WLAN_INTERFACE_INFO: GUID(16) + WCHAR[256] + state(4)
        const int InterfaceStateOffset = 528;
        const int ProfileNameOffset = 8;         // WLAN_CONNECTION_ATTRIBUTES.strProfileName
        const int SsidLengthOffset = 520;        // ...wlanAssociationAttributes.dot11Ssid.uSSIDLength
        const int SsidBytesOffset = 524;         // ...wlanAssociationAttributes.dot11Ssid.ucSSID[32]

        public static WlanState Query(out string ssid, out Guid connectedInterface)
        {
            ssid = null;
            connectedInterface = Guid.Empty;
            IntPtr client = IntPtr.Zero, list = IntPtr.Zero;
            try
            {
                int version;
                if (WlanOpenHandle(2, IntPtr.Zero, out version, out client) != 0) return WlanState.Unavailable;
                if (WlanEnumInterfaces(client, IntPtr.Zero, out list) != 0) return WlanState.Unavailable;

                WlanState result = WlanState.NotConnected;
                int count = Marshal.ReadInt32(list, 0);
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = Offset(list, ListHeaderSize + i * InterfaceInfoSize);
                    if (Marshal.ReadInt32(item, InterfaceStateOffset) != StateConnected) continue;

                    byte[] guidBytes = new byte[16];
                    Marshal.Copy(item, guidBytes, 0, 16);
                    Guid guid = new Guid(guidBytes);
                    connectedInterface = guid;

                    int size, valueType;
                    IntPtr data;
                    int rc = WlanQueryInterface(client, ref guid, OpcodeCurrentConnection, IntPtr.Zero, out size, out data, out valueType);
                    if (rc != 0)
                    {
                        result = rc == ErrorAccessDenied ? WlanState.Denied : WlanState.Unavailable;
                        continue;
                    }
                    string name = null;
                    try
                    {
                        int length = Marshal.ReadInt32(data, SsidLengthOffset);
                        if (length > 0 && length <= 32)
                        {
                            byte[] bytes = new byte[length];
                            Marshal.Copy(Offset(data, SsidBytesOffset), bytes, 0, length);
                            name = Encoding.UTF8.GetString(bytes);
                        }
                        if (string.IsNullOrEmpty(name)) name = Marshal.PtrToStringUni(Offset(data, ProfileNameOffset));
                    }
                    finally { WlanFreeMemory(data); }

                    if (!string.IsNullOrEmpty(name))
                    {
                        ssid = name;
                        return WlanState.Connected;
                    }
                    result = WlanState.Denied; // connected, but the name was withheld
                }
                return result;
            }
            catch (Exception) { return WlanState.Unavailable; } // e.g. no wlanapi.dll on this machine
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                if (client != IntPtr.Zero) WlanCloseHandle(client, IntPtr.Zero);
            }
        }

        static IntPtr Offset(IntPtr p, int bytes) { return new IntPtr(p.ToInt64() + bytes); }
    }

    // ---------------------------------------------------------------------------------------------
    // Letter -> colour. Paul Green-Armytage's "colour alphabet" (2010): 26 colours picked to be told
    // apart as easily as possible, each named with its own letter. Green (G), Red (R) and Zinnia (Z)
    // looked too much like the green/red status dot, so they're swapped for Glacier, Reef and Zambezi,
    // and Ebony (E) is now Elderberry because a near-black ring disappears on a dark taskbar.
    // ---------------------------------------------------------------------------------------------

    static class Palette
    {
        public static readonly string[] Names = {
            "Amethyst", "Blue", "Caramel", "Damson", "Elderberry", "Forest", "Glacier", "Honeydew", "Iron",
            "Jade", "Khaki", "Lime", "Mallow", "Navy", "Orpiment", "Pink", "Quagmire", "Reef",
            "Sky", "Turquoise", "Uranium", "Violet", "Wine", "Xanthin", "Yellow", "Zambezi" };

        static readonly int[] Rgb = {
            0xF0A3FF, 0x0075DC, 0x993F00, 0x4C005C, 0x8870B0, 0x005C31, 0x96C3FF, 0xFFCC99, 0x808080,
            0x94FFB5, 0x8F7C00, 0x9DCC00, 0xC20088, 0x003380, 0xFFA405, 0xFFA8BB, 0x426600, 0x005A69,
            0x5EF1F2, 0x00998F, 0xE0FF66, 0x740AFF, 0x990000, 0xFFFF80, 0xFFE100, 0x685558 };

        public static Color ForIndex(int i)
        {
            int v = Rgb[i];
            return Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
        }

        // Ring colour for a Wi-Fi name, plus a short label for the menu such as "J - Jade".
        public static Color For(string wifiName, Overrides overrides, out string label)
        {
            Color custom;
            if (overrides.TryGetName(wifiName, out custom))
            {
                label = "your colour";
                return custom;
            }
            char first = FirstCharacter(wifiName);
            if (first == '\0')
            {
                label = "no name";
                return Config.NameHidden;
            }
            string letter = first.ToString();
            if (overrides.TryGetLetter(first, out custom))
            {
                label = letter + " \u00B7 your colour";
                return custom;
            }
            if (first >= 'A' && first <= 'Z')
            {
                label = letter + " \u00B7 " + Names[first - 'A'];
                return ForIndex(first - 'A');
            }
            int i = first % 26; // digits and non-Latin letters borrow one of the 26 colours
            label = letter + " \u00B7 " + Names[i] + " (shared)";
            return ForIndex(i);
        }

        // First letter or digit of the name, upper-cased; leading symbols and spaces are skipped.
        static char FirstCharacter(string s)
        {
            if (string.IsNullOrEmpty(s)) return '\0';
            foreach (char ch in s)
                if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch);
            return s[0];
        }
    }

    // Optional colors.txt next to NetDot.exe:  <Wi-Fi name>=#RRGGBB  or  <letter>=#RRGGBB
    sealed class Overrides
    {
        public const string Template =
            "# NetDot colour overrides (optional)\r\n" +
            "#\r\n" +
            "# The ring normally takes its colour from the first letter of the Wi-Fi name.\r\n" +
            "# Add lines below to choose your own. NetDot picks up changes within 5 seconds of saving.\r\n" +
            "#\r\n" +
            "#   Wi-Fi name=#RRGGBB    one exact network (names are case-sensitive)\r\n" +
            "#   X=#RRGGBB             every network whose name starts with that letter\r\n" +
            "#\r\n" +
            "# Examples - delete the # at the start of a line to use it:\r\n" +
            "# Home_5G=#00BFFF\r\n" +
            "# Office WiFi=#FF00FF\r\n" +
            "# Q=#FF8C00\r\n";

        public readonly string FilePath;
        DateTime stamp = DateTime.MinValue;
        Dictionary<string, Color> names = new Dictionary<string, Color>(StringComparer.Ordinal);
        Dictionary<char, Color> letters = new Dictionary<char, Color>();

        public Overrides(string filePath) { FilePath = filePath; }

        public bool TryGetName(string name, out Color c)
        {
            c = Color.Empty;
            return name != null && names.TryGetValue(name, out c);
        }

        public bool TryGetLetter(char letter, out Color c) { return letters.TryGetValue(letter, out c); }

        public void ReloadIfChanged()
        {
            DateTime t;
            try { t = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue; }
            catch (Exception) { return; }
            if (t == stamp) return;

            Dictionary<string, Color> n = new Dictionary<string, Color>(StringComparer.Ordinal);
            Dictionary<char, Color> l = new Dictionary<char, Color>();
            if (t != DateTime.MinValue)
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(FilePath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                        int eq = line.LastIndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        Color c;
                        if (key.Length == 0 || !TryParseColor(line.Substring(eq + 1).Trim(), out c)) continue;
                        if (key.Length == 1) l[char.ToUpperInvariant(key[0])] = c;
                        else n[key] = c;
                    }
                }
                catch (Exception) { return; } // file busy (e.g. mid-save): try again on the next check
            }
            names = n;
            letters = l;
            stamp = t;
        }

        static bool TryParseColor(string s, out Color c)
        {
            c = Color.Empty;
            if (s.StartsWith("#")) s = s.Substring(1);
            int v;
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
            return true;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Drawing the dot: Wi-Fi colour ring with a thin outline, dark separator, status dot in the middle.
    // Sizes are in units of size/16, i.e. in pixels at 100% display scaling.
    // ---------------------------------------------------------------------------------------------

    static class Dot
    {
        // hasRing false = not on Wi-Fi: no ring at all and a bigger dot, so it can't be mistaken for a
        // dark ring on a dark taskbar or a pale ring on a light one.
        public static Bitmap Draw(int size, Color status, bool hasRing, Color ring, bool lightTaskbar)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                Prepare(g);
                float mid = size / 2f, unit = size / 16f;
                float outer = mid - unit * 0.25f;
                float dot = unit * 3f;
                if (hasRing)
                {
                    Fill(g, ring, mid, outer);
                    Outline(g, lightTaskbar ? Config.EdgeOnLightTaskbar : Config.EdgeOnDarkTaskbar, mid, outer, unit);
                    Fill(g, Config.Separator, mid, dot + unit);
                    Fill(g, status, mid, dot);
                }
                else Fill(g, status, mid, unit * 4.5f);
            }
            return bmp;
        }

        // A plain coloured disc for the menu. Menus are light, so its outline is dark.
        public static Bitmap Disc(int size, Color color)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                Prepare(g);
                float mid = size / 2f, unit = size / 16f;
                float outer = mid - unit * 1.5f;
                Fill(g, color, mid, outer);
                Outline(g, Config.EdgeOnLightTaskbar, mid, outer, unit);
            }
            return bmp;
        }

        public static Icon MakeIcon(int size, Color status, bool hasRing, Color ring, bool lightTaskbar)
        {
            using (Bitmap bmp = Draw(size, status, hasRing, ring, lightTaskbar))
            {
                IntPtr handle = bmp.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(handle))
                        return (Icon)temporary.Clone(); // the clone owns its own copy of the handle
                }
                finally { Native.DestroyIcon(handle); }
            }
        }

        static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
        }

        static void Fill(Graphics g, Color color, float mid, float radius)
        {
            using (SolidBrush brush = new SolidBrush(color))
                g.FillEllipse(brush, mid - radius, mid - radius, radius * 2f, radius * 2f);
        }

        // A line 'width' wide, just inside the circle of the given radius.
        static void Outline(Graphics g, Color color, float mid, float radius, float width)
        {
            float r = radius - width / 2f;
            using (Pen pen = new Pen(color, width))
                g.DrawEllipse(pen, mid - r, mid - r, r * 2f, r * 2f);
        }
    }

    // Light or dark taskbar (Settings > Personalization > Colors > "Choose your mode").
    static class Taskbar
    {
        public static bool IsLight()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("SystemUsesLightTheme");
                    return value is int && (int)value != 0;
                }
            }
            catch (Exception) { return false; }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Start with Windows (HKCU Run key) and showing the icon on the taskbar.
    // ---------------------------------------------------------------------------------------------

    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool IsOn()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(Config.AppName) != null;
            }
            catch (Exception) { return false; }
        }

        public static void Set(bool on)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(Config.AppName, "\"" + Application.ExecutablePath + "\"");
                else key.DeleteValue(Config.AppName, false);
            }
        }
    }

    // Windows 11 parks new tray icons behind the ^ arrow. Right after the first launch NetDot asks once
    // for its icon to be shown on the taskbar; if you hide it later, it never touches the setting again.
    static class TrayPin
    {
        public static bool Done;

        public static void TryOnce()
        {
            if (Done) return;
            try
            {
                using (RegistryKey app = Registry.CurrentUser.CreateSubKey(@"Software\" + Config.AppName))
                {
                    if (app.GetValue("TrayPinned") != null) { Done = true; return; }
                    using (RegistryKey root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                    {
                        if (root == null) { Done = true; return; } // Windows 10: nothing to do
                        string exe = "\\" + Path.GetFileName(Application.ExecutablePath);
                        foreach (string id in root.GetSubKeyNames())
                        {
                            using (RegistryKey entry = root.OpenSubKey(id, true))
                            {
                                string path = entry == null ? null : entry.GetValue("ExecutablePath") as string;
                                if (path == null || !path.EndsWith(exe, StringComparison.OrdinalIgnoreCase)) continue;
                                entry.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                                app.SetValue("TrayPinned", 1, RegistryValueKind.DWord);
                                Done = true;
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception) { Done = true; }
        }
    }

    static class Native
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icon);
    }

    // ---------------------------------------------------------------------------------------------
    // The tray icon itself.
    // ---------------------------------------------------------------------------------------------

    sealed class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly SynchronizationContext ui;
        readonly Overrides overrides;
        readonly Dictionary<string, Icon> icons = new Dictionary<string, Icon>();
        readonly Dictionary<string, Bitmap> swatches = new Dictionary<string, Bitmap>();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem internetItem = new ToolStripMenuItem("Internet: checking...");
        readonly ToolStripMenuItem wifiItem = new ToolStripMenuItem("Wi-Fi: checking...");
        readonly ToolStripMenuItem startupItem = new ToolStripMenuItem("Start with Windows");
        readonly int iconSize;
        CheckResult last;
        int sequence;
        bool busy;
        DateTime busySince;
        int pinAttempts;

        public TrayApp()
        {
            ui = SynchronizationContext.Current;
            iconSize = Math.Max(16, SystemInformation.SmallIconSize.Width);
            overrides = new Overrides(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "colors.txt"));

            ToolStripMenuItem colours = new ToolStripMenuItem("Choose colours for my networks...");
            ToolStripMenuItem exit = new ToolStripMenuItem("Exit NetDot");
            internetItem.Click += delegate { Launch("ms-settings:network-status", null); };
            wifiItem.Click += delegate
            {
                bool hidden = last != null && last.NameHidden;
                Launch(hidden ? "ms-settings:privacy-location" : "ms-settings:network-wifi", null);
            };
            startupItem.Click += delegate { ToggleStartup(); };
            colours.Click += delegate { EditColours(); };
            exit.Click += delegate { ExitThread(); };

            menu.ImageScalingSize = new Size(iconSize, iconSize);
            menu.Items.AddRange(new ToolStripItem[] {
                internetItem, wifiItem, new ToolStripSeparator(),
                startupItem, colours, new ToolStripSeparator(), exit });
            menu.Opening += delegate { startupItem.Checked = Startup.IsOn(); };

            tray.ContextMenuStrip = menu;
            tray.MouseUp += OnTrayMouseUp;
            tray.Icon = IconFor(Config.Checking, false, Color.Empty, Taskbar.IsLight());
            tray.Text = Config.AppName + ": checking...";
            tray.Visible = true;

            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            timer.Interval = Config.CheckEveryMs;
            timer.Tick += delegate { OnTick(); };
            timer.Start();
            StartCheck();
        }

        void OnTick()
        {
            StartCheck();
            if (!TrayPin.Done && ++pinAttempts <= 24) TrayPin.TryOnce(); // keep trying for ~2 minutes
        }

        // Wi-Fi switched or the PC woke up: check right away instead of waiting for the next tick.
        void OnNetworkChanged(object sender, EventArgs e)
        {
            Checker.NetworkChanged = true;
            ui.Post(delegate { StartCheck(); }, null);
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;
            Checker.NetworkChanged = true;
            ui.Post(delegate { StartCheck(); }, null);
        }

        void StartCheck()
        {
            // Never stack checks. If one has hung for 15 s, start a fresh one and ignore the old result.
            if (busy && (DateTime.UtcNow - busySince).TotalSeconds < 15) return;
            busy = true;
            busySince = DateTime.UtcNow;
            int id = ++sequence;
            ThreadPool.QueueUserWorkItem(delegate
            {
                CheckResult r;
                try { r = Checker.Run(id); }
                catch (Exception)
                {
                    r = new CheckResult();
                    r.Id = id;
                    r.At = DateTime.Now;
                }
                ui.Post(delegate { Show(r); }, null);
            });
        }

        void Show(CheckResult r)
        {
            if (r.Id != sequence) return; // a newer check is running
            busy = false;
            last = r;
            overrides.ReloadIfChanged();

            Color status = r.Online ? Config.Online : Config.Offline;
            Color ring = Config.NameHidden;
            string label = null;
            if (r.OnWifi && r.WifiName != null) ring = Palette.For(r.WifiName, overrides, out label);

            Icon icon = IconFor(status, r.OnWifi, ring, Taskbar.IsLight());
            if (!ReferenceEquals(tray.Icon, icon)) tray.Icon = icon;

            string time = r.At.ToString("HH:mm:ss");
            internetItem.Text = r.Online
                ? "Internet: online \u00B7 " + r.LatencyMs + " ms via " + r.Via + "   (" + time + ")"
                : "Internet: OFFLINE \u00B7 no reply from " + string.Join(", ", Config.PingTargets) + "   (" + time + ")";
            internetItem.Image = Swatch(status);

            if (!r.OnWifi)
            {
                wifiItem.Text = "Not on Wi-Fi";
                wifiItem.Image = null;
            }
            else if (r.WifiName == null)
            {
                wifiItem.Text = "Wi-Fi: name hidden by Windows (click for Location settings)";
                wifiItem.Image = Swatch(ring);
            }
            else
            {
                wifiItem.Text = "Wi-Fi: " + r.WifiName + "   [" + label + "]";
                wifiItem.Image = Swatch(ring);
            }

            string tip = (r.Online ? "Online " + r.LatencyMs + " ms" : "OFFLINE")
                + " \u00B7 " + (!r.OnWifi ? "not on Wi-Fi" : (r.WifiName ?? "Wi-Fi, name hidden"))
                + " \u00B7 " + time;
            tray.Text = tip.Length <= 63 ? tip : tip.Substring(0, 62) + "\u2026";
        }

        Icon IconFor(Color status, bool hasRing, Color ring, bool lightTaskbar)
        {
            string key = status.ToArgb() + "/" + (hasRing ? ring.ToArgb().ToString() : "-") + (lightTaskbar ? "/light" : "/dark");
            Icon icon;
            if (!icons.TryGetValue(key, out icon))
            {
                icon = Dot.MakeIcon(iconSize, status, hasRing, ring, lightTaskbar);
                icons[key] = icon;
            }
            return icon;
        }

        Bitmap Swatch(Color color)
        {
            string key = color.ToArgb().ToString();
            Bitmap swatch;
            if (!swatches.TryGetValue(key, out swatch))
            {
                swatch = Dot.Disc(iconSize, color);
                swatches[key] = swatch;
            }
            return swatch;
        }

        void OnTrayMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            try
            {
                // Same menu on left-click as on right-click.
                MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
                if (show != null) show.Invoke(tray, null);
            }
            catch (Exception) { }
        }

        void ToggleStartup()
        {
            try { Startup.Set(!Startup.IsOn()); }
            catch (Exception ex) { MessageBox.Show("Couldn't change the startup setting:\n" + ex.Message, Config.AppName); }
        }

        void EditColours()
        {
            try
            {
                if (!File.Exists(overrides.FilePath))
                    File.WriteAllText(overrides.FilePath, Overrides.Template, new UTF8Encoding(false));
                Launch("notepad.exe", "\"" + overrides.FilePath + "\"");
            }
            catch (Exception ex) { MessageBox.Show("Couldn't open " + overrides.FilePath + ":\n" + ex.Message, Config.AppName); }
        }

        static void Launch(string file, string arguments)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(file);
                if (arguments != null) info.Arguments = arguments;
                info.UseShellExecute = true;
                using (Process.Start(info)) { }
            }
            catch (Exception) { }
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            foreach (Icon icon in icons.Values) icon.Dispose();
            foreach (Bitmap swatch in swatches.Values) swatch.Dispose();
            base.ExitThreadCore();
        }
    }
}
