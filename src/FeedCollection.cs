using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal sealed class FeedCollection
    {
        internal const int MaxSources = FeedSources.Limit;
        internal static readonly string[] Starters = FeedSources.Defaults;
        private readonly Dictionary<string, WidgetReading> cached = new Dictionary<string, WidgetReading>(StringComparer.Ordinal);
        private readonly Func<string, CancellationToken, Task<WidgetReading>> fetch;

        public FeedCollection() : this(FeedWidget.FetchAsync) { }
        internal FeedCollection(Func<string, CancellationToken, Task<WidgetReading>> fetch) { this.fetch = fetch; }

        public static string ArticleKey(WidgetArticle article)
        {
            string identity = string.IsNullOrEmpty(article.Link) ? article.LegacyReadIdentity ?? article.Source + "\n" + article.Title : article.Link;
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(identity ?? "")));
        }

        public static bool ValidUrl(string text, out string normalized)
        {
            return FeedSources.ValidUrl(text, out normalized);
        }

        public static List<string> NormalizeSources(IEnumerable<string> input)
        {
            return FeedSources.Normalize(input);
        }

        // A collection belongs to one source configuration. Requests never overlap.
        public async Task<WidgetReading> ReadAsync(IList<string> sources, CancellationToken cancel)
        {
            if (sources.Count == 0) return new WidgetReading { Id = "feed", Summary = "添加订阅源",
                Detail = "在阅读器的订阅源设置中添加 RSS 或 Atom 地址。", Status = "未配置" };
            var result = new List<WidgetReading>();
            var issues = new List<string>();
            for (int first = 0; first < sources.Count; first += 3)
            {
                var urls = sources.Skip(first).Take(3).ToList();
                var page = await Task.WhenAll(urls.Select(url => ReadSource(url, cancel))).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                for (int i = 0; i < urls.Count; i++)
                {
                    var current = page[i];
                    if (!current.Failed) cached[urls[i]] = current;
                    else
                    {
                        bool retained = cached.TryGetValue(urls[i], out current);
                        issues.Add(new Uri(urls[i]).Host + " · " + (page[i].Status ?? "读取失败") + (retained ? "（保留上次文章）" : ""));
                    }
                    if (current != null) result.Add(current);
                }
            }
            var articles = result.SelectMany(r => r.Articles)
                .GroupBy(a => string.IsNullOrEmpty(a.Link) ? a.Source + "\n" + a.Title : a.Link, StringComparer.Ordinal)
                .Select(group => group.OrderBy(a => string.IsNullOrWhiteSpace(a.Text) ? 2 : a.IsSummaryOnly ? 1 : 0)
                    .ThenByDescending(a => a.PublishedUtc).First())
                .OrderByDescending(a => a.PublishedUtc).ToList();
            return new WidgetReading { Id = "feed", Articles = articles, Failed = issues.Count == sources.Count,
                Summary = articles.Count > 0 ? articles[0].Title : issues.Count > 0 ? "订阅暂不可用" : "暂无文章",
                Detail = string.Join("\n", issues), Status = string.Format("{0} 个来源 · {1} 篇{2}", sources.Count,
                    articles.Count, issues.Count == 0 ? "" : " · " + issues.Count + " 个未更新") };
        }

        private async Task<WidgetReading> ReadSource(string url, CancellationToken cancel)
        {
            try { return await fetch(url, cancel).ConfigureAwait(false); }
            catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); }
            catch (Exception) { }
            return new WidgetReading { Id = "feed", Status = "暂时无法读取", Failed = true };
        }
    }
}
