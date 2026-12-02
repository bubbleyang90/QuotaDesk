using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal static class ArticlePageTests
    {
        private sealed class Transport : HttpMessageHandler
        {
            internal Func<Uri, HttpResponseMessage> Reply;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            { return Task.FromResult(Reply(request.RequestUri)); }
        }

        internal static void Run()
        {
            string longBody = new string('文', 42000);
            string html = "<html><body><nav>导航推荐</nav><article><header>转发按钮</header>" +
                "<div class='article__main__content wangEditor-txt'><h2>开头</h2><p>来自<b>作者</b>的正文</p>" +
                "<!-- 假标签 --><p>" + longBody + "</p><script>escaped='</div>';</script>" +
                "<div aria-hidden='true'>隐藏区域</div><p>最后一段 &amp; 参考</p></div>" +
                "<footer>版权菜单</footer><div class='comments-area'><p>网友评论</p></div></article></body></html>";
            string text = ArticlePage.Extract(html, CancellationToken.None);
            Require(text == "开头\n\n来自作者的正文\n\n" + longBody + "\n\n最后一段 & 参考", "long article with paragraphs and final content");
            string unmarked = ArticlePage.Extract("<body><p>第一段足够长，出自一个没有正文容器的旧博客。</p><p>末段中的公式 1 < 2。</p></body>", CancellationToken.None);
            Require(unmarked.EndsWith("1 < 2。"), "paragraph fallback and literal less-than");
            try { ArticlePage.Extract("<body><nav>菜单</nav><script>renderPost()</script></body>", CancellationToken.None);
                throw new Exception("Empty script-only page succeeded"); }
            catch (InvalidDataException) { }

            var handler = new Transport();
            using (var client = new HttpClient(handler))
            {
                handler.Reply = delegate(Uri uri) {
                    if (uri.AbsolutePath == "/rss-link")
                    {
                        var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                        redirect.Headers.Location = new Uri("/article", UriKind.Relative); return redirect;
                    }
                    var bytes = Encoding.GetEncoding(936).GetBytes("<html><meta charset='gbk'><article>" +
                        "<p>旧博客的中文内容，应当按网页声明解码。我们继续读到这里。</p></article></html>");
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                };
                Require(Read(client).Contains("我们继续读到这里"), "relative redirects and declared encoding");
                handler.Reply = delegate { return new HttpResponseMessage(HttpStatusCode.Forbidden); };
                try { Read(client); throw new Exception("Forbidden original returned content"); }
                catch (IOException ex) { Require(ex.Message.Contains("403"), "publisher error visible to caller"); }
                handler.Reply = delegate { return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json") }; };
                try { Read(client); throw new Exception("Non-article response returned content"); }
                catch (InvalidDataException) { }
            }
        }

        private static string Read(HttpClient client)
        {
            return ArticlePage.ReadAsync(client, "https://example.invalid/rss-link", CancellationToken.None,
                TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        }
        private static void Require(bool ok, string name)
        { if (!ok) throw new Exception("Article page test failed: " + name); }
    }
}
