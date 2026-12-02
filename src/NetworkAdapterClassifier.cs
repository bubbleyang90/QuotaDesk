using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace QuotaDesk
{
    internal enum AdapterKind { Unknown, Physical, Virtual }

    internal sealed class NetworkAdapterClassifier
    {
        private const byte HardwareInterface = 0x01, FilterInterface = 0x02, EndPointInterface = 0x80;

        // Layout from the Windows SDK's MIB_IF_ROW2 (netioapi.h). The reserved
        // blocks describe the native stride; names and addresses are never read.
        [StructLayout(LayoutKind.Sequential, Size = 2 * 257 * 2)]
        private struct InterfaceNames { }
        [StructLayout(LayoutKind.Sequential, Size = 2 * 32)]
        private struct LinkAddresses { }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRow
        {
            public ulong Luid;
            public uint Index;
            public Guid Guid;
            public InterfaceNames Names;
            public uint PhysicalAddressLength;
            public LinkAddresses Addresses;
            public uint Mtu, Type, TunnelType, Medium, PhysicalMedium, AccessType, DirectionType;
            public byte Flags;
            public uint OperStatus, AdminStatus, ConnectState;
            public Guid NetworkGuid;
            public uint ConnectionType;
            public ulong TransmitSpeed, ReceiveSpeed, InOctets, InUcast, InNonUcast, InDiscards, InErrors, InUnknown;
            public ulong InUcastOctets, InMulticastOctets, InBroadcastOctets, OutOctets, OutUcast, OutNonUcast;
            public ulong OutDiscards, OutErrors, OutUcastOctets, OutMulticastOctets, OutBroadcastOctets, OutQueue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeTable { public uint Count; public NativeRow First; }

        private static readonly int First = Marshal.OffsetOf(typeof(NativeTable), "First").ToInt32();
        private static readonly int Stride = Marshal.SizeOf(typeof(NativeRow));
        private static readonly int GuidOffset = Offset("Guid"), TypeOffset = Offset("Type"), TunnelOffset = Offset("TunnelType");
        private static readonly int FlagsOffset = Offset("Flags"), InOctetsOffset = Offset("InOctets"), OutOctetsOffset = Offset("OutOctets");
        private static readonly int InUcastOffset = Offset("InUcast"), InNonUcastOffset = Offset("InNonUcast");
        private static readonly int OutUcastOffset = Offset("OutUcast"), OutNonUcastOffset = Offset("OutNonUcast");
        private static int Offset(string name) { return Marshal.OffsetOf(typeof(NativeRow), name).ToInt32(); }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern void FreeMibTable(IntPtr table);

        private struct Entry { public AdapterKind Kind; public SystemWidgets.NetCount? Counters; }
        private readonly Dictionary<Guid, Entry> entries = new Dictionary<Guid, Entry>();

        internal static NetworkAdapterClassifier Read()
        {
            IntPtr table = IntPtr.Zero;
            try
            {
                // Use the normal interface table, as Windows reports it above the filter stack.
                // Some hardware drivers leave raw-level octet and packet counters at zero.
                return GetIfTable2(out table) == 0 ? FromTable(table) : new NetworkAdapterClassifier();
            }
            catch (DllNotFoundException) { return new NetworkAdapterClassifier(); }
            catch (EntryPointNotFoundException) { return new NetworkAdapterClassifier(); }
            finally { if (table != IntPtr.Zero) FreeMibTable(table); }
        }

        internal static NetworkAdapterClassifier FromTable(IntPtr table)
        {
            var snapshot = new NetworkAdapterClassifier();
            if (table == IntPtr.Zero) return snapshot;
            int count = Marshal.ReadInt32(table);
            if (count <= 0 || count > (int.MaxValue - First) / Stride) return snapshot;
            for (int i = 0; i < count; i++)
            {
                IntPtr row = IntPtr.Add(table, First + i * Stride);
                Guid id = Marshal.PtrToStructure<Guid>(IntPtr.Add(row, GuidOffset));
                if (id == Guid.Empty) continue;
                if (snapshot.entries.ContainsKey(id))
                {
                    // An ambiguous identity cannot safely select a physical device or its counters.
                    snapshot.entries[id] = new Entry(); continue;
                }
                var type = (NetworkInterfaceType)Marshal.ReadInt32(row, TypeOffset);
                byte flags = Marshal.ReadByte(row, FlagsOffset);
                AdapterKind kind;
                if (IsTunnelOrLoopback(type) || Marshal.ReadInt32(row, TunnelOffset) != 0 || (flags & FilterInterface) != 0)
                    kind = AdapterKind.Virtual;
                else if ((flags & EndPointInterface) != 0)
                    kind = AdapterKind.Unknown; // Local endpoint device with no external network link.
                else kind = (flags & HardwareInterface) != 0 ? AdapterKind.Physical : AdapterKind.Virtual;
                long received = Marshal.ReadInt64(row, InOctetsOffset), sent = Marshal.ReadInt64(row, OutOctetsOffset);
                var entry = new Entry { Kind = kind };
                if (received >= 0 && sent >= 0)
                    entry.Counters = new SystemWidgets.NetCount(received, sent,
                        PacketSum(row, InUcastOffset, InNonUcastOffset), PacketSum(row, OutUcastOffset, OutNonUcastOffset));
                snapshot.entries.Add(id, entry);
            }
            return snapshot;
        }

        private static long? PacketSum(IntPtr row, int unicast, int nonUnicast)
        {
            long a = Marshal.ReadInt64(row, unicast), b = Marshal.ReadInt64(row, nonUnicast);
            if (a < 0 || b < 0 || a > long.MaxValue - b) return null;
            return a + b;
        }

        private static bool IsTunnelOrLoopback(NetworkInterfaceType type)
        {
            return type == NetworkInterfaceType.Tunnel || type == NetworkInterfaceType.Loopback;
        }

        internal AdapterKind Classify(NetworkInterface nic)
        {
            if (nic == null) return AdapterKind.Unknown;
            if (IsTunnelOrLoopback(nic.NetworkInterfaceType)) return AdapterKind.Virtual;
            Guid id; Entry entry;
            return Guid.TryParse(nic.Id, out id) && entries.TryGetValue(id, out entry) ? entry.Kind : AdapterKind.Unknown;
        }

        internal bool TryGetCounters(NetworkInterface nic, out SystemWidgets.NetCount counts)
        {
            Guid id; Entry entry;
            if (nic != null && Guid.TryParse(nic.Id, out id) && entries.TryGetValue(id, out entry) && entry.Counters.HasValue)
            {
                counts = entry.Counters.Value; return true;
            }
            counts = new SystemWidgets.NetCount(); return false;
        }
    }
}
