using System.Collections.Generic;

namespace QuotaDesk
{
    internal sealed partial class WidgetReading
    {
        public SystemDetailData SystemData;
    }

    internal sealed class SystemDetailData
    {
        public string CpuName;
        public int? LogicalProcessors;
        public double? UserFraction, KernelFraction, IdleFraction, IntervalSeconds;
        public ulong? PhysicalTotalBytes, PhysicalAvailableBytes, CommitBytes, CommitLimitBytes;
        public double? DownloadBytesPerSecond, UploadBytesPerSecond;
        public bool PhysicalNetworkOnly, NetworkRatesPartial;
        public List<VolumeReading> Volumes = new List<VolumeReading>();
        public List<NetworkPortReading> Interfaces = new List<NetworkPortReading>();
    }

    internal sealed class VolumeReading
    {
        public string Name;
        public long TotalBytes, FreeBytes;
        public long UsedBytes { get { return TotalBytes - FreeBytes; } }
    }

    internal sealed class NetworkPortReading
    {
        public string Id, Name, Type, IPv4, IPv6, Gateway, Dns;
        public long? ReceivedBytes, SentBytes, LinkBitsPerSecond;
        public double? DownloadBytesPerSecond, UploadBytesPerSecond;
        public AdapterKind Kind;
        public bool IncludedInPhysicalTotal;
        public double? ReceivedPacketsPerSecond, SentPacketsPerSecond;
        public double? AverageReceivedPacketBytes, AverageSentPacketBytes;
    }
}
