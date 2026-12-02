using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace QuotaDesk
{
    internal sealed class SystemWidgets
    {
        public static readonly string[] Ids = { "system", "battery", "clock" };
        internal static readonly string[] PartIds = { "cpu", "memory", "network", "disk" };
        internal const int HistoryLimit = 60;
        internal const int MaxSampleIntervalSeconds = 60;
        private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
        private static readonly string[] Scale = { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };
        private static readonly Lazy<string> CpuModel = new Lazy<string>(ReadCpuModel);
        private readonly Dictionary<string, Queue<double>> history = new Dictionary<string, Queue<double>>();
        private readonly NetworkDetails networkDetails = new NetworkDetails();
        private bool cpuReady;
        private ulong priorIdle, priorKernel, priorUser;
        private double cpuStamp, netStamp;
        private Dictionary<string, NetCount> priorNetwork;
        private int priorUnreadable;

        public Dictionary<string, WidgetReading> Sample(IEnumerable<string> enabled)
        {
            var result = new Dictionary<string, WidgetReading>();
            var wanted = enabled == null ? new HashSet<string>() : new HashSet<string>(enabled, StringComparer.Ordinal);
            if (wanted.Contains("system")) result["system"] = SystemReading(PartIds.Select(ReadOne).ToList());
            else foreach (string part in PartIds) Reset(part);
            foreach (string id in new[] { "battery", "clock" })
            {
                if (wanted.Contains(id)) result[id] = ReadOne(id);
            }
            return result;
        }

        private WidgetReading ReadOne(string id)
        {
            try
            {
                switch (id)
                {
                    case "cpu": return ReadCpu();
                    case "memory": return ReadMemory();
                    case "network": return ReadNetwork();
                    case "disk": return ReadDisks();
                    case "battery": return ReadBattery();
                    case "clock": return Clock(DateTimeOffset.UtcNow);
                    default: throw new ArgumentOutOfRangeException("id");
                }
            }
            catch (Exception ex)
            {
                if (!(ex is Win32Exception || ex is IOException || ex is UnauthorizedAccessException ||
                      ex is SecurityException || ex is NotSupportedException || ex is InvalidDataException)) throw;
                Reset(id);
                var unavailable = Reading(id, "暂不可用", "读取受限", "Windows 暂未提供此项读数。");
                unavailable.Failed = true;
                return unavailable;
            }
        }

        internal static WidgetReading SystemReading(List<WidgetReading> parts)
        {
            int failed = parts.Count(p => p.Failed);
            string[] labels = parts.Select(p => WidgetCatalog.Title(p.Id) + " " + p.Summary).ToArray();
            return new WidgetReading { Id = "system", Parts = parts, Summary = string.Join(" · ", labels.Take(2)),
                Status = failed == 0 ? "" : failed + " 项暂不可用", Detail = string.Join("\n", labels), Failed = failed == parts.Count };
        }

        private void Reset(string id)
        {
            history.Remove(id);
            if (id == "cpu") cpuReady = false;
            if (id == "network") { priorNetwork = null; priorUnreadable = 0; networkDetails.Reset(); }
        }

        private static WidgetReading Reading(string id, string summary, string status, string detail)
        {
            return new WidgetReading { Id = id, Summary = summary, Status = status, Detail = detail };
        }

        private WidgetReading WithHistory(WidgetReading reading, double value)
        {
            Queue<double> points;
            if (!history.TryGetValue(reading.Id, out points)) history[reading.Id] = points = new Queue<double>();
            if (points.Count == HistoryLimit) points.Dequeue();
            points.Enqueue(value);
            reading.History = new List<double>(points);
            return reading;
        }

        private static double Seconds() { return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency; }
        private static string Num(double n) { return n.ToString("0.#", CultureInfo.InvariantCulture); }
        private static string Percent(double fraction) { return Num(100 * fraction) + "%"; }

        internal static string Bytes(double n)
        {
            int i = 0;
            while (n >= 1024 && i < Scale.Length - 1) { n /= 1024; i++; }
            return Num(n) + " " + Scale[i];
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetActiveProcessorCount(ushort groupNumber);

        private static string ReadCpuModel()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    var name = key == null ? null : key.GetValue("ProcessorNameString") as string;
                    return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
                }
            }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        private WidgetReading ReadCpu()
        {
            ulong idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var reading = ObserveCpu(idle, kernel, user, Seconds());
            reading.SystemData.CpuName = CpuModel.Value;
            uint count = GetActiveProcessorCount(ushort.MaxValue); // ALL_PROCESSOR_GROUPS
            if (count > 0 && count <= int.MaxValue) reading.SystemData.LogicalProcessors = (int)count;
            return reading;
        }

        internal WidgetReading ObserveCpu(ulong idle, ulong kernel, ulong user, double stamp)
        {
            double elapsed = stamp - cpuStamp;
            bool comparable = cpuReady && elapsed > 0 && elapsed <= MaxSampleIntervalSeconds &&
                idle >= priorIdle && kernel >= priorKernel && user >= priorUser;
            double idleDelta = comparable ? idle - priorIdle : 0;
            double kernelDelta = comparable ? kernel - priorKernel : 0;
            double userDelta = comparable ? user - priorUser : 0;
            priorIdle = idle; priorKernel = kernel; priorUser = user; cpuStamp = stamp; cpuReady = true;
            double total = kernelDelta + userDelta;
            if (!comparable || total <= 0 || idleDelta > kernelDelta)
            {
                history.Remove("cpu");
                var warm = Reading("cpu", "采样中", "等待差分", "需要两次有效的 Windows 处理器时间读数。");
                warm.SystemData = new SystemDetailData();
                return warm;
            }
            // GetSystemTimes includes idle time in the kernel counter.
            double busy = (kernelDelta - idleDelta + userDelta) / total;
            var reading = Reading("cpu", Percent(busy), "处理器占用",
                "内核执行  " + Percent((kernelDelta - idleDelta) / total) + "\n用户执行  " + Percent(userDelta / total) +
                "\n本次采样区间  " + Num(elapsed) + " 秒\n趋势  当前处理器组占用率（%）");
            reading.Fraction = busy;
            reading.SystemData = new SystemDetailData { KernelFraction = (kernelDelta - idleDelta) / total,
                UserFraction = userDelta / total, IdleFraction = idleDelta / total, IntervalSeconds = elapsed };
            return WithHistory(reading, busy * 100);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        // PERFORMANCE_INFORMATION contains SIZE_T page counts. GlobalMemoryStatusEx's
        // available page-file field can be process-limited and cannot supply system commit.
        [StructLayout(LayoutKind.Sequential)]
        private struct PerformanceInfo
        {
            public uint Size;
            public UIntPtr Commit, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable;
            public UIntPtr SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint Handles, Processes, Threads;
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool K32GetPerformanceInfo(out PerformanceInfo performance, uint size);

        private WidgetReading ReadMemory()
        {
            var m = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (!GlobalMemoryStatusEx(ref m)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var reading = ObserveMemory(m.Total, m.Available);
            PerformanceInfo info;
            if (K32GetPerformanceInfo(out info, (uint)Marshal.SizeOf(typeof(PerformanceInfo))))
                AddCommit(reading, info.Commit.ToUInt64(), info.CommitLimit.ToUInt64(), info.PageSize.ToUInt64());
            return reading;
        }

        internal WidgetReading ObserveMemory(ulong total, ulong available)
        {
            if (total == 0 || available > total) throw new InvalidDataException("无效的物理内存读数。");
            double used = (total - available) / (double)total;
            var reading = Reading("memory", Percent(used), "物理内存",
                "已用  " + Bytes(total - available) + "\n可用  " + Bytes(available) +
                "\n总量  " + Bytes(total) + "\n趋势  物理内存占用率（%）");
            reading.Fraction = used;
            reading.SystemData = new SystemDetailData { PhysicalTotalBytes = total, PhysicalAvailableBytes = available };
            return WithHistory(reading, used * 100);
        }

        internal static void AddCommit(WidgetReading memory, ulong pages, ulong limitPages, ulong pageSize)
        {
            if (pageSize == 0 || limitPages == 0 || Math.Max(pages, limitPages) > ulong.MaxValue / pageSize) return;
            ulong used = pages * pageSize, limit = limitPages * pageSize;
            memory.SystemData.CommitBytes = used;
            memory.SystemData.CommitLimitBytes = limit;
            memory.Detail += "\n系统提交  " + Bytes(used) + " / " + Bytes(limit);
        }

        internal struct NetCount
        {
            public readonly long Received, Sent;
            public NetCount(long received, long sent) { Received = received; Sent = sent; }
        }

        private WidgetReading ReadNetwork()
        {
            var counts = new Dictionary<string, NetCount>(StringComparer.Ordinal);
            int failed = 0;
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var nic in interfaces)
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var stats = nic.GetIPStatistics();
                    counts[nic.Id] = new NetCount(stats.BytesReceived, stats.BytesSent);
                }
                catch (NetworkInformationException) { failed++; }
                catch (NotSupportedException) { failed++; }
                catch (UnauthorizedAccessException) { failed++; }
                catch (SecurityException) { failed++; }
            }
            if (counts.Count == 0 && failed > 0) throw new InvalidDataException("网络接口计数器暂不可用。");
            double stamp = Seconds();
            var reading = ObserveNetwork(counts, stamp, failed);
            reading.Detail += networkDetails.Describe(interfaces, counts, stamp, reading.SystemData.Interfaces);
            return reading;
        }

        internal WidgetReading ObserveNetwork(Dictionary<string, NetCount> now, double stamp, int unreadable = 0)
        {
            var previous = priorNetwork;
            int previouslyUnreadable = priorUnreadable;
            double elapsed = stamp - netStamp;
            priorNetwork = new Dictionary<string, NetCount>(now, StringComparer.Ordinal);
            priorUnreadable = unreadable; netStamp = stamp;
            var data = new SystemDetailData();
            if (now.Count == 0)
            {
                history.Remove("network");
                var offline = Reading("network", "未连接", "无活动接口", "未检测到处于连接状态的非回环网络接口。");
                offline.SystemData = data;
                return offline;
            }
            double down = 0, up = 0;
            int stable = 0;
            if (previous != null)
            {
                foreach (var pair in now)
                {
                    NetCount old;
                    double received, sent;
                    if (!previous.TryGetValue(pair.Key, out old) ||
                        !NetworkDetails.TryRates(pair.Value, old, elapsed, out received, out sent)) continue;
                    down += received;
                    up += sent;
                    stable++;
                }
            }
            if (stable == 0)
            {
                history.Remove("network");
                var warm = Reading("network", "采样中", "等待差分", "已发现 " + now.Count + " 个活动接口，正在等待下一次计数。");
                if (unreadable > 0) warm.Detail += "\n暂不可读的接口  " + unreadable;
                warm.SystemData = data;
                return warm;
            }
            string downRate = Bytes(down) + "/s", upRate = Bytes(up) + "/s";
            string detail = "下行  " + downRate + "\n上行  " + upRate + "\n采样间隔  " + Num(elapsed) +
                " 秒\n汇总  " + stable + " 个活动非回环接口（含虚拟接口）";
            int missing = previous.Keys.Count(id => !now.ContainsKey(id));
            if (now.Count > stable) detail += "\n正在预热的接口  " + (now.Count - stable);
            if (missing > 0) detail += "\n上次采样后缺失的接口  " + missing;
            if (unreadable > 0) detail += "\n暂不可读的接口  " + unreadable;
            else if (previouslyUnreadable > 0) detail += "\n上次采样中暂不可读的接口  " + previouslyUnreadable;
            detail += "\n趋势  上下行总速率（KiB/s）";
            data.NetworkRatesPartial = now.Count > stable || missing > 0 || unreadable > 0 || previouslyUnreadable > 0;
            var reading = Reading("network", "↓ " + downRate + "  ↑ " + upRate + (data.NetworkRatesPartial ? "（部分）" : ""),
                data.NetworkRatesPartial ? "部分接口速率" : "网络速率", detail);
            data.DownloadBytesPerSecond = down;
            data.UploadBytesPerSecond = up;
            data.IntervalSeconds = elapsed;
            reading.SystemData = data;
            return WithHistory(reading, (down + up) / 1024);
        }

        internal struct Volume
        {
            public readonly string Name;
            public readonly long Total, Free;
            public Volume(string name, long total, long free) { Name = name; Total = total; Free = free; }
        }

        private static WidgetReading ReadDisks()
        {
            var volumes = new List<Volume>();
            int failed = 0;
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                        volumes.Add(new Volume(drive.Name, drive.TotalSize, drive.TotalFreeSpace));
                }
                catch (IOException) { failed++; }
                catch (UnauthorizedAccessException) { failed++; }
            }
            return Disks(volumes, failed);
        }

        internal static WidgetReading Disks(IEnumerable<Volume> volumes, int failed)
        {
            var lines = new List<string>();
            var data = new SystemDetailData();
            decimal total = 0, free = 0;
            foreach (var v in volumes)
            {
                if (v.Total <= 0 || v.Free < 0 || v.Free > v.Total) { failed++; continue; }
                total += v.Total; free += v.Free;
                data.Volumes.Add(new VolumeReading { Name = v.Name, TotalBytes = v.Total, FreeBytes = v.Free });
                lines.Add(v.Name + "   " + Bytes(v.Free) + " 可用 / " + Bytes(v.Total));
            }
            if (total == 0)
            {
                var empty = Reading("disk", "暂不可用", "无容量读数", "未读取到可用的本地固定卷容量。");
                empty.SystemData = data;
                empty.Failed = failed > 0;
                return empty;
            }
            int count = lines.Count;
            lines.Insert(0, "已用  " + Bytes((double)(total - free)) + " / " + Bytes((double)total));
            if (failed > 0) lines.Add("暂不可读的卷  " + failed);
            var reading = Reading("disk", Bytes((double)free) + " 可用", count + " 个本地固定卷", string.Join("\n", lines));
            reading.Fraction = (double)((total - free) / total);
            reading.SystemData = data;
            return reading;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte AC, Flag, Percent, Saver;
            public uint SecondsLeft, FullSeconds;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemPowerStatus(out PowerStatus status);

        private static WidgetReading ReadBattery()
        {
            PowerStatus power;
            if (!GetSystemPowerStatus(out power)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return Battery(power.AC, power.Flag, power.Percent, power.SecondsLeft, power.Saver == 1);
        }

        internal static WidgetReading Battery(byte ac, byte flags, byte percent, uint seconds, bool saver)
        {
            string source = ac == 1 ? "外接电源" : ac == 0 ? "电池供电" : "电源状态未知";
            if (flags != 255 && (flags & 128) != 0)
                return Reading("battery", "无电池", source, "Windows 未检测到系统电池。\n电源  " + source);
            bool charging = flags != 255 && (flags & 8) != 0;
            string detail = "电源  " + source;
            if (charging) detail += "\n充电状态  正在充电";
            if (ac == 0 && seconds != uint.MaxValue) detail += "\n预计续航  " + (seconds / 3600) + " 小时 " + (seconds / 60 % 60) + " 分钟";
            if (saver) detail += "\n节电模式  已开启";
            bool known = percent <= 100;
            var reading = Reading("battery", known ? percent + "%" : "电量未知", charging ? "正在充电" : source,
                (known ? "剩余电量  " + percent + "%" : "Windows 未提供电量百分比。") + "\n" + detail);
            if (known) reading.Fraction = percent / 100.0;
            return reading;
        }

        internal static WidgetReading Clock(DateTimeOffset instant)
        {
            var local = instant.ToLocalTime();
            var lines = new List<string> {
                "本地  " + local.ToString("yyyy-MM-dd dddd HH:mm:ss", Chinese) + "（UTC" + local.ToString("zzz", Chinese) + "）",
                "UTC  " + instant.UtcDateTime.ToString("MM-dd HH:mm", Chinese)
            };
            AddZone(lines, instant, "北京", "China Standard Time");
            AddZone(lines, instant, "伦敦", "GMT Standard Time");
            AddZone(lines, instant, "纽约", "Eastern Standard Time");
            var reading = Reading("clock", local.ToString("HH:mm:ss", Chinese), local.ToString("M月d日 dddd", Chinese), string.Join("\n", lines));
            reading.InstantUtc = instant.UtcDateTime;
            return reading;
        }

        private static void AddZone(List<string> lines, DateTimeOffset instant, string city, string id)
        {
            try
            {
                var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(id));
                lines.Add(city + "  " + local.ToString("MM-dd HH:mm", Chinese) + "（UTC" + local.ToString("zzz", Chinese) + "）");
            }
            catch (TimeZoneNotFoundException) { lines.Add(city + "  时区不可用"); }
            catch (InvalidTimeZoneException) { lines.Add(city + "  时区不可用"); }
        }
    }
}
