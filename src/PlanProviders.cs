using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal static class PlanProviders
    {
        // Official endpoint and plan window rules: https://platform.minimax.io/docs/m-plan/faq
        internal static async Task<Snapshot> FetchAsync(string providerId, string key, CancellationToken ct)
        {
            if (providerId == "minimax-payg")
            {
                var wallet = await Net.Get("https://api.minimax.io/account/query_balance", key, ct).ConfigureAwait(false);
                return ParseMiniMaxWallet(wallet);
            }
            if (providerId != "minimax-intl")
                throw new ArgumentException("无法识别套餐服务商。", "providerId");
            var body = await Net.Get("https://www.minimax.io/v1/token_plan/remains", key, ct).ConfigureAwait(false);
            return ParseMiniMax(body);
        }

        private static void CheckStatus(Dictionary<string, object> body)
        {
            object raw = Field(body, "base_resp");
            if (raw != null && Number(raw as Dictionary<string, object>, "status_code") != 0)
                throw new InvalidDataException("MiniMax 返回查询错误，请检查国际站密钥和账户类型。");
        }

        internal static Snapshot ParseMiniMaxWallet(Dictionary<string, object> body)
        {
            CheckStatus(body);
            var available = Number(body, "available_amount");
            if (!available.HasValue)
                throw new InvalidDataException("MiniMax 未返回有效的可用余额。");
            // The official CLI's balance view shows this field verbatim without a currency or scale.
            var result = new Snapshot();
            result.Metrics.Add(new Metric { Label = "可用余额（接口原值）", Unit = "原始单位", Value = available.Value });
            return result;
        }

        internal static Snapshot ParseMiniMax(Dictionary<string, object> body)
        {
            CheckStatus(body);
            var rows = Field(body, "model_remains") as IList;
            if (rows == null)
                throw new InvalidDataException("MiniMax 响应缺少套餐用量列表。");
            var result = new Snapshot();
            foreach (object item in rows)
            {
                var row = item as Dictionary<string, object>;
                var model = Field(row, "model_name") as string;
                if (string.IsNullOrWhiteSpace(model)) continue;
                string label = model == "general" ? "共享额度" : model;
                AddWindow(result, row, label, false);
                AddWindow(result, row, label, true);
            }
            if (result.Metrics.Count == 0)
                throw new InvalidDataException("当前套餐未返回可计量的额度窗口。");
            return result;
        }

        // Provider schema and count semantics are defined by MiniMax-AI/cli in
        // src/types/api.ts, src/utils/quota.ts and src/output/quota-table.ts.
        private static void AddWindow(Snapshot result, Dictionary<string, object> row, string model, bool weekly)
        {
            string prefix = weekly ? "current_weekly_" : "current_interval_";
            // Status 3 does not represent a finite bucket. Some excluded models even report 100%.
            if (Number(row, prefix + "status") == 3) return;
            var percent = Number(row, prefix + "remaining_percent");
            var end = ReadUtc(row, weekly ? "weekly_end_time" : "end_time");
            string label = model + " · " + (weekly ? "每周" : IntervalLabel(row, end)) + "剩余";
            var boost = weekly ? Number(row, "weekly_boost_permille") : null;
            if (percent >= 0 && percent <= 100)
            {
                // Boosted plans use the base quota as the unit. Keep their value above 100% visible.
                decimal ceiling = (boost.HasValue && boost >= 0) ? boost.Value / 10m : 100m;
                result.Metrics.Add(new Metric
                {
                    Label = label, Unit = "%", Value = percent.Value / 100m * ceiling,
                    Limit = ceiling, ResetUtc = end
                });
                return;
            }
            if (percent.HasValue) return;

            // Legacy count-only responses use *_usage_count for the remaining quota.
            var remaining = Number(row, prefix + "usage_count");
            var total = Number(row, prefix + "total_count");
            if (total > 0 && remaining >= 0 && remaining <= total)
            {
                result.Metrics.Add(new Metric
                {
                    Label = label, Unit = "配额单位", Value = remaining.Value, Limit = total, ResetUtc = end
                });
            }
        }

        private static string IntervalLabel(Dictionary<string, object> row, DateTime? end)
        {
            var start = ReadUtc(row, "start_time");
            if (!start.HasValue || !end.HasValue) return "当前窗口";
            var span = end.Value - start.Value;
            // End timestamps may mark the last millisecond of the period.
            if (Math.Abs(span.TotalHours - 5) < 0.001) return "5 小时";
            if (Math.Abs(span.TotalHours - 24) < 0.001) return "每日";
            return "当前窗口";
        }

        private static DateTime? ReadUtc(Dictionary<string, object> row, string key)
        {
            decimal? milliseconds = Number(row, key);
            if (!milliseconds.HasValue || milliseconds <= 0 || milliseconds > 253402300799999m) return null;
            return DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds.Value).UtcDateTime;
        }

        private static object Field(Dictionary<string, object> row, string key)
        {
            object raw;
            return row != null && row.TryGetValue(key, out raw) ? raw : null;
        }

        private static decimal? Number(Dictionary<string, object> row, string key)
        {
            decimal number;
            string raw = Convert.ToString(Field(row, key), CultureInfo.InvariantCulture);
            return decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                ? number : (decimal?)null;
        }
    }
}
