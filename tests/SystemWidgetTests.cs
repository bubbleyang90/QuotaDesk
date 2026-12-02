using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        private static Dictionary<string, SystemWidgets.NetCount> Nic(string id, long down, long up)
        {
            return new Dictionary<string, SystemWidgets.NetCount> { { id, new SystemWidgets.NetCount(down, up) } };
        }

        private static void Network()
        {
            var widgets = new SystemWidgets();
            Check(widgets.ObserveNetwork(Nic("a", 100, 200), 10).History.Count == 0, "Network warm-up");
            var traffic = widgets.ObserveNetwork(Nic("a", 4196, 2248), 12);
            Near(traffic.History.Single(), 3, "Receive/transmit aggregate KiB per second");
            Check(traffic.Summary.Contains("↓ 2 KiB/s") && traffic.Summary.Contains("↑ 1 KiB/s") &&
                !traffic.Fraction.HasValue, "Separate real traffic rates");
            Check(traffic.SystemData.DownloadBytesPerSecond == 2048 && traffic.SystemData.UploadBytesPerSecond == 1024 &&
                traffic.SystemData.IntervalSeconds == 2, "Directional rates retain their original units");
            var attached = Nic("a", 5220, 2248);
            attached.Add("b", new SystemWidgets.NetCount(1000000, 1000000));
            var change = widgets.ObserveNetwork(attached, 13);
            Near(change.History.Last(), 1, "Fresh interface counters do not appear as a traffic spike");
            Check(change.Detail.Contains("正在预热") && change.SystemData.NetworkRatesPartial &&
                change.Summary.Contains("部分"), "Only comparable interfaces contribute and the summary identifies partial traffic");
            var detached = widgets.ObserveNetwork(Nic("b", 1002048, 1002048), 15);
            Near(detached.History.Last(), 2, "Detached interface does not drop stable interface traffic");
            Check(detached.SystemData.NetworkRatesPartial && detached.Detail.Contains("缺失"), "Disappearing adapter makes the interval partial");
            var reset = widgets.ObserveNetwork(Nic("b", 0, 0), 16);
            Check(reset.History.Count == 0 && reset.Summary == "采样中", "Counter reset triggers a new baseline");
            var idle = widgets.ObserveNetwork(Nic("b", 0, 0), 17);
            Near(idle.History.Single(), 0, "Measured idle is zero");
            Check(!reset.SystemData.DownloadBytesPerSecond.HasValue && idle.SystemData.DownloadBytesPerSecond == 0 &&
                idle.SystemData.UploadBytesPerSecond == 0, "Network warm-up stays distinct from true idle");
            var unplugged = widgets.ObserveNetwork(new Dictionary<string, SystemWidgets.NetCount>(), 18);
            Check(unplugged.Summary == "未连接" && unplugged.History.Count == 0, "No interfaces");
            Check(widgets.ObserveNetwork(Nic("c", 100, 100), 19).History.Count == 0, "Reconnected interface warms up");
            var afterSleep = widgets.ObserveNetwork(Nic("c", 100000, 200000), 80);
            Check(!afterSleep.SystemData.DownloadBytesPerSecond.HasValue && !afterSleep.SystemData.UploadBytesPerSecond.HasValue &&
                afterSleep.History.Count == 0, "A gap over 60 seconds resets aggregate rates along with adapter rates");
            var partial = widgets.ObserveNetwork(Nic("c", 100100, 200200), 81, 1);
            Check(partial.SystemData.NetworkRatesPartial && partial.Status == "部分接口速率" &&
                partial.SystemData.DownloadBytesPerSecond == 100 && partial.SystemData.UploadBytesPerSecond == 200,
                "An unreadable adapter preserves and identifies the remaining measured rates");
            Check(widgets.ObserveNetwork(Nic("c", 100200, 200400), 82).SystemData.NetworkRatesPartial,
                "A complete ending sample cannot repair missing counters at the preceding boundary");
            var recovered = widgets.ObserveNetwork(Nic("c", 100300, 200600), 83);
            Check(!recovered.SystemData.NetworkRatesPartial, "Complete rates return after a fully comparable interval");

            var port = new NetworkPortReading();
            NetworkDetails.Rate(2049, 6147, 1, 3, 2, true, port);
            Check(port.DownloadBytesPerSecond == 1024 && port.UploadBytesPerSecond == 3072,
                "Individual adapter rates are independent and directional");
            port = new NetworkPortReading();
            NetworkDetails.Rate(100, 100, -1, -1, 2, true, port);
            Check(!port.DownloadBytesPerSecond.HasValue && !port.UploadBytesPerSecond.HasValue,
                "Unsupported or invalid adapter byte counters cannot yield a fake rate");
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
                foreach (var port in networkData.Interfaces)
                    Check(!string.IsNullOrEmpty(port.Id) && !string.IsNullOrEmpty(port.Name) &&
                        port.ReceivedBytes >= 0 && port.SentBytes >= 0 &&
                        (!port.DownloadBytesPerSecond.HasValue || (port.DownloadBytesPerSecond >= 0 && port.UploadBytesPerSecond >= 0)),
                        "Live interface has cumulative counters and optional measured rates");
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
