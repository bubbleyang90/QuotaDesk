using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;

namespace QuotaDesk
{
    internal sealed class NetworkDetails
    {
        private sealed class Port
        {
            public SystemWidgets.NetCount? Last;
            public NetworkPortReading Profile;
            public string ConfigurationNotice;
            public double LastSample, ProfileAt;
        }
        private readonly Dictionary<string, Port> ports = new Dictionary<string, Port>(StringComparer.Ordinal);
        public void Reset() { ports.Clear(); }

        internal string Describe(NetworkInterface[] interfaces, IDictionary<string, SystemWidgets.NetCount> counts, double stamp,
            List<NetworkPortReading> details = null, IDictionary<string, AdapterKind> active = null)
        {
            foreach (string old in ports.Keys.Where(k => active == null ? !counts.ContainsKey(k) : !active.ContainsKey(k)).ToArray())
                ports.Remove(old);
            var blocks = new List<string>();
            foreach (var nic in interfaces)
            {
                SystemWidgets.NetCount now;
                bool readable = counts.TryGetValue(nic.Id, out now);
                AdapterKind kind = AdapterKind.Unknown;
                if (active == null ? !readable : !active.TryGetValue(nic.Id, out kind)) continue;
                Port port;
                if (!ports.TryGetValue(nic.Id, out port)) ports[nic.Id] = port = new Port();
                var current = new NetworkPortReading { Id = nic.Id, Name = nic.Name, Kind = kind, Type = TypeName(nic.NetworkInterfaceType),
                    ReceivedBytes = readable && now.Received >= 0 ? (long?)now.Received : null,
                    SentBytes = readable && now.Sent >= 0 ? (long?)now.Sent : null };
                string rate = readable ? Rates(now, port.Last, stamp - port.LastSample, current) : "接口计数暂不可读";
                if (port.Profile == null || stamp < port.ProfileAt || stamp - port.ProfileAt >= 30)
                {
                    port.Profile = Profile(nic, out port.ConfigurationNotice);
                    port.ProfileAt = stamp;
                }
                port.Last = readable ? (SystemWidgets.NetCount?)now : null; port.LastSample = stamp;
                current.LinkBitsPerSecond = port.Profile.LinkBitsPerSecond;
                current.IPv4 = port.Profile.IPv4; current.IPv6 = port.Profile.IPv6;
                current.Gateway = port.Profile.Gateway; current.Dns = port.Profile.Dns;
                if (details != null) details.Add(current);
                var lines = new List<string> { current.Name + " · " + current.Type + " · 已连接", rate };
                if (current.ReceivedBytes.HasValue || current.SentBytes.HasValue)
                    lines.Add("累计接收 " + Count(current.ReceivedBytes) + "　发送 " + Count(current.SentBytes));
                if (current.LinkBitsPerSecond.HasValue)
                    lines.Add("链路速率 " + (current.LinkBitsPerSecond.Value / 1000000d).ToString("0.##", CultureInfo.InvariantCulture) + " Mbps");
                if (current.IPv4 != null) lines.Add("IPv4  " + current.IPv4);
                if (current.IPv6 != null) lines.Add("IPv6  " + current.IPv6);
                if (current.Gateway != null) lines.Add("网关  " + current.Gateway);
                if (current.Dns != null) lines.Add("DNS  " + current.Dns);
                if (port.ConfigurationNotice != null) lines.Add(port.ConfigurationNotice);
                blocks.Add(string.Join("\n", lines));
            }
            return blocks.Count == 0 ? "" : "\n\n" + string.Join("\n\n", blocks);
        }

        internal static string Rate(long received, long sent, long oldIn, long oldOut, double seconds, bool hadSample,
            NetworkPortReading reading = null)
        {
            var previous = new SystemWidgets.NetCount(oldIn, oldOut);
            return Rates(new SystemWidgets.NetCount(received, sent), hadSample ? (SystemWidgets.NetCount?)previous : null, seconds, reading);
        }

