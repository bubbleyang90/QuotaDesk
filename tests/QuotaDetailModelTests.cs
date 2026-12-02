using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace QuotaDesk
{
    internal static class QuotaDetailModelTests
    {
        internal static void Run()
        {
            var prefs = new Preferences();
            Check(new WidgetReading().QuotaAccounts == null && WidgetCatalog.Quotas(prefs, null).QuotaAccounts.Count == 0,
                "An explicitly empty account projection is distinct from an unrelated or legacy reading");
            var fetched = new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc);
            var reset = fetched.AddHours(4);
            var missing = new Account { Id = "failed", Provider = "deepseek", Name = "团队钱包" };
            var wallet = new Account { Id = "cached", Provider = "deepseek", Name = "团队钱包", Secret = "synthetic-credential-keep-private",
                Last = new Snapshot { FetchedUtc = fetched, Metrics = new List<Metric> {
                    new Metric { Label = "账户余额", Value = -1.23m, Unit = "USD" },
                    new Metric { Label = "账户余额", Value = 37.89m, Unit = "CNY" } } } };
            var plan = new Account { Id = "plan", Provider = "minimax-intl", Name = "编码套餐", Last = new Snapshot { FetchedUtc = fetched,
                Metrics = new List<Metric> { new Metric { Label = "共享额度 · 5 小时剩余", Unit = "%", Value = 0, Limit = 100, ResetUtc = reset },
                    new Metric { Label = "共享额度 · 每周剩余", Unit = "%", Value = 164.5m, Limit = 200, ResetUtc = reset.AddDays(3) } } } };
            var data = new JavaScriptSerializer().DeserializeObject("{\"data\":{\"limit_remaining\":null,\"usage_monthly\":13.5}}");
            var key = new Account { Id = "key", Provider = "openrouter-key", Last = Catalog.ParseKey((Dictionary<string,object>)data) };
            var manual = new Account { Id = "manual", Provider = "chatgpt-manual", Name = "自记次数", Last = new Snapshot {
                FetchedUtc = fetched, Metrics = new List<Metric> { new Metric { Label = "套餐剩余", Unit = "条", Value = 0 } } } };
            var legacy = new Account { Id = "unknown", Provider = "retired", Name = "旧账户", Last = new Snapshot { FetchedUtc = default(DateTime), Metrics = null } };
            prefs.Accounts.AddRange(new[] { missing, wallet, plan, key, manual, legacy });
            var errors = new Dictionary<string,string> { { missing.Id, "厂商未接受查询" }, { wallet.Id, "连接超时" }, { "removed", "过时错误" } };
            var reading = WidgetCatalog.Quotas(prefs, errors, a => a == wallet);
            var details = reading.QuotaAccounts;
            Check(details.Select(a => a.Id).SequenceEqual(prefs.Accounts.Select(a => a.Id)) && details[0].Name == details[1].Name,
                "Unsuccessful and duplicate-name accounts keep their independent identities and original order");
            Check(reading.Summary == "4 / 6 个账户有读数" && reading.Status == "2 个账户需检查" &&
                reading.Detail.StartsWith("团队钱包  ·  账户余额 37.89 CNY（上次读数）") && reading.Detail.EndsWith("旧账户  ·  等待读取"),
                "The glance view still leads with available readings and counts only current accounts");
            Check(details[0].FetchedUtc == null && details[0].Error == errors[missing.Id] && details[0].Metrics.Count == 0 &&
                details[1].FetchedUtc == fetched && details[1].Error == errors[wallet.Id] && details[1].IsRefreshing &&
                details[1].Metrics[0].Unit == "USD" && details[1].Metrics[0].Value == -1.23m && details[1].Metrics[1].Unit == "CNY",
                "Refresh errors preserve each cached currency, while absence of a reading remains explicit");
            Check(details[2].IsPlan && !details[2].IsManual && details[2].ProviderMark == "M" && details[2].BadgeRole == "BadgeMauve" &&
                details[2].Metrics[0].Value == 0 && details[2].Metrics[0].Limit == 100 && details[2].Metrics[0].ResetUtc == reset &&
                details[2].Metrics[1].Value == 164.5m && details[2].Metrics[1].Limit == 200 && details[2].Metrics[1].ResetUtc == reset.AddDays(3),
                "Exhausted and boosted windows keep their original scales and separate reset times");
            Check(details[3].Name == Catalog.Find(key.Provider).Name && !details[3].IsPlan && !details[3].IsRefreshing &&
                details[3].Metrics.Single().Label == "本月已用 · 密钥未设上限" && details[3].Metrics[0].Value == 13.5m && !details[3].Metrics[0].Limit.HasValue,
                "Uncapped monthly spend stays usage rather than a remaining balance");
            Check(details[4].IsManual && details[4].Metrics.Single().Value == 0 && details[4].FetchedUtc == fetched &&
                details[5].Metrics.Count == 0 && details[5].FetchedUtc == null, "Manual zero and a missing legacy snapshot are distinct");
            plan.Last.Metrics[0].Value = 88; wallet.Last.Metrics.Clear();
            Check(details[2].Metrics[0].Value == 0 && details[1].Metrics.Count == 2 &&
                !new JavaScriptSerializer().Serialize(reading).Contains(wallet.Secret), "Published readings are detached from mutable account snapshots and credentials");
            var raw = new Preferences();
            raw.Accounts.Add(new Account { Id = "payg", Provider = "minimax-payg", Last = PlanProviders.ParseMiniMaxWallet(
                new Dictionary<string,object> { { "available_amount", "67.123456789" } }) });
            var amount = WidgetCatalog.Quotas(raw, null).QuotaAccounts.Single().Metrics.Single();
            Check(amount.Value == 67.123456789m && amount.Unit == "原始单位" && !amount.Limit.HasValue && !amount.ResetUtc.HasValue,
                "Provider raw balances retain their precision and never acquire an inferred currency, cap or reset");
        }

        private static void Check(bool ok, string what) { if (!ok) throw new Exception("Quota detail model test failed: " + what); }
    }
}
