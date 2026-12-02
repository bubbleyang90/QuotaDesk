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
            public long In, Out;
            public NetworkPortReading Profile;
            public string ConfigurationNotice;
            public double LastSample, ProfileAt;
        }
        private readonly Dictionary<string, Port> ports = new Dictionary<string, Port>(StringComparer.Ordinal);
        public void Reset() { ports.Clear(); }

        internal string Describe(NetworkInterface[] interfaces, IDictionary<string, SystemWidgets.NetCount> counts, double stamp,
            List<NetworkPortReading> details = null)
        {
            foreach (string old in ports.Keys.Where(k => !counts.ContainsKey(k)).ToArray()) ports.Remove(old);
            var blocks = new List<string>();
            foreach (var nic in interfaces)
            {
                SystemWidgets.NetCount now;
                if (!counts.TryGetValue(nic.Id, out now)) continue;
                Port port;
                if (!ports.TryGetValue(nic.Id, out port)) ports[nic.Id] = port = new Port();
                var current = new NetworkPortReading { Id = nic.Id, Name = nic.Name, Type = TypeName(nic.NetworkInterfaceType),
                    ReceivedBytes = now.Received >= 0 ? (long?)now.Received : null, SentBytes = now.Sent >= 0 ? (long?)now.Sent : null };
                string rate = Rate(now.Received, now.Sent, port.In, port.Out, stamp - port.LastSample, port.Profile != null, current);
                if (port.Profile == null || stamp < port.ProfileAt || stamp - port.ProfileAt >= 30)
                {
                    port.Profile = Profile(nic, out port.ConfigurationNotice);
                    port.ProfileAt = stamp;
                }
                port.In = now.Received; port.Out = now.Sent; port.LastSample = stamp;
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
            double down, up;
            if (!hadSample || !TryRates(new SystemWidgets.NetCount(received, sent), new SystemWidgets.NetCount(oldIn, oldOut),
                seconds, out down, out up))
            {
                if (reading != null) { reading.DownloadBytesPerSecond = null; reading.UploadBytesPerSecond = null; }
                return "实时速率正在采样";
            }
            if (reading != null)
            {
                reading.DownloadBytesPerSecond = down;
                reading.UploadBytesPerSecond = up;
            }
            return "下行 " + SystemWidgets.Bytes(down) + "/s　上行 " + SystemWidgets.Bytes(up) + "/s";
        }

        internal static bool TryRates(SystemWidgets.NetCount now, SystemWidgets.NetCount before, double seconds,
            out double down, out double up)
        {
            down = up = 0;
            if (!(seconds > 0 && seconds <= SystemWidgets.MaxSampleIntervalSeconds) || before.Received < 0 || before.Sent < 0 ||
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
