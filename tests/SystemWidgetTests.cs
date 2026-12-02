using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;

namespace QuotaDesk
{
    internal static class SystemWidgetTests
    {
        public static void Run()
        {
            CpuAndMemory();
            Network();
            DiskBatteryAndTime();
            WindowsSmoke();
        }

        private static void CpuAndMemory()
        {
            var widgets = new SystemWidgets();
            var warm = widgets.ObserveCpu(1000, 1500, 500, 100);
            Check(warm.Fraction == null && warm.History.Count == 0 && !warm.SystemData.UserFraction.HasValue,
                "CPU needs two samples and does not report zero while warming up");
            var cpu = widgets.ObserveCpu(1030, 1560, 540, 102);
            Near(cpu.Fraction.Value, 0.7, "Subtract idle once from kernel plus user");
            Near(cpu.History.Single(), 70, "CPU history is percent");
            Check(cpu.Detail.Contains("40%") && cpu.Detail.Contains("30%") && cpu.Detail.Contains("2 秒"), "CPU breakdown and interval");
            Near(cpu.SystemData.UserFraction.Value, .4, "Structured CPU user time");
            Near(cpu.SystemData.KernelFraction.Value, .3, "Structured CPU non-idle kernel time");
            Near(cpu.SystemData.IdleFraction.Value, .3, "Structured CPU idle time");
            Near(cpu.SystemData.IntervalSeconds.Value, 2, "Monotonic CPU sample interval");
            Check(widgets.ObserveCpu(1, 2, 1, 104).History.Count == 0, "CPU counter reset");
            Check(!widgets.ObserveCpu(10, 20, 10, 200).SystemData.UserFraction.HasValue,
                "The CPU breakdown cannot span a long suspension");
            widgets.Sample(new string[0]);
            Check(!widgets.ObserveCpu(4, 8, 5, 106).Fraction.HasValue, "CPU starts fresh after disabling");

            var original = widgets.ObserveMemory(8UL << 30, 2UL << 30);
            Near(original.Fraction.Value, 0.75, "Physical memory fraction");
            Check(original.Detail.Contains("6 GiB") && original.Detail.Contains("2 GiB"), "Physical memory units");
            Check(original.SystemData.PhysicalTotalBytes == 8UL << 30 && original.SystemData.PhysicalAvailableBytes == 2UL << 30 &&
                !original.SystemData.CommitBytes.HasValue, "Physical memory remains available without optional system commit counters");
            SystemWidgets.AddCommit(original, ulong.MaxValue, 1, 4096);
            SystemWidgets.AddCommit(original, 42, 77, 0);
            Check(!original.SystemData.CommitBytes.HasValue && !original.SystemData.CommitLimitBytes.HasValue,
                "Unusable page counts never wrap into invented byte values");
            SystemWidgets.AddCommit(original, 42, 77, 4096);
            Check(original.SystemData.CommitBytes == 172032 && original.SystemData.CommitLimitBytes == 315392,
                "System commit and its limit use the native page size and retain byte precision");
            WidgetReading last = null;
            for (uint n = 0; n < 75; n++) last = widgets.ObserveMemory(100, 100U - n);
            Check(last.History.Count == SystemWidgets.HistoryLimit, "Bounded memory history");
            Near(last.History[0], 75 - SystemWidgets.HistoryLimit, "History evicts oldest samples");
            Near(last.History.Last(), 74, "History includes newest sample");
            Check(original.History.Count == 1 && original.History[0] == 75, "Earlier snapshot history is independent");
            bool rejected = false;
            try { widgets.ObserveMemory(10, 11); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Reject invalid memory counters");
        }

        private sealed class SamplePort : NetworkInterface
        {
            internal readonly AdapterKind Kind;
            internal SystemWidgets.NetCount? Count;
            private readonly string id;
            internal SamplePort(string id, AdapterKind kind) { this.id = id; Kind = kind; }
            public override string Id { get { return id; } }
            public override string Name { get { return "fixture-" + id; } }
            public override long Speed { get { return 100000000; } }
            public override NetworkInterfaceType NetworkInterfaceType { get { return id == "wifi" ? NetworkInterfaceType.Wireless80211 : NetworkInterfaceType.Ethernet; } }
            public override OperationalStatus OperationalStatus { get { return OperationalStatus.Up; } }
            public override bool Supports(NetworkInterfaceComponent family) { return family == NetworkInterfaceComponent.IPv6; }
            public override IPInterfaceProperties GetIPProperties() { throw new NotSupportedException(); }
            public override IPInterfaceStatistics GetIPStatistics() { return new Ipv6Statistics(); }
            internal void Set(long down, long up, long? receivedPackets = null, long? sentPackets = null)
            { Count = new SystemWidgets.NetCount(down, up, receivedPackets, sentPackets); }
        }

        private sealed class Ipv6Statistics : IPInterfaceStatistics
        {
            public override long BytesReceived { get { return 42000; } }
            public override long BytesSent { get { return 240; } }
            public override long UnicastPacketsReceived { get { return 220; } }
            public override long NonUnicastPacketsReceived { get { throw new NotSupportedException(); } }
            public override long UnicastPacketsSent { get { return 7; } }
            public override long NonUnicastPacketsSent { get { return 3; } }
            public override long IncomingPacketsDiscarded { get { return 0; } }
            public override long IncomingPacketsWithErrors { get { return 0; } }
            public override long IncomingUnknownProtocolPackets { get { return 0; } }
            public override long OutgoingPacketsDiscarded { get { return 0; } }
            public override long OutgoingPacketsWithErrors { get { return 0; } }
            public override long OutputQueueLength { get { return 0; } }
        }

        private static WidgetReading Sample(SystemWidgets sampler, double stamp, params SamplePort[] ports)
        {
            return sampler.ObserveNetwork(ports, ports.ToDictionary(p => p.Id, p => p.Kind),
                ports.Where(p => p.Count.HasValue).ToDictionary(p => p.Id, p => p.Count.Value), stamp);
        }

        private static void Network()
        {
            var widgets = new SystemWidgets();
            var wifi = new SamplePort("wifi", AdapterKind.Physical);
            var tun = new SamplePort("tun", AdapterKind.Virtual);
            var lan = new SamplePort("lan", AdapterKind.Physical);
            var unknown = new SamplePort("unknown", AdapterKind.Unknown);
            wifi.Set(0, 0, 0, 0); tun.Set(0, 0, 0, 0);
            Check(Sample(widgets, 100, wifi, tun).History.Count == 0, "Network warm-up");
            wifi.Set(66000, 2000, 1100, 10); tun.Set(5620000, 500, 92000, 2);
            var measured = Sample(widgets, 101, wifi, tun);
            var data = measured.SystemData;
            Check(data.PhysicalNetworkOnly && !data.NetworkRatesPartial && data.DownloadBytesPerSecond == 66000 &&
                data.UploadBytesPerSecond == 2000 && data.IntervalSeconds == 1, "Wi-Fi alone enters the physical total");
            Near(measured.History.Single(), 68000 / 1024d, "Physical chart does not include simultaneous TUN traffic");
            var radio = data.Interfaces.Single(p => p.Id == "wifi");
            var tunnel = data.Interfaces.Single(p => p.Id == "tun");
            Check(radio.Kind == AdapterKind.Physical && radio.IncludedInPhysicalTotal && tunnel.Kind == AdapterKind.Virtual &&
                !tunnel.IncludedInPhysicalTotal && tunnel.DownloadBytesPerSecond == 5620000 && tunnel.UploadBytesPerSecond == 500,
                "Both interface measurements remain independently visible");
            Check(radio.ReceivedPacketsPerSecond == 1100 && radio.SentPacketsPerSecond == 10 &&
                radio.AverageReceivedPacketBytes == 60 && radio.AverageSentPacketBytes == 200 &&
                tunnel.ReceivedPacketsPerSecond == 92000 && Math.Round(tunnel.AverageReceivedPacketBytes.GetValueOrDefault()) == 61,
                "The virtual interface identifies high-rate small packets in the same sample window");
            wifi.Set(67000, 2000, 5, 10); tun.Set(2, 4, 0, 0);
            var virtualReset = Sample(widgets, 102, wifi, tun);
            radio = virtualReset.SystemData.Interfaces.Single(p => p.Kind == AdapterKind.Physical);
            Check(virtualReset.History.Count == 2 && !virtualReset.SystemData.NetworkRatesPartial && radio.DownloadBytesPerSecond == 1000 &&
                !radio.ReceivedPacketsPerSecond.HasValue && !radio.AverageReceivedPacketBytes.HasValue &&
                radio.SentPacketsPerSecond == 0 && !radio.AverageSentPacketBytes.HasValue, "Packet rollback or zero packets never fabricates a size");
            tun.Count = null;
            var badTunnel = Sample(widgets, 103, wifi, tun);
            Check(!badTunnel.SystemData.NetworkRatesPartial && badTunnel.History.Count == 3 &&
                badTunnel.SystemData.Interfaces.Single(p => p.Kind == AdapterKind.Virtual).ReceivedBytes == null,
                "Failed virtual counters leave the physical series uninterrupted");
            var removedTunnel = Sample(widgets, 104, wifi);
            Check(!removedTunnel.SystemData.NetworkRatesPartial && removedTunnel.History.Count == 4 &&
                removedTunnel.SystemData.DownloadBytesPerSecond == 0, "Removing an idle virtual driver keeps a real zero physical sample");
            tun.Set(7000000, 20000); Sample(widgets, 105, tun);
            tun.Set(8000000, 20100);
            var vpnOnly = Sample(widgets, 106, tun);
            Check(vpnOnly.Summary == "无活动物理网卡" && !vpnOnly.SystemData.DownloadBytesPerSecond.HasValue &&
                vpnOnly.History.Count == 0 && vpnOnly.SystemData.Interfaces.Single().DownloadBytesPerSecond == 1000000,
                "VPN-only details stay available without a zero or substituted aggregate");
            unknown.Set(1, 1);
            Check(Sample(widgets, 107, unknown, tun).Summary == "物理网卡未确认", "Unknown-only hardware status is explicit");
            Check(Sample(widgets, 108).Summary == "未连接", "No active adapters");

            wifi.Set(0, 0);
            Check(Sample(widgets, 109, wifi).Summary == "采样中", "A reconnected physical adapter needs its own baseline");
            var idle = Sample(widgets, 110, wifi);
            Check(idle.History.Single() == 0 && idle.SystemData.DownloadBytesPerSecond == 0, "Measured physical idle is a real zero");
            wifi.Set(1000, 25); lan.Set(900000, 400000);
            var added = Sample(widgets, 111, wifi, lan);
            Check(added.SystemData.NetworkRatesPartial && added.SystemData.DownloadBytesPerSecond == 1000 && added.History.Count == 0 &&
                added.SystemData.Interfaces.Count(p => p.IncludedInPhysicalTotal) == 1, "New physical counters warm independently and break the full-total chart");
            wifi.Set(1100, 30); lan.Set(902000, 400010);
            var both = Sample(widgets, 112, wifi, lan);
            Check(!both.SystemData.NetworkRatesPartial && both.SystemData.DownloadBytesPerSecond == 2100 && both.History.Count == 1 &&
                both.SystemData.Interfaces.All(p => p.IncludedInPhysicalTotal), "Both comparable physical adapters contribute");
            lan.Set(903000, 400030);
            var removed = Sample(widgets, 113, lan);
            Check(removed.SystemData.NetworkRatesPartial && removed.Detail.Contains("缺失") && removed.SystemData.DownloadBytesPerSecond == 1000 &&
                removed.History.Count == 0, "Physical disappearance marks the still-observed subset partial");
            lan.Count = null;
            var failed = Sample(widgets, 114, lan);
            Check(failed.Summary == "暂无物理速率" && !failed.SystemData.DownloadBytesPerSecond.HasValue &&
                !failed.SystemData.Interfaces.Single().ReceivedBytes.HasValue, "Unreadable physical adapters remain listed");
            lan.Set(904000, 450000);
            Check(!Sample(widgets, 115, lan).SystemData.DownloadBytesPerSecond.HasValue, "Recovered physical counters cannot bridge a missing sample");
            var uncertain = Sample(widgets, 116, lan, unknown);
            Check(uncertain.SystemData.NetworkRatesPartial && uncertain.SystemData.DownloadBytesPerSecond == 0 &&
                !uncertain.SystemData.Interfaces.Single(p => p.Kind == AdapterKind.Unknown).IncludedInPhysicalTotal, "Unconfirmed interfaces never enter known-physical rates");
            Check(Sample(widgets, 117, lan).SystemData.NetworkRatesPartial && !Sample(widgets, 118, lan).SystemData.NetworkRatesPartial,
                "Uncertainty clears after both interval endpoints have complete identification");
            lan.Set(1, 2);
            Check(!Sample(widgets, 119, lan).SystemData.DownloadBytesPerSecond.HasValue, "Physical counter rollback starts a new baseline");
            lan.Set(900000, 800000);
            Check(Sample(widgets, 181, lan).History.Count == 0 && !Sample(widgets, 181, lan).SystemData.UploadBytesPerSecond.HasValue,
                "Sleep and zero elapsed time cannot yield a rate");

            var sameId = new SamplePort("lan", AdapterKind.Virtual); sameId.Set(900100, 800010);
            Sample(widgets, 182, sameId); lan.Set(900200, 800020);
            Check(!Sample(widgets, 183, lan).SystemData.DownloadBytesPerSecond.HasValue, "A formerly virtual classification cannot seed physical traffic");
            var ipv6 = SystemWidgets.ManagedNetCount(wifi);
            Check(!wifi.Supports(NetworkInterfaceComponent.IPv4) && ipv6.HasValue && ipv6.Value.Received == 42000 && ipv6.Value.Sent == 240 &&
                !ipv6.Value.ReceivedPackets.HasValue && ipv6.Value.SentPackets == 10, "IPv6-only byte counters survive unsupported receive packet counters");
            lan.Count = new SystemWidgets.NetCount(910000, 810000, 4000, 500, true);
            var switched = Sample(widgets, 184, lan);
            Check(!switched.SystemData.DownloadBytesPerSecond.HasValue && switched.History.Count == 0 &&
                !switched.SystemData.Interfaces.Single().SentPacketsPerSecond.HasValue, "Changing to managed counters does not splice byte or packet totals");
            lan.Count = new SystemWidgets.NetCount(911000, 810050, 4020, 501, true);
            var managed = Sample(widgets, 185, lan);
            Check(managed.SystemData.DownloadBytesPerSecond == 1000 && managed.SystemData.Interfaces.Single().AverageReceivedPacketBytes == 50,
                "A second managed snapshot reports its own rates");
            lan.Set(912000, 810100, 4040, 502);
            var againNative = Sample(widgets, 186, lan);
            Check(!againNative.SystemData.UploadBytesPerSecond.HasValue && againNative.History.Count == 0 &&
                !againNative.SystemData.Interfaces.Single().AverageReceivedPacketBytes.HasValue, "Switching back to native starts another independent baseline");
            lan.Set(913000, 810150, 4040, 503);
            var incompletePackets = Sample(widgets, 187, lan).SystemData.Interfaces.Single();
            Check(incompletePackets.DownloadBytesPerSecond == 1000 && !incompletePackets.ReceivedPacketsPerSecond.HasValue &&
                !incompletePackets.AverageReceivedPacketBytes.HasValue && incompletePackets.AverageSentPacketBytes == 50,
                "Increasing bytes without reported packets cannot imply zero packets or a payload size");
        }

        private static void DiskBatteryAndTime()
        {
            var disk = SystemWidgets.Disks(new[] {
                new SystemWidgets.Volume("C:\\", 8L << 30, 2L << 30),
                new SystemWidgets.Volume("D:\\", 4L << 30, 1L << 30),
                new SystemWidgets.Volume("X:\\", 0, 0)
            }, 0);
            Near(disk.Fraction.Value, 0.75, "Correctly weight unequal disk capacities");
            Check(disk.Summary == "3 GiB 可用" && disk.Detail.Contains("12 GiB") &&
                disk.Detail.Contains("暂不可读的卷  1"), "Per-volume disk status");
            var volumes = disk.SystemData.Volumes;
            Check(volumes.Count == 2 && volumes[0].Name == "C:\\" && volumes[0].UsedBytes == 6L << 30 &&
                volumes[1].FreeBytes == 1L << 30 && volumes[1].TotalBytes == 4L << 30,
                "Each readable fixed volume preserves exact free, used and total bytes");
            var desktop = SystemWidgets.Battery(1, 128, 255, uint.MaxValue, false);
            Check(desktop.Summary == "无电池" && desktop.Fraction == null, "Desktop without battery");
            var unknown = SystemWidgets.Battery(255, 255, 255, uint.MaxValue, false);
            Check(unknown.Summary == "电量未知" && !unknown.Detail.Contains("正在充电"), "Unknown battery flags are not no-battery or charging");
            var portable = SystemWidgets.Battery(0, 1, 45, 7500, true);
            Near(portable.Fraction.Value, 0.45, "Battery remaining fraction");
            Check(portable.Detail.Contains("2 小时 5 分钟") && portable.Detail.Contains("已开启"), "Runtime estimate and saver");
            var charge = SystemWidgets.Battery(1, 8, 72, uint.MaxValue, false);
            Check(charge.Status == "正在充电" && !charge.Detail.Contains("预计续航"), "Charging without runtime estimate");
            var instant = new DateTimeOffset(2026, 7, 1, 2, 30, 0, TimeSpan.Zero);
            var time = SystemWidgets.Clock(instant);
            Check(time.Detail.Contains("UTC  07-01 02:30") && time.Detail.Contains("北京  07-01 10:30") &&
                time.Detail.Contains("伦敦  07-01 03:30") && time.Detail.Contains("纽约  06-30 22:30"),
                "Named time zones observe summer time and different dates");
        }

        private static void WindowsSmoke()
        {
            var widgets = new SystemWidgets();
            var first = widgets.Sample(SystemWidgets.Ids);
            Thread.Sleep(180);
            var next = widgets.Sample(SystemWidgets.Ids);
            foreach (var id in SystemWidgets.Ids)
            {
                var r = next[id];
                Check(r.Id == id && !string.IsNullOrWhiteSpace(r.Summary) && !string.IsNullOrWhiteSpace(r.Detail), "Local reading: " + id);
                Check(!r.Fraction.HasValue || (r.Fraction >= 0 && r.Fraction <= 1), "Local fraction in range: " + id);
            }
            var firstParts = first["system"].Parts.ToDictionary(p => p.Id);
            var nextParts = next["system"].Parts.ToDictionary(p => p.Id);
            var cpuData = nextParts["cpu"].SystemData;
            var memData = nextParts["memory"].SystemData;
            Check(cpuData.LogicalProcessors > 0 && cpuData.IdleFraction >= 0 &&
                memData.PhysicalTotalBytes > 0 && memData.PhysicalAvailableBytes <= memData.PhysicalTotalBytes,
                "Native CPU topology, utilization and physical memory counters");
            if (memData.CommitLimitBytes.HasValue)
                Check(memData.CommitLimitBytes > 0 && memData.CommitBytes.HasValue, "Native system commit is a byte pair");
            var networkData = nextParts["network"].SystemData;
            if (networkData != null)
            {
                foreach (var port in networkData.Interfaces)
                    Check(!string.IsNullOrEmpty(port.Id) && !string.IsNullOrEmpty(port.Name) &&
                        (!port.ReceivedBytes.HasValue || port.ReceivedBytes >= 0) && (!port.SentBytes.HasValue || port.SentBytes >= 0) &&
                        (!port.DownloadBytesPerSecond.HasValue || (port.DownloadBytesPerSecond >= 0 && port.UploadBytesPerSecond >= 0)),
                        "Available live interface counters and rates are nonnegative");
                var included = networkData.Interfaces.Where(port => port.IncludedInPhysicalTotal).ToList();
                Check(networkData.PhysicalNetworkOnly && included.All(port => port.Kind == AdapterKind.Physical) &&
                    networkData.DownloadBytesPerSecond.HasValue == (included.Count > 0), "Windows only sums measured physical interfaces");
                if (included.Count > 0)
                {
                    Near(networkData.DownloadBytesPerSecond.Value, included.Sum(p => p.DownloadBytesPerSecond.Value), "Live physical download matches included rows");
                    Near(networkData.UploadBytesPerSecond.Value, included.Sum(p => p.UploadBytesPerSecond.Value), "Live physical upload matches included rows");
                }
            }
            Check(next["system"].Parts.Select(r => r.Id).SequenceEqual(new[] { "cpu", "memory", "network", "disk" }) &&
                firstParts["cpu"].History.Count == 0 && nextParts["cpu"].History.Count == 1 &&
                nextParts["memory"].History.Count == 2, "Four independent live Windows readings in the grouped card");
            var partial = SystemWidgets.SystemReading(new List<WidgetReading> { nextParts["cpu"],
                new WidgetReading { Id = "memory", Failed = true, Summary = "暂不可用" }, nextParts["network"], nextParts["disk"] });
            Check(!partial.Failed && partial.Status.Contains("1") && partial.Parts[0].Summary == nextParts["cpu"].Summary &&
                partial.Parts[1].Failed && partial.Parts.Count == 4, "One unavailable sensor leaves the other system readings intact");
            Check(widgets.Sample(new[] { "clock", "clock", "unsupported" }).Keys.Single() == "clock", "Requested widgets only");
            var reset = widgets.Sample(new[] { "system" })["system"].Parts.ToDictionary(p => p.Id);
            Check(reset["cpu"].History.Count == 0 && reset["memory"].History.Count == 1 &&
                reset["network"].History.Count == 0, "Disabled widgets start fresh");
        }

        private static void Near(double value, double expected, string what)
        {
            Check(Math.Abs(value - expected) < 0.000001, what);
        }

        private static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("System widget test failed: " + what);
        }
    }
}
