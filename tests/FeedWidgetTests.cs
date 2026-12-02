using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal static class FeedWidgetTests
    {
        private sealed class Transport : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> reply;
            public readonly List<Uri> Requests = new List<Uri>();
            public Transport(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> reply) { this.reply = reply; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                Requests.Add(request.RequestUri);
                return reply(request, cancel);
            }
        }

        private static Task<HttpResponseMessage> Response(string xml)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "application/xml") });
        }

        private static WidgetReading Read(string xml)
        {
            using (var client = new HttpClient(new Transport((r,c) => Response(xml))))
                return FeedWidget.FetchAsync(client, "https://test.invalid/path/news.xml", CancellationToken.None, TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        }

        private static void Assert(bool ok, string name)
        {
            if (!ok) throw new Exception("Feed test failed: " + name);
        }

        public static void Run()
        {
            var rss = Read(@"<rss version='2.0' xmlns:dc='http://purl.org/dc/elements/1.1/' xmlns:content='http://purl.org/rss/1.0/modules/content/'><channel><title>今日 &amp; 昨日</title>
                <item><title>中文 &amp;amp; 数学 3 &lt; 4</title><description><![CDATA[<p>第一段&nbsp;<b title='a > b'>新闻</b></p><script>ignore me</script><!-- filter --><p>第二段</p>]]></description><link>../read?id=1&amp;q=2</link><pubDate>Tue, 03 Jun 2025 12:00:00 +0800</pubDate></item>
                <item><description>没有标题</description><guid>https://test.invalid/source</guid><dc:date>2025-01-01T06:00:01Z</dc:date></item>
                <item><title>仅正文</title><content:encoded><![CDATA[<p>完整内容</p>]]></content:encoded><link>javascript:bad()</link><guid isPermaLink='false'>https://test.invalid/not-a-link</guid><pubDate>unknown</pubDate></item></channel></rss>");
            Assert(!rss.Failed && rss.Id == "feed" && rss.Summary == "今日 & 昨日" && rss.Articles.Count == 3, "RSS source and count");
            var a = rss.Articles[0];
            Assert(a.Source == rss.Summary && a.Title == "中文 & 数学 3 < 4" && a.Text == "第一段 新闻\n\n第二段" &&
                a.IsSummaryOnly && rss.Detail == a.Title, "plain text, paragraphs, XML and HTML entities");
            Assert(a.Link == "https://test.invalid/read?id=1&q=2" && a.PublishedUtc == new DateTime(2025,6,3,4,0,0,DateTimeKind.Utc) && a.PublishedUtc.Value.Kind == DateTimeKind.Utc, "absolute link and RFC date");
            Assert(rss.Articles[1].Title == "没有标题" && rss.Articles[1].Link == "https://test.invalid/source" && rss.Articles[1].PublishedUtc.HasValue, "guid and dc:date");
            Assert(rss.Articles[2].Text == "完整内容" && rss.Articles[2].Link == null && rss.Articles[2].PublishedUtc == null, "safe links and invalid date");

            var atom = Read(@"<feed xmlns='http://www.w3.org/2005/Atom' xml:base='/news/'><title>Blog</title><entry xml:base='2026/'><title>Article</title>
                <link rel='self' href='self.xml'/><link rel='enclosure' href='file.mp3'/><link type='text/html' href='post'/>
                <content type='xhtml'><div xmlns='http://www.w3.org/1999/xhtml'><p>第一</p><script>ignore</script><p>第二</p></div></content>
                <published>bad</published><updated>2026-03-01T16:20:00+08:00</updated></entry></feed>");
            a = atom.Articles.Single();
            Assert(a.Text == "第一\n\n第二" && !a.IsSummaryOnly && a.Link == "https://test.invalid/news/2026/post" &&
                a.PublishedUtc.Value.Hour == 8 && a.Source == "Blog", "Atom alternate, xml:base, XHTML, updated fallback");

            var rdf = Read(@"<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#' xmlns='http://purl.org/rss/1.0/'><channel><title>RDF</title></channel><item rdf:about='https://test.invalid/older'><title>Older</title></item></rdf:RDF>");
            Assert(rdf.Articles.Single().Link == "https://test.invalid/older", "RSS 1.0");

            foreach (string url in new[] { "javascript:x", "data:text/plain,x", "file:///x", "https://name:pass@test.invalid/x", "\\\\server\\share" })
                Assert(Read("<rss><channel><item><title>x</title><link>" + url + "</link></item></channel></rss>").Articles.Single().Link == null, "article URL restrictions");
            Assert(Read("<html><head><title>website</title></head></html>").Failed, "HTML is not a feed");
            Assert(Read("<rss><channel>").Failed, "malformed input");
            Assert(Read("<!DOCTYPE rss [<!ENTITY demo 'abc'>]><rss><channel><title>&demo;</title></channel></rss>").Failed, "DTD blocked");
            Assert(!Read("<rss><channel><title>Empty</title></channel></rss>").Failed, "empty valid feed");
            Assert(Read("<rss><channel>" + string.Concat(Enumerable.Repeat("<item><title>x</title></item>", 125)) + "</channel></rss>").Articles.Count == 125,
                "All RSS entries in the delivered feed are retained");
            string longBody = new string('文', 9000) + "。最后一个段落。";
            string longTitle = new string('题', 250);
            var full = Read("<rss xmlns:content='http://purl.org/rss/1.0/modules/content/'><channel><title>来源</title><item><title>" + longTitle +
                "</title><description>短摘要</description><content:encoded><![CDATA[<p>完整开头</p><p>" + longBody + "</p>]]></content:encoded></item></channel></rss>").Articles.Single();
            Assert(!full.IsSummaryOnly && full.Text == "完整开头\n\n" + longBody && full.Title == longTitle &&
                FeedCollection.ArticleKey(full) == FeedCollection.ArticleKey(new WidgetArticle { Source = "来源", Title = new string('题', 159) + "…" }),
                "Complete RSS body and title and compatibility with the original linkless read marker");
            var atomText = Read("<feed xmlns='http://www.w3.org/2005/Atom'><entry><title>Text</title><summary>short</summary><content type='text'>保留 &lt;T&gt;\n\n" +
                longBody + "</content></entry><entry><summary>回退摘要</summary><content type='application/octet-stream'>not text</content></entry>" +
                "<entry><content type='html'><![CDATA[<p>标签 &lt;T&gt; 或 A<b>B</b>C</p><pre>line\n  indented</pre>]]></content></entry></feed>");
            Assert(atomText.Articles[0].Text == "保留 <T>\n\n" + longBody && !atomText.Articles[0].IsSummaryOnly &&
                atomText.Articles[1].Text == "回退摘要" && atomText.Articles[1].IsSummaryOnly &&
                atomText.Articles[2].Text == "标签 <T> 或 ABC\n\nline\n  indented", "Atom full content wins, with binary fallback, literal markup and code indentation");
            var shortPosts = Read("<rss xmlns:c='http://purl.org/rss/1.0/modules/content/'><channel>" +
                "<item><title>社区速递 168</title><description>本周社区热议… 查看全文</description><c:encoded><![CDATA[<p>本周社区热议… <a href='https://test.invalid/a'>查看全文</a></p>]]></c:encoded></item>" +
                "<item><c:encoded><![CDATA[<p>另一条预览内容</p><a href='/all'>Read more →</a>]]></c:encoded></item>" +
                "<item><c:encoded>仅用一句话写完的短文。</c:encoded></item></channel></rss>").Articles;
            Assert(shortPosts[0].IsSummaryOnly && shortPosts[1].IsSummaryOnly && !shortPosts[2].IsSummaryOnly,
                "Publisher continue-reading links mark truncated content without classifying every short post as a preview");

            var unused = new Transport((r,c) => { throw new Exception("unexpected request"); });
            using (var client = new HttpClient(unused))
            {
                var empty = FeedWidget.FetchAsync(client," ",CancellationToken.None,TimeSpan.FromSeconds(2)).Result;
                var invalid = FeedWidget.FetchAsync(client,"file:///ignored",CancellationToken.None,TimeSpan.FromSeconds(2)).Result;
                Assert(!empty.Failed && empty.Status == "待设置" && invalid.Failed && unused.Requests.Count == 0, "invalid and unconfigured never fetch");
            }
            var redirect = new Transport((req,c) => {
                if (req.RequestUri.AbsolutePath == "/start")
                {
                    var hop = new HttpResponseMessage(HttpStatusCode.Redirect);
                    hop.Headers.Location = new Uri("/moved/feed",UriKind.Relative);
                    return Task.FromResult(hop);
                }
                return Response("<rss><channel><item><title>x</title><link>post</link></item></channel></rss>");
            });
            using (var client = new HttpClient(redirect))
                Assert(FeedWidget.FetchAsync(client,"https://test.invalid/start",CancellationToken.None,TimeSpan.FromSeconds(2)).Result.Articles[0].Link ==
                    "https://test.invalid/moved/post" && redirect.Requests.Count == 2, "redirect base");
            var unsafeHop = new Transport((r,c) => {
                var reply = new HttpResponseMessage(HttpStatusCode.Redirect); reply.Headers.Location = new Uri("file:///bad"); return Task.FromResult(reply);
            });
            using (var client = new HttpClient(unsafeHop))
                Assert(FeedWidget.FetchAsync(client,"https://test.invalid/",CancellationToken.None,TimeSpan.FromSeconds(2)).Result.Failed && unsafeHop.Requests.Count == 1, "unsafe redirect");
            using (var client = new HttpClient(new Transport((r,c) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)))))
                Assert(FeedWidget.FetchAsync(client,"https://test.invalid/",CancellationToken.None,TimeSpan.FromSeconds(2)).Result.Detail.Contains("404"), "HTTP error");
            using (var client = new HttpClient(new Transport((r,c) => Response(new string('a', FeedWidget.MaxBytes + 1)))))
                Assert(FeedWidget.FetchAsync(client,"https://test.invalid/",CancellationToken.None,TimeSpan.FromSeconds(2)).Result.Status == "订阅过大", "byte limit");
            using (var client = new HttpClient(new Transport(async (r,c) => {
                await Task.Delay(Timeout.Infinite,c).ConfigureAwait(false); return new HttpResponseMessage();
            })))
            {
                var timeout = FeedWidget.FetchAsync(client,"https://test.invalid/",CancellationToken.None,TimeSpan.FromMilliseconds(15)).Result;
                Assert(timeout.Failed && timeout.Status == "读取超时", "deadline");
                using (var stop = new CancellationTokenSource())
                {
                    var task = FeedWidget.FetchAsync(client,"https://test.invalid/",stop.Token,TimeSpan.FromSeconds(5));
                    stop.Cancel();
                    bool canceled = false;
                    try { task.GetAwaiter().GetResult(); } catch (OperationCanceledException) { canceled = true; }
                    Assert(canceled, "user cancellation propagates");
                }
            }
        }
    }
}
