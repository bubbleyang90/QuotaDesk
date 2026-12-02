using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuotaDesk
{
    public class Metric
    {
        public string Label, Unit;
        public decimal Value;
        public decimal? Limit;
        public DateTime? ResetUtc;
    }

    public class Snapshot
    {
        public DateTime FetchedUtc = DateTime.UtcNow;
        public List<Metric> Metrics = new List<Metric>();
    }

    public class Account
    {
        public string Id, Provider, Name, Secret, ManualUnit;
        public decimal? ManualRemaining, ManualLimit;
        public DateTime? ManualReset;
        public Snapshot Last;
    }

    public class Preferences
    {
        public int IntervalMinutes = 15;
        public bool Topmost = true;
        public bool DarkPalette;
        public string WidgetMonitor;
        public double? WidgetX, WidgetY;
        public double? WidgetWidth, WidgetHeight, PanelWidth, PanelHeight;
        public List<string> Widgets, FeedSources, ReadArticles;
        public Dictionary<string, int> TileWidths;
        public Dictionary<string, List<string>> ItemOrders;
        public List<Account> Accounts = new List<Account>();
    }

    internal class Provider
    {
        public string Id, Name, Mark, BadgeRole, Help, Link;
        public bool Plan, Manual;
        public bool UsesKey { get { return !Manual && Id != "codex"; } }
        public override string ToString() { return Name; }
        public Provider(string id, string name, string mark, string badgeRole, bool plan, bool manual, string help, string link)
        {
            Id = id; Name = name; Mark = mark; BadgeRole = badgeRole; Plan = plan; Manual = manual; Help = help; Link = link;
        }
    }

    internal static class Catalog
    {
        public static readonly Provider[] All = {
            new Provider("deepseek", "DeepSeek", "D", "BadgeBlue", false, false, "使用 DeepSeek 开放平台 API Key，按账户原币种显示可用余额。", "https://platform.deepseek.com/"),
            new Provider("minimax-intl", "MiniMax Global", "M", "BadgeMauve", true, false, "使用 MiniMax 国际站的套餐密钥，查询各用量窗口的剩余配额。", "https://platform.minimax.io/console/usage"),
            new Provider("minimax-payg", "MiniMax Global · API 余额", "M", "BadgeMauve", false, false, "使用国际站按量 API Key。显示官方 CLI 返回的可用余额原值，币种和计量单位请以账户控制台为准。", "https://platform.minimax.io/console"),
            new Provider("opencode-go", "OpenCode Go", "oc", "BadgeSlate", true, false, "使用订阅所在工作区的 Go 密钥，读取 5 小时、周、月三个窗口。", "https://opencode.ai/console"),
            new Provider("openrouter", "OpenRouter · 账户余额", "OR", "BadgeIris", false, false, "使用 Management Key 读取整个账户的美元余额。持有普通 API Key 时可选「OpenRouter · 密钥额度」。", "https://openrouter.ai/settings/management-keys"),
            new Provider("openrouter-key", "OpenRouter · 密钥额度", "OR", "BadgeIris", false, false, "使用普通 API Key 查询这把密钥的限额。也会显示接口返回的生效预算和免费模型剩余次数。", "https://openrouter.ai/settings/keys"),
            new Provider("codex", "ChatGPT · Codex 套餐", "C", "BadgeSage", true, false, "通过本机 Codex 读取已登录 ChatGPT 账户的 Codex 使用窗口。请先在本机 Codex 中使用 ChatGPT 登录。", "https://chatgpt.com/codex/settings/usage"),
            new Provider("chatgpt-manual", "ChatGPT · 网页聊天", "C", "BadgeSage", true, true, "按 ChatGPT 页面显示的模型、窗口或重置时间填写，可为不同模型分别添加记录。", "https://chatgpt.com/"),
            new Provider("openai-wallet", "OpenAI · API 余额", "AI", "BadgeSage", false, true, "打开 API 组织的 Billing 页面，按页面显示的余额填写。", "https://platform.openai.com/settings/organization/billing/overview"),
            new Provider("opencode-wallet", "OpenCode · 钱包余额", "oc", "BadgeSlate", false, true, "将 OpenCode Console 的 Billing 页面显示的可用金额填入此处。", "https://opencode.ai/console"),
            new Provider("manual-plan", "自定义订阅套餐", "+", "BadgeSlate", true, true, "填写厂商显示的剩余额度和单位，稍后可在账户卡片中更新。", null),
            new Provider("manual-api", "自定义 API 额度", "+", "BadgeSlate", false, true, "填写账户可用余额或剩余调用量，单位可选币种、次数或 tokens。", null)
        };

        public static Provider Find(string id)
        {
            return Array.Find(All, delegate(Provider p) { return p.Id == id; });
        }

        public static async Task<Snapshot> Fetch(Account a, CancellationToken ct)
        {
            switch (a.Provider)
            {
                case "deepseek": return await BalanceProviders.DeepSeek(a.Secret, ct);
                case "openrouter": return await BalanceProviders.OpenRouter(a.Secret, ct);
                case "minimax-intl":
                case "minimax-payg": return await PlanProviders.FetchAsync(a.Provider, a.Secret, ct);
                case "codex": return await CodexPlan.FetchAsync(ct);
                case "opencode-go": return ParseGo(await Net.Get("https://opencode.ai/inference/go/v1/usage", a.Secret, ct));
                case "openrouter-key": return ParseKey(await Net.Get("https://openrouter.ai/api/v1/key", a.Secret, ct));
                default: throw new InvalidDataException("当前版本无法读取此数据源。");
            }
        }

        private static Dictionary<string, object> Child(Dictionary<string,object> dict, string key)
        {
            object item;
            if (dict == null || !dict.TryGetValue(key, out item) || !(item is Dictionary<string,object>))
                throw new InvalidDataException("厂商返回的数据缺少额度字段。");
            return (Dictionary<string,object>)item;
        }

        private static decimal Number(Dictionary<string,object> dict, string key)
        {
            decimal? value = OptionalNumber(dict, key);
            if (!value.HasValue) throw new InvalidDataException("厂商返回的数值不可读取。");
            return value.Value;
        }

        private static decimal? OptionalNumber(Dictionary<string,object> dict, string key)
        {
            object item;
            decimal number;
            return dict.TryGetValue(key, out item) && decimal.TryParse(Convert.ToString(item, CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out number) ? number : (decimal?)null;
        }

        internal static Snapshot ParseGo(Dictionary<string,object> body)
        {
            var usage = Child(body, "usage");
            var snapshot = new Snapshot();
            string[] windows = { "rolling", "weekly", "monthly" };
            string[] labels = { "5 小时剩余", "本周剩余", "本月剩余" };
            for (int i = 0; i < windows.Length; i++)
            {
                var meter = Child(usage, windows[i]);
                decimal used = Number(meter, "percent");
                if (used < 0 || used > 100) throw new InvalidDataException("厂商返回的用量百分比超出范围。");
                var metric = new Metric { Label = labels[i], Value = 100 - used, Limit = 100, Unit = "%" };
                object value;
                DateTimeOffset reset;
                if (meter.TryGetValue("resetsAt", out value) && value != null && DateTimeOffset.TryParse(value as string,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out reset)) metric.ResetUtc = reset.UtcDateTime;
                snapshot.Metrics.Add(metric);
            }
            return snapshot;
        }

        internal static Snapshot ParseKey(Dictionary<string,object> body)
        {
            var data = Child(body, "data");
            var snapshot = new Snapshot();
            object limit;
            if (!data.TryGetValue("limit_remaining", out limit)) throw new InvalidDataException("未返回密钥限额字段。");
            if (limit == null)
                snapshot.Metrics.Add(new Metric { Label = "本月已用 · 密钥未设上限", Value = Number(data, "usage_monthly"), Unit = "USD" });
            else
                snapshot.Metrics.Add(new Metric { Label = "密钥剩余额度", Value = Number(data, "limit_remaining"), Limit = Number(data, "limit"), Unit = "USD" });
            object value;
            if (data.TryGetValue("effective_budget", out value) && value is Dictionary<string,object>)
            {
                var budget = (Dictionary<string,object>)value;
                decimal? remaining = OptionalNumber(budget, "remaining_usd");
                if (remaining.HasValue)
                {
                    var metric = new Metric { Label = "生效预算剩余", Unit = "USD", Value = remaining.Value, Limit = OptionalNumber(budget, "limit_usd") };
                    DateTimeOffset reset;
                    if (budget.TryGetValue("resets_at", out value) && DateTimeOffset.TryParse(value as string, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out reset))
                        metric.ResetUtc = reset.UtcDateTime;
                    snapshot.Metrics.Add(metric);
                }
            }
            if (data.TryGetValue("free_model_daily_requests", out value) && value is Dictionary<string,object>)
            {
                var free = (Dictionary<string,object>)value;
                decimal? remaining = OptionalNumber(free, "remaining");
                if (remaining.HasValue)
                    snapshot.Metrics.Add(new Metric { Label = "免费模型今日剩余", Unit = "次", Value = remaining.Value, Limit = OptionalNumber(free, "limit") });
            }
            return snapshot;
        }
    }

    internal static class Net
    {
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1024 * 1024 };

        public static async Task<Dictionary<string,object>> Get(string url, string secret, CancellationToken ct)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
                request.Headers.Accept.ParseAdd("application/json");
                using (var response = await Client.SendAsync(request, ct).ConfigureAwait(false))
                {
                    int status = (int)response.StatusCode;
                    if (!response.IsSuccessStatusCode)
                    {
                        string hint = status == 401 ? "密钥无效或已过期" : status == 403 ? "请检查密钥权限和套餐类型" :
                            status == 429 ? "查询频繁，请稍后刷新" : status >= 500 ? "厂商服务暂不可用" : "厂商未接受查询";
                        throw new InvalidDataException(hint + "（HTTP " + status + "）。");
                    }
                    string raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    try
                    {
                        var data = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string,object>;
                        if (data != null) return data;
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                    throw new InvalidDataException("厂商返回的数据格式无法识别。");
                }
            }
        }
    }
}
