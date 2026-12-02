using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal static class FeedCollectionTests
    {
        internal static void Run(string directory)
        {
            var first = "https://one.example/rss"; var second = "https://two.example/atom";
            var article = new WidgetArticle { Source = "One", Title = "新文章", Link = "https://one.example/a", PublishedUtc = DateTime.UtcNow };
            var older = new WidgetArticle { Source = "Two", Title = "旧文章", PublishedUtc = DateTime.UtcNow.AddDays(-1) };
            bool offline = false;
            var feeds = new FeedCollection((url, token) => Task.FromResult(offline && url == first ?
                new WidgetReading { Failed = true, Status = "连接失败" } : new WidgetReading {
                    Articles = url == first ? new List<WidgetArticle> { article } : new List<WidgetArticle> { older, article } }));
            var sources = new[] { first, second };
            var feed = feeds.ReadAsync(sources, CancellationToken.None).GetAwaiter().GetResult();
            Check(feed.Articles.SequenceEqual(new[] { article, older }), "Merge sorts by date and deduplicates links across sources");
            offline = true;
            feed = feeds.ReadAsync(sources, CancellationToken.None).GetAwaiter().GetResult();
            Check(feed.Articles.Count == 2 && feed.Detail.Contains("one.example") && !feed.Failed, "A single source failure retains articles and marks individual failure");
            Check(feeds.ReadAsync(new string[0], CancellationToken.None).Result.Articles.Count == 0, "Empty list skips fetching");
            var large = new FeedCollection((url, token) => Task.FromResult(new WidgetReading {
                Articles = Enumerable.Range(0, 90).Select(i => new WidgetArticle { Title = "文章 " + i,
                    Source = url, Link = url + "/" + i, Text = "完整正文", PublishedUtc = DateTime.UtcNow.Date.AddMinutes(-i) })
                    .Concat(new[] { new WidgetArticle { Link = "https://one.example/shared", Source = url, Title = "转载", IsSummaryOnly = url == first,
                        Text = url == first ? "短摘要" : "完整转载正文" } }).ToList() }));
            var many = large.ReadAsync(sources, CancellationToken.None).GetAwaiter().GetResult();
            Check(many.Articles.Count == 181 && many.Status.Contains("181") &&
                many.Articles.Single(a => a.Link == "https://one.example/shared").Text == "完整转载正文" &&
                many.Articles.Any(a => a.Link == second + "/89"), "All source entries survive aggregation and the richest duplicate is retained");

            var store = new Store(directory);
            var prefs = store.Load();
            Check(WidgetCatalog.Enabled(prefs).First() == "feed" && FeedCollection.NormalizeSources(prefs.FeedSources).Count == 2, "First launch has news sources");
            prefs.FeedSources = new List<string> { first + "#x", "file:///bad", second, first, "https://login:secret@example.org" };
            prefs.Widgets = new List<string> { "clock", "feed", "clock", "retired" };
            prefs.ReadArticles = new List<string> { FeedCollection.ArticleKey(article) };
            store.Save(prefs);
            var restored = new Store(directory).Load();
            Check(WidgetCatalog.Enabled(restored).SequenceEqual(new[] { "clock", "feed" }) &&
                FeedCollection.NormalizeSources(restored.FeedSources).SequenceEqual(sources) && restored.ReadArticles.Contains(FeedCollection.ArticleKey(article)),
                "Subscription selection, order and read marker survive reopening the encrypted store");
            restored.FeedSources.Clear(); restored.Widgets.Clear();
            Check(FeedCollection.NormalizeSources(restored.FeedSources).Count == 0 && WidgetCatalog.Enabled(restored).Count == 0, "An intentionally empty selection stays empty");
            VerifyReaderMigration(first, second);
        }
        private static void VerifyReaderMigration(string first, string second)
        {
            string key = "QUOTADESK_READER_TEST_DIR";
            string previous = Environment.GetEnvironmentVariable(key);
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "QuotaDesk-ReaderQA-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable(key, dir);
            try
            {
                var legacy = new Preferences { FeedSources = new List<string> { first, second }, DarkPalette = true,
                    ReadArticles = new List<string> { "read-marker" } };
                legacy.Accounts.Add(new Account { Id = "unused", Secret = "private-fixture-key" });
                Dashboard.PrepareReader(legacy);
                var reader = new ReaderStore();
                var migrated = reader.Load();
                Check(migrated.Sources.SequenceEqual(legacy.FeedSources) && migrated.DarkPalette &&
                    migrated.ReadArticles.SequenceEqual(legacy.ReadArticles), "Existing feed sources, palette and reading history migrated");
                byte[] cipher = System.IO.File.ReadAllBytes(System.IO.Path.Combine(dir, "reader.bin"));
                Check(!System.Text.Encoding.UTF8.GetString(cipher).Contains(first), "Feed settings encrypted at rest");
                byte[] plain = System.Security.Cryptography.ProtectedData.Unprotect(cipher, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                try { Check(!System.Text.Encoding.UTF8.GetString(plain).Contains("private-fixture-key"), "Reader storage excludes provider credentials"); }
                finally { Array.Clear(plain, 0, plain.Length); }
                migrated.Sources.Clear(); migrated.ReadArticles.Add("new-marker");
                reader.Save(migrated);
                Dashboard.PrepareReader(legacy);
                var reopened = new ReaderStore().Load();
                Check(reopened.Sources.Count == 0 && reopened.ReadArticles.Contains("new-marker"), "Reopening the dashboard preserves the reader's own changes");
            }
            finally
            {
                Environment.SetEnvironmentVariable(key, previous);
                System.IO.File.Delete(System.IO.Path.Combine(dir, "reader.bin"));
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir);
            }
        }
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    }
}
