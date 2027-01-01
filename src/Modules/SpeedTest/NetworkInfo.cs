using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SimpleTools.SpeedTest
{
    enum LinkKind { None, WiFi, Ethernet, Vpn, Mobile, Other }

    /// <summary>How this PC reaches the internet right now: the adapter, and for Wi-Fi the band, channel and signal.</summary>
    class NetworkInfo
    {
        public LinkKind Kind;
        public string Adapter = "";
        public double LinkMbps;
        /// <summary>Null when not on Wi-Fi, or when Windows does not tell.</summary>
        public WiFiInfo WiFi;

        /// <summary>Short text such as "Wi-Fi 5 GHz", also stored in the history.</summary>
        public string Name
        {
            get
            {
                string wifi = "Wi-Fi" + (WiFi != null && WiFi.Band.Length > 0 ? " " + WiFi.Band : "");
                switch (Kind)
                {
                    case LinkKind.None: return "Not connected";
                    case LinkKind.WiFi: return wifi;
                    case LinkKind.Vpn: return WiFi != null ? "VPN over " + wifi : "VPN";
                    case LinkKind.Mobile: return "Mobile data";
                    case LinkKind.Ethernet: return "Ethernet";
                    default: return "Network";
                }
            }
        }

        public string Detail
        {
            get
            {
                if (WiFi == null) return Adapter;
                var parts = new List<string>();
                if (WiFi.Generation.Length > 0) parts.Add(WiFi.Generation);
                if (WiFi.Channel > 0) parts.Add("channel " + WiFi.Channel);
                if (WiFi.WidthMhz > 0) parts.Add(WiFi.WidthMhz + " MHz");
                return string.Join(", ", parts);
            }
        }

        public string Detail2
        {
            get
            {
                string link = LinkMbps > 0 ? (LinkMbps >= 1000 ? (LinkMbps / 1000).ToString("0.#") + " Gbps" : LinkMbps.ToString("0") + " Mbps") : "";
                if (WiFi == null) return link;
                string signal = "Signal " + WiFi.Quality + "%";
                return link.Length > 0 ? signal + ", " + link : signal;
            }
        }

        public static NetworkInfo Read()
        {
            var info = new NetworkInfo();
            try
            {
                IPAddress local = LocalAddress("1.1.1.1") ?? LocalAddress("2606:4700:4700::1111");
                if (local == null) return info;
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
                NetworkInterface nic = all.FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(local)));
                if (nic == null) { info.Kind = LinkKind.Other; return info; }
                info.Adapter = nic.Description;
                info.LinkMbps = nic.Speed > 0 ? nic.Speed / 1e6 : 0;
                info.Kind = KindOf(nic);
                if (info.Kind == LinkKind.Vpn)
                {
                    // The tunnel's own speed means nothing; show the Wi-Fi below it instead.
                    info.LinkMbps = 0;
                    nic = all.FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up && KindOf(n) == LinkKind.WiFi);
                }
                else if (info.Kind != LinkKind.WiFi) nic = null;
                if (nic != null)
                {
                    info.WiFi = WiFiInfo.Read(new Guid(nic.Id));
                    if (info.WiFi != null && info.WiFi.ReceiveMbps > 0) info.LinkMbps = info.WiFi.ReceiveMbps;
                }
            }
            catch (NetworkInformationException) { }
            catch (SocketException) { }
            return info;
        }

        /// <summary>The address Windows would use to reach a host. Connecting a UDP socket sends nothing.</summary>
        static IPAddress LocalAddress(string target)
        {
            IPAddress address = IPAddress.Parse(target);
            try
            {
                using (var socket = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Connect(address, 53);
                    return ((IPEndPoint)socket.LocalEndPoint).Address;
                }
            }
            catch (SocketException) { return null; }
        }

        static LinkKind KindOf(NetworkInterface nic)
        {
            string text = (nic.Description + " " + nic.Name).ToLowerInvariant();
            string[] vpn = { "vpn", "wireguard", "wintun", "tap-windows", "tailscale", "zerotier", "openvpn", "nordlynx", "warp", "anyconnect", "fortinet" };
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Ppp || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel ||
                (int)nic.NetworkInterfaceType == 53 || vpn.Any(v => text.Contains(v))) return LinkKind.Vpn;
            switch (nic.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Wireless80211: return LinkKind.WiFi;
                case NetworkInterfaceType.Wwanpp:
                case NetworkInterfaceType.Wwanpp2: return LinkKind.Mobile;
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet: return LinkKind.Ethernet;
                default: return LinkKind.Other;
            }
        }
    }

    class WiFiInfo
    {
        public string Band = "", Generation = "";
        public int Channel, WidthMhz, Quality;
        public double ReceiveMbps;
        public bool Is24;

        const int CurrentConnection = 7, RealtimeQuality = 19;

        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr memory);
        [DllImport("wlanapi.dll")]
        static extern int WlanQueryInterface(IntPtr handle, ref Guid adapter, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")]
        static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid adapter, IntPtr ssid, int bssType, bool security, IntPtr reserved, out IntPtr list);

        public static WiFiInfo Read(Guid adapter)
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                int negotiated;
                if (WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle) != 0) return null;
                // The older calls need location permission on recent Windows 11, where the new one exists. So try the new one first.
                return ReadRealtime(handle, adapter) ?? ReadConnection(handle, adapter);
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
            finally { if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero); }
        }

        /// <summary>WLAN_REALTIME_CONNECTION_QUALITY: a 24-byte header, then 272 bytes per link (Wi-Fi 7 can use several).</summary>
        static WiFiInfo ReadRealtime(IntPtr handle, Guid adapter)
        {
            int size;
            IntPtr data;
            if (WlanQueryInterface(handle, ref adapter, RealtimeQuality, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) return null;
            try
            {
                if (size < 40) return null;
                var info = new WiFiInfo
                {
                    Quality = Marshal.ReadInt32(data, 4),
                    ReceiveMbps = (uint)Marshal.ReadInt32(data, 8) / 1000.0
                };
                int phy = Marshal.ReadInt32(data, 0), links = Marshal.ReadInt32(data, 20);
                var bands = new List<string>();
                for (int i = 0; i < links && 24 + i * 272 + 16 <= size; i++)
                {
                    int at = 24 + i * 272;
                    int mhz = Marshal.ReadInt32(data, at + 4);
                    string band = BandOf(mhz);
                    if (band.Length > 0 && !bands.Contains(band)) bands.Add(band);
                    if (i > 0) continue;
                    info.Channel = ChannelOf(mhz);
                    info.WidthMhz = Marshal.ReadInt32(data, at + 8);
                }
                info.SetBands(bands, phy);
                return info;
            }
            finally { WlanFreeMemory(data); }
        }

        /// <summary>WLAN_CONNECTION_ATTRIBUTES, and the access point's entry in the scan list for its frequency.</summary>
        static WiFiInfo ReadConnection(IntPtr handle, Guid adapter)
        {
            int size;
            IntPtr data;
            if (WlanQueryInterface(handle, ref adapter, CurrentConnection, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) return null;
            var info = new WiFiInfo();
            var bssid = new byte[6];
            int phy;
            try
            {
                if (size < 588) return null;
                Marshal.Copy(data + 560, bssid, 0, 6);
                phy = Marshal.ReadInt32(data, 568);
                info.Quality = Marshal.ReadInt32(data, 576);
                info.ReceiveMbps = (uint)Marshal.ReadInt32(data, 580) / 1000.0;
            }
            finally { WlanFreeMemory(data); }

            var bands = new List<string>();
            IntPtr list;
            if (WlanGetNetworkBssList(handle, ref adapter, IntPtr.Zero, 3, false, IntPtr.Zero, out list) == 0)
            {
                try
                {
                    int count = Marshal.ReadInt32(list, 4);
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr entry = list + 8 + i * 360; // WLAN_BSS_ENTRY
                        var id = new byte[6];
                        Marshal.Copy(entry + 40, id, 0, 6);
                        if (!id.SequenceEqual(bssid)) continue;
                        int mhz = Marshal.ReadInt32(entry, 92) / 1000;
                        info.Channel = ChannelOf(mhz);
                        bands.Add(BandOf(mhz));
                        break;
                    }
                }
                finally { WlanFreeMemory(list); }
            }
            info.SetBands(bands, phy);
            return info;
        }

        void SetBands(List<string> bands, int phy)
        {
            Band = bands.Count == 0 ? "" : string.Join(" + ", bands) + " GHz";
            Is24 = bands.Count == 1 && bands[0] == "2.4";
            Generation = phy == 11 ? "Wi-Fi 7" : phy == 10 ? (bands.Contains("6") ? "Wi-Fi 6E" : "Wi-Fi 6") : phy == 8 ? "Wi-Fi 5" :
                         phy == 7 ? "Wi-Fi 4" : phy == 6 ? "802.11g" : phy == 5 ? "802.11b" : phy == 4 ? "802.11a" : "";
        }

        internal static string BandOf(int mhz)
        {
            return mhz >= 2400 && mhz < 2500 ? "2.4" : mhz >= 4900 && mhz < 5925 ? "5" : mhz >= 5925 && mhz < 7200 ? "6" : mhz >= 57000 ? "60" : "";
        }

        internal static int ChannelOf(int mhz)
        {
            if (mhz == 2484) return 14;
            if (mhz >= 2400 && mhz < 2500) return (mhz - 2407) / 5;
            if (mhz >= 5000 && mhz < 5925) return (mhz - 5000) / 5;
            return mhz >= 5925 && mhz < 7200 ? (mhz - 5950) / 5 : 0;
        }
    }
}
