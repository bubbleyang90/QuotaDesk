using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaDesk
{
    internal static class ArticlePage
    {
        private const int MaxBytes = 6 * 1024 * 1024;
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = Timeout.InfiniteTimeSpan };

        internal static Task<string> ReadAsync(string url, CancellationToken cancel)
        {
            return ReadAsync(Client, url, cancel, TimeSpan.FromSeconds(18));
        }

        internal static async Task<string> ReadAsync(HttpClient client, string url, CancellationToken cancel, TimeSpan timeout)
        {
            cancel.ThrowIfCancellationRequested();
            Uri address = Address(null, url);
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(timeout);
                try
                {
                    for (int hop = 0; hop <= 5; hop++)
                    using (var request = new HttpRequestMessage(HttpMethod.Get, address))
                    {
                        request.Headers.UserAgent.ParseAdd("QuotaDeskReader/1.1");
                        request.Headers.Accept.ParseAdd("text/html, application/xhtml+xml, text/plain;q=0.8");
                        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false))
                        {
                            int status = (int)response.StatusCode;
                            if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                            {
                                var location = response.Headers.Location;
                                address = Address(address, location == null ? null : location.OriginalString);
                                continue;
                            }
                            if (!response.IsSuccessStatusCode) throw new IOException("原文网站返回 HTTP " + status + "。");
                            if (response.Content == null) throw new InvalidDataException("原文网站未返回内容。");
                            var headers = response.Content.Headers;
                            var type = headers.ContentType;
                            string media = type == null ? "" : type.MediaType.ToLowerInvariant();
                            if (media != "" && media != "text/html" && media != "application/xhtml+xml" && media != "text/plain")
                                throw new InvalidDataException("此链接指向的内容无法作为文章显示。");
                            if (headers.ContentLength > MaxBytes) throw TooLarge();
                            using (deadline.Token.Register(response.Dispose))
                            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (var data = new MemoryStream())
                            {
                                byte[] buffer = new byte[16384];
                                int count;
                                while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, deadline.Token).ConfigureAwait(false)) > 0)
                                {
                                    if (data.Length + count > MaxBytes) throw TooLarge();
                                    data.Write(buffer, 0, count);
                                }
                                deadline.Token.ThrowIfCancellationRequested();
                                var encoding = EncodingFor(type == null ? null : type.CharSet, data);
                                data.Position = 0;
                                using (var reader = new StreamReader(data, encoding, true))
                                {
                                    string page = reader.ReadToEnd();
                                    if (media == "text/plain" && !string.IsNullOrWhiteSpace(page)) return page.Trim();
                                    return Extract(page, deadline.Token);
                                }
                            }
                        }
                    }
                    throw new IOException("原文网站跳转次数过多。");
                }
                catch (Exception)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested) throw new IOException("获取网页正文超时。");
                    throw;
                }
            }
        }

        private static Uri Address(Uri basis, string value)
        {
            Uri result;
            if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(basis, value, out result) ||
                (result.Scheme != Uri.UriSchemeHttps && result.Scheme != Uri.UriSchemeHttp) ||
                result.Host.Length == 0 || result.UserInfo.Length != 0)
                throw new InvalidDataException("原文链接无效。");
            return result;
        }

        private static InvalidDataException TooLarge() { return new InvalidDataException("原文网页超过 6 MiB。"); }

        private static Encoding EncodingFor(string charset, MemoryStream bytes)
        {
            if (string.IsNullOrWhiteSpace(charset))
            {
                string head = Encoding.ASCII.GetString(bytes.GetBuffer(), 0, (int)Math.Min(8192, bytes.Length));
                var meta = Regex.Match(head, @"<meta\b[^>]{0,600}?\bcharset\s*=\s*[""']?\s*([a-zA-Z0-9._-]+)", RegexOptions.IgnoreCase);
                if (meta.Success) charset = meta.Groups[1].Value;
            }
            if (!string.IsNullOrWhiteSpace(charset))
                try { return Encoding.GetEncoding(charset.Trim(' ', '"', '\'')); }
                catch (ArgumentException) { }
            return Encoding.UTF8;
        }

        private sealed class Frame
        {
            internal string Tag;
            internal int Start, Rank, Paragraphs;
            internal bool Hidden, Pre;
        }

        // All candidates refer to spans in a single plain-text buffer. Nested
        // containers never cause extra copies of a long article.
        private sealed class PageText
        {
            internal readonly StringBuilder Text = new StringBuilder();
            internal readonly List<Frame> Stack = new List<Frame>();
            internal int Paragraphs;
            private int bestRank, bestStart, bestLength;
            internal Frame Top { get { return Stack.Count == 0 ? null : Stack[Stack.Count - 1]; } }

            internal void Finish(Frame frame)
            {
                int length = Text.Length - frame.Start;
                if (frame.Hidden || length < 25 || frame.Rank == 0) return;
                if (frame.Rank < 3 && Paragraphs - frame.Paragraphs < 2) return;
                if (frame.Rank > bestRank || (frame.Rank == bestRank && length > bestLength))
                { bestRank = frame.Rank; bestStart = frame.Start; bestLength = length; }
            }

            internal void Close(string name)
            {
                int first = Stack.Count - 1;
                while (first >= 0 && Stack[first].Tag != name) first--;
                if (first < 0) return;
                while (Stack.Count > first)
                {
                    Frame frame = Top;
                    Finish(frame); Stack.RemoveAt(Stack.Count - 1);
                    if (!frame.Hidden && Block(frame.Tag)) Break();
                }
            }

            internal void Break()
            {
                while (Text.Length > 0 && Text[Text.Length - 1] == ' ') Text.Length--;
                if (Text.Length > 0 && Text[Text.Length - 1] != '\n') Text.Append("\n\n");
            }

            internal void Append(string html, int start, int length, bool pre)
            {
                if (length == 0) return;
                string value = WebUtility.HtmlDecode(html.Substring(start, length));
                if (pre) { Text.Append(value); return; }
                foreach (char c in value)
                {
                    if (!char.IsWhiteSpace(c) && !char.IsControl(c)) Text.Append(c);
                    else if (Text.Length > 0 && !char.IsWhiteSpace(Text[Text.Length - 1])) Text.Append(' ');
                }
            }

            internal string Result()
            {
                while (Stack.Count > 0) Close(Top.Tag);
                if (bestRank == 0 || bestLength == 0) throw new InvalidDataException("网页中没有可直接读取的文章正文。");
                return Text.ToString(bestStart, bestLength).Trim();
            }
        }

        private static bool Block(string tag)
        {
            switch (tag)
            {
                case "article": case "main": case "section": case "div": case "p": case "br":
                case "h1": case "h2": case "h3": case "h4": case "h5": case "h6": case "li":
                case "blockquote": case "figcaption": case "figure": case "pre": case "tr": case "hr": return true;
                default: return false;
            }
        }

        private static bool Hidden(string tag)
        {
            switch (tag)
            {
                case "head": case "nav": case "aside": case "footer": case "header": case "form": case "button":
                case "iframe": case "svg": case "canvas": case "template": case "noscript": return true;
                default: return false;
            }
        }

        private static bool Void(string tag)
        {
            switch (tag)
            {
                case "area": case "base": case "br": case "col": case "embed": case "hr": case "img":
                case "input": case "link": case "meta": case "param": case "source": case "track": case "wbr": return true;
                default: return false;
            }
        }

        private static readonly HashSet<string> BodyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "article-body", "articlebody", "article-content", "article_content", "article__content",
            "article__main__content", "entry-content", "entry-body", "entrybody", "post-content", "post-body",
            "post__content", "postcontent", "story-body", "story-content", "markdown-body", "article-text",
            "post-entry", "rich_media_content", "wangeditor-txt"
        };
        private static readonly HashSet<string> Noise = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "comments", "comment-list", "comments-area", "post-comments", "post__comments", "article-comments",
            "sidebar", "share-buttons", "social-share", "related-posts", "related-articles", "related_entries",
            "newsletter-signup", "breadcrumbs", "advertisement", "screen-reader-text"
        };
        private static readonly Regex Attr = new Regex(@"([^\s=/'""<>]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+)))?");
        private static void Attributes(Frame frame, string html, int start, int end)
        {
            var match = Attr.Match(html, start, end - start);
            while (match.Success)
            {
                string key = match.Groups[1].Value.ToLowerInvariant();
                string value = match.Groups[2].Success ? match.Groups[2].Value :
                    match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
                if (key == "hidden" || (key == "aria-hidden" && value.Equals("true", StringComparison.OrdinalIgnoreCase))) frame.Hidden = true;
                if (key == "style")
                {
                    string style = value.Replace(" ", "").ToLowerInvariant();
                    if (style.Contains("display:none") || style.Contains("visibility:hidden")) frame.Hidden = true;
                }
                if (key == "role" && value == "main") frame.Rank = Math.Max(frame.Rank, 4);
                if (key == "itemprop" && value.Equals("articleBody", StringComparison.OrdinalIgnoreCase)) frame.Rank = 9;
                if (key == "class" || key == "id")
                    foreach (string name in value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (BodyNames.Contains(name)) frame.Rank = Math.Max(frame.Rank, 8);
                        if (Noise.Contains(name)) frame.Hidden = true;
                    }
                match = match.NextMatch();
            }
        }

        private static int TagEnd(string html, int index)
        {
            char quote = '\0';
            for (int i = index; i < html.Length; i++)
            {
                char c = html[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '\'' || c == '"') quote = c;
                else if (c == '>') return i;
            }
            return -1;
        }

        internal static string Extract(string html, CancellationToken cancel)
        {
            var page = new PageText();
            int pos = 0;
            while (pos < html.Length)
            {
                cancel.ThrowIfCancellationRequested();
                var parent = page.Top;
                int start = html.IndexOf('<', pos);
                if (start < 0) start = html.Length;
                if (parent != null && !parent.Hidden) page.Append(html, pos, start - pos, parent.Pre);
                if (start == html.Length) break;
                if (html.IndexOf("<!--", start, Math.Min(4, html.Length - start), StringComparison.Ordinal) == start)
                {
                    int commentEnd = html.IndexOf("-->", start + 4, StringComparison.Ordinal);
                    pos = commentEnd < 0 ? html.Length : commentEnd + 3; continue;
                }
                int cursor = start + 1;
                bool closing = cursor < html.Length && html[cursor] == '/';
                if (closing) cursor++;
                int nameStart = cursor;
                while (cursor < html.Length && (char.IsLetterOrDigit(html[cursor]) || html[cursor] == '-' || html[cursor] == ':')) cursor++;
                if (nameStart == cursor && (cursor >= html.Length || (html[cursor] != '!' && html[cursor] != '?')))
                {
                    if (parent != null && !parent.Hidden) page.Text.Append('<');
                    pos = start + 1; continue;
                }
                int end = TagEnd(html, cursor); if (end < 0) break;
                pos = end + 1;
                if (cursor == nameStart) continue;
                string tag = html.Substring(nameStart, cursor - nameStart).ToLowerInvariant();
                if (closing) { page.Close(tag); continue; }
                if (tag == "script" || tag == "style" || tag == "textarea")
                {
                    int close = html.IndexOf("</" + tag, pos, StringComparison.OrdinalIgnoreCase);
                    int stop = close < 0 ? -1 : html.IndexOf('>', close);
                    pos = stop < 0 ? html.Length : stop + 1; continue;
                }
                if (parent != null && parent.Tag == "p" && Block(tag) && tag != "br")
                { page.Close("p"); parent = page.Top; }
                var frame = new Frame { Tag = tag, Hidden = (parent != null && parent.Hidden) || Hidden(tag),
                    Pre = tag == "pre" || (parent != null && parent.Pre), Paragraphs = page.Paragraphs,
                    Rank = tag == "article" ? 6 : tag == "main" ? 4 : tag == "body" ? 1 : 0 };
                if (!frame.Hidden && cursor < end) Attributes(frame, html, cursor, end);
                if (!frame.Hidden)
                {
                    if (Block(tag)) page.Break();
                    if (tag == "p") page.Paragraphs++;
                    if (tag == "td" || tag == "th") page.Text.Append(' ');
                }
                frame.Start = page.Text.Length;
                if (Void(tag) || html[end - 1] == '/') continue;
                if (page.Stack.Count >= 256) throw new InvalidDataException("原文网页结构过深。");
                page.Stack.Add(frame);
            }
            return page.Result();
        }
    }
}