        private static string Rates(SystemWidgets.NetCount now, SystemWidgets.NetCount? before, double seconds, NetworkPortReading reading)
        {
            double down, up;
            if (!before.HasValue || !TryRates(now, before.Value, seconds, out down, out up))
            {
                if (reading != null) { reading.DownloadBytesPerSecond = null; reading.UploadBytesPerSecond = null; }
                return "实时速率正在采样";
            }
            if (reading != null)
            {
                reading.DownloadBytesPerSecond = down;
                reading.UploadBytesPerSecond = up;
                var old = before.Value;
                PacketRate(now.ReceivedPackets, old.ReceivedPackets, now.Received - old.Received, seconds,
                    out reading.ReceivedPacketsPerSecond, out reading.AverageReceivedPacketBytes);
                PacketRate(now.SentPackets, old.SentPackets, now.Sent - old.Sent, seconds,
                    out reading.SentPacketsPerSecond, out reading.AverageSentPacketBytes);
            }
            return "下行 " + SystemWidgets.Bytes(down) + "/s　上行 " + SystemWidgets.Bytes(up) + "/s";
        }

        private static void PacketRate(long? current, long? previous, long bytes, double seconds, out double? rate, out double? average)
        {
            rate = null; average = null;
            if (!previous.HasValue || previous.Value < 0 || !current.HasValue || current.Value < previous.Value) return;
            long packets = current.Value - previous.Value;
            // Bytes without packets means these optional packet counters are not reporting this traffic.
            if (packets == 0 && bytes != 0) return;
            rate = packets / seconds;
            if (packets > 0 && bytes > 0) average = bytes / (double)packets;
        }

        internal static bool TryRates(SystemWidgets.NetCount now, SystemWidgets.NetCount before, double seconds,
            out double down, out double up)
        {
            down = up = 0;
            if (!(seconds > 0 && seconds <= SystemWidgets.MaxSampleIntervalSeconds) || now.Managed != before.Managed ||
                before.Received < 0 || before.Sent < 0 ||
                now.Received < before.Received || now.Sent < before.Sent) return false;
            down = (now.Received - before.Received) / seconds;
            up = (now.Sent - before.Sent) / seconds;
            return true;
        }

        private static string Count(long? bytes)
        {
            return bytes.HasValue ? SystemWidgets.Bytes(bytes.Value) : "未知";
        }

        private static string TypeName(NetworkInterfaceType type)
        {
            switch (type)
            {
                case NetworkInterfaceType.Wireless80211: return "Wi-Fi";
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet: return "以太网";
                case NetworkInterfaceType.Ppp: return "PPP";
                case NetworkInterfaceType.Tunnel: return "隧道";
                default: return type.ToString();
            }
        }

        private static NetworkPortReading Profile(NetworkInterface nic, out string notice)
        {
            var reading = new NetworkPortReading();
            notice = null;
            try
            {
                long speed = nic.Speed;
                if (speed > 0) reading.LinkBitsPerSecond = speed;
            }
            catch (NetworkInformationException) { }
            catch (NotSupportedException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            try
            {
                var info = nic.GetIPProperties();
                var all = info.UnicastAddresses.Select(a => a.Address).ToList();
                reading.IPv4 = Addresses(all.Where(a => a.AddressFamily == AddressFamily.InterNetwork));
                reading.IPv6 = Addresses(all.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6));
                reading.Gateway = Addresses(info.GatewayAddresses.Select(a => a.Address));
                reading.Dns = Addresses(info.DnsAddresses.Cast<IPAddress>());
            }
            catch (NetworkInformationException) { notice = "部分网卡配置暂不可读"; }
            catch (NotSupportedException) { notice = "驱动未提供完整配置"; }
            catch (UnauthorizedAccessException) { notice = "网卡配置读取受限"; }
            catch (SecurityException) { notice = "网卡配置读取受限"; }
            return reading;
        }

        private static string Addresses(IEnumerable<IPAddress> addresses)
        {
            string value = string.Join("、", addresses.Where(a => a != null && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any))
                .Select(a => a.ToString()).Distinct());
            return value.Length == 0 ? null : value;
        }
    }
}
