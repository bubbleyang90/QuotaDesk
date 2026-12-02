using System;
using System.Collections.Generic;

namespace QuotaDesk
{
    // Dashboard-only data. The standalone reader compiles the shared half of WidgetReading.
    internal sealed partial class WidgetReading
    {
        public List<QuotaAccountDetail> QuotaAccounts;
    }

    internal sealed class QuotaAccountDetail
    {
        public string Id, Name, ProviderName, ProviderMark, BadgeRole, Error;
        public bool IsPlan, IsManual, IsRefreshing;
        public DateTime? FetchedUtc;
        public List<Metric> Metrics = new List<Metric>();
    }
}
