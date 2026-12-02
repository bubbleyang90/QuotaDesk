using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace QuotaDesk
{
    internal static class AdapterTests
    {
        public static void Run()
        {
            TestCatalog();
            TestBalances();
            TestOpenRouterKey();
            TestOpenCodeGo();
            TestCodexWindows();
            TestMiniMax();
            TestMiniMaxWallet();
        }

        private static void TestCatalog()
        {
            var ids = new HashSet<string>();
            foreach (var provider in Catalog.All)
                Check(ids.Add(provider.Id), "Duplicate provider ID: " + provider.Id);

            foreach (var id in new[] { "deepseek", "openrouter", "openrouter-key", "minimax-payg" })
                CheckProvider(id, false, false, true);
            foreach (var id in new[] { "minimax-intl", "opencode-go" })
                CheckProvider(id, true, false, true);
            CheckProvider("codex", true, false, false);
            foreach (var id in new[] { "chatgpt-manual", "manual-plan" })
                CheckProvider(id, true, true, false);
            foreach (var id in new[] { "opencode-wallet", "openai-wallet", "manual-api" })
                CheckProvider(id, false, true, false);
        }

        private static void CheckProvider(string id, bool plan, bool manual, bool usesKey)
        {
            var p = Catalog.Find(id);
            Check(p != null && p.Plan == plan && p.Manual == manual && p.UsesKey == usesKey, "Provider settings: " + id);
        }

        private static void TestBalances()
        {
            var currencies = BalanceProviders.ParseDeepSeek(Body(@"{
                ""balance_infos"":[{""currency"":""CNY"",""total_balance"":""110.05""},
                                   {""currency"":""USD"",""total_balance"":""0.00""}]}")).Metrics;
            Check(currencies.Count == 2 && currencies[0].Value == 110.05m && currencies[0].Unit == "CNY" &&
                currencies[1].Value == 0 && currencies[1].Unit == "USD", "DeepSeek currency amounts");
            Invalid(() => BalanceProviders.ParseDeepSeek(Body(@"{""balance_infos"":[{""currency"":""CNY""}]}")), "Missing DeepSeek amount");
            Invalid(() => BalanceProviders.ParseDeepSeek(Body(@"{""balance_infos"":[]}")), "Empty DeepSeek balances");

            var balance = BalanceProviders.ParseOpenRouter(Body(@"{""data"":{""total_credits"":100.5,""total_usage"":25.75}}")).Metrics[0];
            Check(balance.Value == 74.75m && balance.Unit == "USD", "OpenRouter account balance");
            Invalid(() => BalanceProviders.ParseOpenRouter(Body(@"{""data"":{""total_credits"":100}}")), "Missing OpenRouter usage");
        }

        private static void TestOpenRouterKey()
        {
            var unlimited = Catalog.ParseKey(Body(@"{""data"":{""limit"":null,""limit_remaining"":null,""usage_monthly"":4.25}}")).Metrics[0];
            Check(unlimited.Value == 4.25m && !unlimited.Limit.HasValue && unlimited.Unit == "USD" && unlimited.Label.Contains("已用"),
                "Uncapped key reports spend");
            var exhausted = Catalog.ParseKey(Body(@"{""data"":{""limit"":10,""limit_remaining"":0,""usage_monthly"":4.25}}")).Metrics[0];
            Check(exhausted.Value == 0 && exhausted.Limit == 10 && exhausted.Label.Contains("剩余"), "Exhausted capped key");
            var scoped = Catalog.ParseKey(Body(@"{
                ""data"":{""limit"":null,""limit_remaining"":null,""usage_monthly"":4.25,
                ""effective_budget"":{""remaining_usd"":0,""limit_usd"":50,""resets_at"":""2026-10-12T00:00:00Z""},
                ""free_model_daily_requests"":{""remaining"":38,""limit"":50}}}")).Metrics;
            Check(scoped.Count == 3 && scoped[1].Value == 0 && scoped[1].ResetUtc.HasValue && scoped[2].Value == 38 && scoped[2].Unit == "次", "OpenRouter effective budget and free request quota");
            Invalid(() => Catalog.ParseKey(Body(@"{""data"":{""usage_monthly"":4.25}}")), "Absent limit_remaining is not unlimited");
            Invalid(() => Catalog.ParseKey(Body(@"{""data"":{""limit_remaining"":null,""usage_monthly"":null}}")), "Missing uncapped usage");
            Invalid(() => Catalog.ParseKey(Body(@"{""data"":{""limit_remaining"":""unknown"",""limit"":10}}")), "Malformed key balance");
        }

        private static void TestOpenCodeGo()
        {
            var windows = Catalog.ParseGo(Body(@"{
                ""usage"":{
                    ""rolling"":{""percent"":12.5,""resetsAt"":""2026-11-27T10:00:00+08:00""},
                    ""weekly"":{""percent"":0},
                    ""monthly"":{""percent"":100}}}")).Metrics;
            Check(windows.Count == 3 && windows[0].Value == 87.5m && windows[1].Value == 100 && windows[2].Value == 0,
                "OpenCode Go rolling, weekly and monthly allowances");
            Check(windows[0].Unit == "%" && windows[0].Limit == 100 &&
                windows[0].ResetUtc == new DateTime(2026, 11, 27, 2, 0, 0, DateTimeKind.Utc) &&
                windows[0].ResetUtc.Value.Kind == DateTimeKind.Utc && !windows[1].ResetUtc.HasValue, "OpenCode Go UTC reset");
            Invalid(() => Catalog.ParseGo(Body(@"{""usage"":{""rolling"":{""percent"":1},""weekly"":{""percent"":2}}}")), "Missing Go month window");
            Invalid(() => Catalog.ParseGo(Body(@"{""usage"":{""rolling"":{""percent"":101}}}")), "Invalid Go percentage");
        }

        private static void TestCodexWindows()
        {
            var windows = CodexPlan.Parse(Body(@"{
                ""rateLimits"":{""primary"":{""usedPercent"":99}},
                ""rateLimitsByLimitId"":{
                    ""codex"":{""primary"":{""usedPercent"":25,""windowDurationMins"":300,""resetsAt"":3600},
                               ""secondary"":{""usedPercent"":60,""windowDurationMins"":10080}},
                    ""other"":{""limitName"":""Other"",""primary"":{""usedPercent"":0}}}}")).Metrics;
            Check(windows.Count == 3, "Codex multi-bucket view supersedes legacy duplicate");
            var primary = windows.Find(m => m.Value == 75);
            Check(primary != null && primary.Limit == 100 && primary.Unit == "%" &&
                primary.ResetUtc == new DateTime(1970, 1, 1, 1, 0, 0, DateTimeKind.Utc), "Codex primary window");
            Check(windows.Exists(m => m.Value == 40 && !m.ResetUtc.HasValue) &&
                windows.Exists(m => m.Value == 100 && m.Label.Contains("Other")), "Codex weekly and extra model window");
            var legacy = CodexPlan.Parse(Body(@"{""rateLimits"":{""primary"":{""usedPercent"":100},""secondary"":null}}")).Metrics;
            Check(legacy.Count == 1 && legacy[0].Value == 0, "Codex single-bucket legacy result");
            Invalid(() => CodexPlan.Parse(Body(@"{""rateLimits"":{""primary"":{}}}")), "Missing Codex usedPercent");
        }

        private static void TestMiniMax()
        {
            var windows = PlanProviders.ParseMiniMax(Body(@"{
                ""base_resp"":{""status_code"":0},
                ""model_remains"":[
                    {""model_name"":""general"",""start_time"":86400000,""end_time"":104399999,
                     ""current_interval_remaining_percent"":0,""current_weekly_remaining_percent"":80,""weekly_boost_permille"":1500},
                    {""model_name"":""legacy"",""current_interval_usage_count"":12,""current_interval_total_count"":50},
                    {""model_name"":""excluded"",""current_interval_status"":3,""current_interval_remaining_percent"":100}]}")).Metrics;
            Check(windows.Count == 3 && windows[0].Value == 0 && windows[0].Label.Contains("5 小时") &&
                windows[0].ResetUtc == new DateTime(1970, 1, 2, 4, 59, 59, 999, DateTimeKind.Utc), "MiniMax exhausted 5-hour window");
            Check(windows[1].Value == 120 && windows[1].Limit == 150 && windows[1].Unit == "%", "MiniMax boosted weekly allowance");
            Check(windows[2].Value == 12 && windows[2].Limit == 50 && windows[2].Unit == "配额单位", "MiniMax remaining count");
            Invalid(() => PlanProviders.ParseMiniMax(Body(@"{""base_resp"":{""status_code"":1004}}")), "MiniMax error response");
            Invalid(() => PlanProviders.ParseMiniMax(Body(@"{""model_remains"":[]}")), "Missing MiniMax windows");
        }

        private static void TestMiniMaxWallet()
        {
            var wallet = PlanProviders.ParseMiniMaxWallet(Body(@"{
                ""base_resp"":{""status_code"":0},""available_amount"":""12.003450"",
                ""cash_balance"":""1.00"",""owed_amount"":""0.00""}")).Metrics;
            Check(wallet.Count == 1 && wallet[0].Value == 12.003450m && wallet[0].Unit == "原始单位" &&
                wallet[0].Label == "可用余额（接口原值）", "MiniMax wallet raw scalar");
            Check(PlanProviders.ParseMiniMaxWallet(Body(@"{""available_amount"":""0""}")).Metrics[0].Value == 0,
                "Empty MiniMax wallet");
            Invalid(() => PlanProviders.ParseMiniMaxWallet(Body(@"{""cash_balance"":""1.00""}")), "Missing MiniMax wallet amount");
            Invalid(() => PlanProviders.ParseMiniMaxWallet(Body(@"{""available_amount"":""n/a""}")), "Invalid MiniMax wallet amount");
            Invalid(() => PlanProviders.ParseMiniMaxWallet(Body(@"{""base_resp"":{""status_code"":1004},""available_amount"":""0""}")),
                "MiniMax wallet authentication error");
        }

        private static Dictionary<string, object> Body(string json)
        {
            return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
        }

        private static void Invalid(Action read, string message)
        {
            try { read(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Expected InvalidDataException: " + message);
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Adapter test failed: " + message);
        }
    }
}
