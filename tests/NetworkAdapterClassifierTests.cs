using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace QuotaDesk
{
    internal static class NetworkAdapterClassifierTests
    {
        private sealed class Adapter : NetworkInterface
        {
            private readonly string id;
            private readonly NetworkInterfaceType type;
            internal Adapter(string id, NetworkInterfaceType type) { this.id = id; this.type = type; }
            public override string Id { get { return id; } }
            public override NetworkInterfaceType NetworkInterfaceType { get { return type; } }
            public override string Name { get { throw new Exception("Classification should not depend on the nickname."); } }
            public override IPInterfaceProperties GetIPProperties() { throw new Exception("No IPv4 or IPv6 address query is needed."); }
        }

        internal static void Run()
        {
            var empty = NetworkAdapterClassifier.FromTable(IntPtr.Zero);
            Check(empty.Classify(new Adapter("new", NetworkInterfaceType.Ethernet)) == AdapterKind.Unknown,
                "A missing native row does not promote Ethernet to hardware");
            Check(empty.Classify(new Adapter("new", NetworkInterfaceType.Tunnel)) == AdapterKind.Virtual &&
                empty.Classify(new Adapter("new", NetworkInterfaceType.Loopback)) == AdapterKind.Virtual,
                "Known managed tunnel and loopback interfaces remain distinguishable during native failures");

            // netioapi.h uses a padded eight-byte header and 1352-byte MIB_IF_ROW2 entries on Win32/Win64.
            const int rows = 8;
            int byteCount = 8 + rows * 1352;
            IntPtr table = Marshal.AllocHGlobal(byteCount);
            try
            {
                Marshal.Copy(new byte[byteCount], 0, table, byteCount);
                Marshal.WriteInt32(table, rows);
                var hardware = Add(table, 0, Guid.NewGuid(), 6, 0, 1);
                var softwareEthernet = Add(table, 1, Guid.NewGuid(), 6, 0, 4);
                var filter = Add(table, 2, Guid.NewGuid(), 6, 0, 3);
                var tunnel = Add(table, 3, Guid.NewGuid(), 6, 14, 1);
                var endpoint = Add(table, 4, Guid.NewGuid(), 6, 0, 129);
                var ambiguousId = Guid.NewGuid();
                var ambiguous = Add(table, 5, ambiguousId, 6, 0, 1);
                Add(table, 6, ambiguousId, 6, 0, 0);
                var virtualOnly = Add(table, 7, Guid.NewGuid(), 6, 0, 0);

                var row = IntPtr.Add(table, 8);
                const long received = (1L << 42) + 17, sent = (1L << 36) + 3;
                Marshal.WriteInt64(row, 1208, received); Marshal.WriteInt64(row, 1280, sent);
                Marshal.WriteInt64(row, 1216, 7000000000L); Marshal.WriteInt64(row, 1224, 4);
                Marshal.WriteInt64(row, 1288, 13); Marshal.WriteInt64(row, 1296, 6);
                IntPtr second = IntPtr.Add(row, 1352);
                Marshal.WriteInt64(second, 1216, long.MaxValue); Marshal.WriteInt64(second, 1224, 1);
                Marshal.WriteInt64(second, 1288, 15);

                var snapshot = NetworkAdapterClassifier.FromTable(table);
                Check(snapshot.Classify(hardware) == AdapterKind.Physical, "The native hardware bit identifies a link");
                Check(snapshot.Classify(softwareEthernet) == AdapterKind.Virtual && snapshot.Classify(virtualOnly) == AdapterKind.Virtual,
                    "A virtual Ethernet miniport remains virtual with or without a connector bit");
                Check(snapshot.Classify(filter) == AdapterKind.Virtual && snapshot.Classify(tunnel) == AdapterKind.Virtual,
                    "Native filter and tunnel flags take precedence over the hardware bit");
                Check(snapshot.Classify(endpoint) == AdapterKind.Unknown && snapshot.Classify(ambiguous) == AdapterKind.Unknown,
                    "A local-only endpoint and a repeated GUID cannot be used as a physical link");
                SystemWidgets.NetCount counts;
                Check(snapshot.TryGetCounters(hardware, out counts) && counts.Received == received && counts.Sent == sent &&
                    counts.ReceivedPackets == 7000000004L && counts.SentPackets == 19,
                    "Read direction-specific native 64-bit octets and all packet types without an IPv4 index");
                Check(snapshot.TryGetCounters(softwareEthernet, out counts) && !counts.ReceivedPackets.HasValue && counts.SentPackets == 15,
                    "Overflow in received packet totals preserves sent packets and byte counters");
                Check(snapshot.TryGetCounters(virtualOnly, out counts) && counts.Received == 0 && counts.ReceivedPackets == 0,
                    "Virtual devices can retain their own measured zero counters");
                Check(!snapshot.TryGetCounters(ambiguous, out counts) && !empty.TryGetCounters(hardware, out counts),
                    "Missing and ambiguous native counters stay unavailable");
            }
            finally { Marshal.FreeHGlobal(table); }

            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            // Bracket production sampling with independent reads of the normal Windows counters.
            // A raw miniport can return zeros even as these counters advance on the same GUID.
            var before = NormalWindowsTable();
            var live = NetworkAdapterClassifier.Read();
            var after = NormalWindowsTable();
            foreach (var nic in interfaces)
            {
                AdapterKind kind = live.Classify(nic);
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    Check(kind == AdapterKind.Virtual, "Windows loopback and tunnels are excluded from physical totals");
                SystemWidgets.NetCount counters, first, last;
                bool found = live.TryGetCounters(nic, out counters);
                if (found)
                    Check(counters.Received >= 0 && counters.Sent >= 0 && !(counters.ReceivedPackets < 0) && !(counters.SentPackets < 0),
                        "Native counters on this host are representable or unknown");
                if (before.TryGetCounters(nic, out first) && after.TryGetCounters(nic, out last))
                {
                    Check(found, "A stable GUID in both Windows observations is present in the production snapshot");
                    Check(Between(first.Received, counters.Received, last.Received) && Between(first.Sent, counters.Sent, last.Sent) &&
                        Between(first.ReceivedPackets, counters.ReceivedPackets, last.ReceivedPackets) &&
                        Between(first.SentPackets, counters.SentPackets, last.SentPackets),
                        "Byte and packet counters fall within the surrounding Windows normal-level observations");
                }
            }
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetIfTable2Ex(int level, out IntPtr table);
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern void FreeMibTable(IntPtr table);

        private static NetworkAdapterClassifier NormalWindowsTable()
        {
            IntPtr table;
            uint status = GetIfTable2Ex(0, out table); // MibIfTableNormal
            try { return NetworkAdapterClassifier.FromTable(status == 0 ? table : IntPtr.Zero); }
            finally { if (table != IntPtr.Zero) FreeMibTable(table); }
        }

        private static bool Between(long? first, long? current, long? last)
        {
            // Missing packet support and a driver reset invalidate this direction's comparison.
            return !first.HasValue || !last.HasValue || last < first || (first <= current && current <= last);
        }

        private static NetworkInterface Add(IntPtr table, int index, Guid id, int type, int tunnel, byte flags)
        {
            IntPtr p = IntPtr.Add(table, 8 + index * 1352);
            Marshal.Copy(id.ToByteArray(), 0, IntPtr.Add(p, 12), 16);
            Marshal.WriteInt32(p, 1128, type); Marshal.WriteInt32(p, 1132, tunnel); Marshal.WriteByte(p, 1152, flags);
            return new Adapter(id.ToString("B"), (NetworkInterfaceType)type);
        }

        private static void Check(bool good, string message)
        {
            if (!good) throw new Exception("Net adapter classifier: " + message);
        }
    }
}
