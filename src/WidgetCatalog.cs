using System;
using System.Collections.Generic;
using System.Linq;

namespace QuotaDesk
{
    internal static class WidgetCatalog
    {
        internal static readonly string[] All = { "feed", "quota", "system", "battery", "clock" };
        private static readonly string[] Names = { "订阅阅读", "AI 额度", "系统状态", "电池", "世界时钟" };
        private static readonly string[] Defaults = { "feed", "quota", "system", "clock" };
        private static readonly string[] PartNames = { "处理器", "内存", "网络", "磁盘" };

        public static string Title(string id)
        {
            int index = Array.IndexOf(All, id);
            if (index >= 0) return Names[index];
            index = Array.IndexOf(SystemWidgets.PartIds, id);
            return index < 0 ? id : PartNames[index];
        }

        public static List<string> Enabled(Preferences prefs)
        {
            return (prefs.Widgets ?? Defaults.ToList()).Select(id => SystemWidgets.PartIds.Contains(id) ? "system" : id)
                .Where(id => All.Contains(id)).Distinct().ToList();
        }

        public static WidgetReading Quotas(Preferences prefs, IDictionary<string, string> errors, Func<Account, bool> refreshing = null)
        {
            var accounts = new List<QuotaAccountDetail>(prefs.Accounts.Count);
            var lines = new List<string>();
            var pending = new List<string>();
            int failed = 0;
            foreach (var account in prefs.Accounts)
            {
                var provider = Catalog.Find(account.Provider);
                var last = account.Last;
                string error = null;
                if (account.Id != null && errors != null) errors.TryGetValue(account.Id, out error);
                var detail = new QuotaAccountDetail {
                    Id = account.Id, Name = string.IsNullOrWhiteSpace(account.Name) ? (provider == null ? "账户" : provider.Name) : account.Name,
                    ProviderName = provider == null ? null : provider.Name, ProviderMark = provider == null ? "?" : provider.Mark,
                    BadgeRole = provider == null ? "BadgeSlate" : provider.BadgeRole, IsPlan = provider != null && provider.Plan,
                    IsManual = provider != null && provider.Manual, IsRefreshing = refreshing != null && refreshing(account),
                    Error = string.IsNullOrWhiteSpace(error) ? null : error
                };
                if (last != null)
                {
                    if (last.FetchedUtc != default(DateTime)) detail.FetchedUtc = last.FetchedUtc;
                    if (last.Metrics != null)
                        foreach (var metric in last.Metrics)
                        {
                            if (metric == null) continue;
                            detail.Metrics.Add(new Metric { Label = metric.Label, Unit = metric.Unit, Value = metric.Value,
                                Limit = metric.Limit, ResetUtc = metric.ResetUtc });
                        }
                }
                accounts.Add(detail);
                if (detail.Error != null) failed++;
                if (detail.Metrics.Count == 0)
                {
                    pending.Add(detail.Name + "  ·  " + (detail.Error ?? "等待读取"));
                    continue;
                }
                var m = detail.Metrics.FirstOrDefault(item => item.Value > 0) ?? detail.Metrics[0];
                lines.Add(detail.Name + "  ·  " + m.Label + " " + Ui.Number(m.Value, m.Unit == "CNY" || m.Unit == "USD") +
                    (m.Unit == "%" ? "%" : " " + m.Unit) + (detail.Error == null ? "" : "（上次读数）"));
            }
            return new WidgetReading { Id = "quota", QuotaAccounts = accounts, Summary = accounts.Count == 0 ? "添加账户" :
                lines.Count + " / " + accounts.Count + " 个账户有读数", Status = failed == 0 ? "" : failed + " 个账户需检查",
                Detail = accounts.Count == 0 ? "打开额度小窗可添加账户。" : string.Join("\n", lines.Concat(pending)) };
        }
    }
}
