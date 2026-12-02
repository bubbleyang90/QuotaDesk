using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal static class BalanceProviders
    {
        public static async Task<Snapshot> DeepSeek(string secret, CancellationToken ct)
        {
            var body = await Net.Get("https://api.deepseek.com/user/balance", secret, ct).ConfigureAwait(false);
            return ParseDeepSeek(body);
        }

        public static async Task<Snapshot> OpenRouter(string secret, CancellationToken ct)
        {
            // Account credit totals require a management key. The ordinary key endpoint only reports its own cap.
            var body = await Net.Get("https://openrouter.ai/api/v1/credits", secret, ct).ConfigureAwait(false);
            return ParseOpenRouter(body);
        }

        internal static Snapshot ParseDeepSeek(Dictionary<string, object> data)
        {
            object rows;
            if (data == null || !data.TryGetValue("balance_infos", out rows) || !(rows is IList))
                throw new InvalidDataException("DeepSeek 返回的数据缺少余额列表。");

            var snapshot = new Snapshot();
            foreach (var row in (IList)rows)
            {
                var balance = row as Dictionary<string, object>;
                object rawCurrency;
                if (balance == null || !balance.TryGetValue("currency", out rawCurrency))
                    throw new InvalidDataException("DeepSeek 返回的数据缺少余额币种。");

                var currency = rawCurrency as string;
                if (currency != "CNY" && currency != "USD")
                    throw new InvalidDataException("DeepSeek 返回了未识别的币种。");

                snapshot.Metrics.Add(new Metric
                {
                    Label = "账户余额",
                    Unit = currency,
                    Value = ReadAmount(balance, "total_balance")
                });
            }
            if (snapshot.Metrics.Count == 0)
                throw new InvalidDataException("DeepSeek 没有返回任何币种的余额。");
            return snapshot;
        }

        internal static Snapshot ParseOpenRouter(Dictionary<string, object> data)
        {
            object rawAccount;
            if (data == null || !data.TryGetValue("data", out rawAccount) || !(rawAccount is Dictionary<string, object>))
                throw new InvalidDataException("OpenRouter 返回的数据缺少账户信息。");

            var account = (Dictionary<string, object>)rawAccount;
            var purchased = ReadAmount(account, "total_credits");
            var spent = ReadAmount(account, "total_usage");
            var snapshot = new Snapshot();
            try
            {
                snapshot.Metrics.Add(new Metric { Label = "账户余额", Unit = "USD", Value = purchased - spent });
            }
            catch (OverflowException)
            {
                throw new InvalidDataException("OpenRouter 返回的金额超出可显示范围。");
            }
            return snapshot;
        }

        private static decimal ReadAmount(Dictionary<string, object> fields, string field)
        {
            object raw;
            decimal value;
            if (!fields.TryGetValue(field, out raw) ||
                !decimal.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw new InvalidDataException("余额接口返回的数值字段无效（" + field + "）。");
            return value;
        }
    }
}
