using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace QuotaDesk
{
    internal static class FeedWidget
    {
        internal const int MaxBytes = 8 * 1024 * 1024;
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = Timeout.InfiniteTimeSpan };
        private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
        private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        private static readonly XNamespace Rss1 = "http://purl.org/rss/1.0/";
        private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
        private static readonly XNamespace Content = "http://purl.org/rss/1.0/modules/content/";

        public static Task<WidgetReading> FetchAsync(string url, CancellationToken cancel)
        {
            return FetchAsync(Client, url, cancel, TimeSpan.FromSeconds(15));
        }

        internal static async Task<WidgetReading> FetchAsync(HttpClient client, string url, CancellationToken cancel, TimeSpan timeout)
        {
            cancel.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(url)) return Message("待设置", "在阅读设置中添加 RSS 或 Atom 订阅地址。", false);
            Uri uri = WebUri(url, null);
            if (uri == null) return Message("地址无效", "请填写完整的 HTTP 或 HTTPS 订阅地址。", true);

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(timeout);
                try
                {
                    for (int redirect = 0; redirect <= 5; redirect++)
                    {
                        using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                        {
                            request.Headers.UserAgent.ParseAdd("QuotaDesk");
                            request.Headers.Accept.ParseAdd("application/atom+xml, application/rss+xml, application/xml, text/xml, */*;q=0.2");
                            using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false))
                            {
                                int code = (int)response.StatusCode;
                                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                                {
                                    var next = response.Headers.Location;
                                    uri = WebUri(next == null ? null : next.OriginalString, uri);
                                    if (uri == null) return Message("跳转地址无效", "订阅源返回了无法打开的地址。", true);
                                    continue;
                                }
                                if (!response.IsSuccessStatusCode)
                                    return Message("读取失败", "订阅服务器返回 HTTP " + code + "。", true);
                                if (response.Content == null) return Message("内容为空", "订阅服务器未返回正文。", true);
                                if (response.Content.Headers.ContentLength > MaxBytes) return Oversize();
                                using (deadline.Token.Register(response.Dispose))
                                using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                using (var data = new MemoryStream())
                                {
                                    byte[] chunk = new byte[8192];
                                    int count;
                                    while ((count = await stream.ReadAsync(chunk, 0, chunk.Length, deadline.Token).ConfigureAwait(false)) > 0)
                                    {
                                        if (data.Length + count > MaxBytes) return Oversize();
                                        data.Write(chunk, 0, count);
                                    }
                                    deadline.Token.ThrowIfCancellationRequested();
                                    return Parse(data, uri, deadline.Token);
                                }
                            }
                        }
                    }
                    return Message("跳转过多", "请检查订阅源的最终地址。", true);
                }
                catch (Exception ex)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested || ex is OperationCanceledException) return Message("读取超时", "订阅服务器未及时响应。", true);
                    if (ex is XmlException) return Message("订阅格式无效", "请检查地址是否指向 RSS 或 Atom 文件。", true);
                    if (ex is HttpRequestException || ex is IOException || ex is WebException)
                        return Message("连接失败", "请检查网络或稍后刷新。", true);
                    throw;
                }
            }
        }

        private static WidgetReading Oversize() { return Message("订阅过大", "单个订阅文件解压后超过 8 MiB。", true); }

        private static WidgetReading Message(string state, string detail, bool failed)
        {
            return new WidgetReading { Id = "feed", Summary = state, Detail = detail, Status = state,
                Failed = failed, Articles = new List<WidgetArticle>() };
        }

        private static WidgetReading Parse(MemoryStream data, Uri origin, CancellationToken cancel)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                IgnoreComments = true, IgnoreProcessingInstructions = true, MaxCharactersInDocument = MaxBytes };
            // Bound the tree depth before accessing recursive XElement text operations.
            data.Position = 0;
            int elements = 0;
            using (var reader = XmlReader.Create(data, settings))
                while (reader.Read())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (reader.Depth > 64) throw new XmlException("Feed nesting limit");
                    if (reader.NodeType == XmlNodeType.Element && ++elements > 180000)
                        return Message("订阅结构过大", "单个订阅文件超过 XML 节点上限。", true);
                }
            data.Position = 0;
            XElement root;
            using (var reader = XmlReader.Create(data, settings)) root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            bool atom = root.Name == Atom + "feed";
            bool rdf = root.Name == Rdf + "RDF";
            XNamespace ns = atom ? Atom : rdf ? Rss1 : root.Name.Namespace;
            XElement channel = atom ? root : root.Element(ns + "channel");
            if ((!atom && !rdf && root.Name.LocalName != "rss") || channel == null)
                return Message("无法识别订阅", "请选择 RSS 或 Atom 订阅源。", true);
            string source = Plain(channel.Element(ns + "title"), int.MaxValue);
            string legacySource = source.Length == 0 ? origin.Host : Clip(source, 120);
            if (source.Length == 0) source = origin.Host;
            var result = new WidgetReading { Id = "feed", Summary = source, Articles = new List<WidgetArticle>() };
            IEnumerable<XElement> entries = atom ? root.Elements(ns + "entry") : (rdf ? root : channel).Elements(ns + "item");
            foreach (var entry in entries)
            {
                cancel.ThrowIfCancellationRequested();
                string title = Plain(entry.Element(ns + "title"), int.MaxValue);
                var content = atom ? entry.Element(ns + "content") : entry.Element(Content + "encoded");
                var summary = entry.Element(ns + (atom ? "summary" : "description"));
                string body = Body(content, atom);
                bool summaryOnly = body.Length == 0;
                if (summaryOnly) body = Body(summary, atom);
                else summaryOnly = Continuation(body, content, summary, atom);
                string link = ArticleLink(entry, ns, atom, origin);
                if (title.Length == 0 && body.Length == 0 && link == null) continue;
                string legacyTitle = Clip(title, 160);
                if (title.Length == 0)
                {
                    title = body.Length == 0 ? "未命名文章" : Clip(body.Split(new[] { '\n' }, 2)[0], 80);
                    if (link == null)
                    {
                        string oldText = Plain(summary, 80);
                        if (oldText.Length == 0 && content != null) oldText = Plain(content, 80);
                        legacyTitle = oldText.Length == 0 ? "未命名文章" : oldText;
                    }
                }
                result.Articles.Add(new WidgetArticle { Title = title, Text = body, Link = link, Source = source, IsSummaryOnly = summaryOnly && body.Length > 0,
                    LegacyReadIdentity = link == null ? legacySource + "\n" + legacyTitle : null,
                    PublishedUtc = atom ? Date(entry.Element(ns + "published")) ?? Date(entry.Element(ns + "updated"))
                        : Date(entry.Element(ns + "pubDate")) ?? Date(entry.Element(Dc + "date")) });
            }
            result.Detail = result.Articles.Count == 0 ? "该订阅暂无文章。" : result.Articles[0].Title;
            result.Status = result.Articles.Count == 0 ? "暂无文章" : null;
            return result;
        }

        private static DateTime? Date(XElement node)
        {
            DateTimeOffset value;
            string text = node == null ? null : node.Value.Trim();
            return text != null && text.Length <= 100 && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out value) ? value.UtcDateTime : (DateTime?)null;
        }

        private static string ArticleLink(XElement entry, XNamespace ns, bool atom, Uri origin)
        {
            var links = entry.Elements(ns + "link");
            if (atom)
                links = links.Where(e => e.Attribute("rel") == null || (string)e.Attribute("rel") == "alternate")
                    .OrderByDescending(e => (string)e.Attribute("type") == "text/html");
            foreach (var link in links)
            {
                Uri resolved = Resolve(atom ? (string)link.Attribute("href") : link.Value, link, origin);
                if (resolved != null) return resolved.AbsoluteUri;
            }
            var guid = entry.Element(ns + "guid");
            if (!atom && guid != null && !string.Equals((string)guid.Attribute("isPermaLink"), "false", StringComparison.OrdinalIgnoreCase))
            {
                Uri permalink = WebUri(guid.Value, null);
                if (permalink != null) return permalink.AbsoluteUri;
            }
            var about = entry.Attribute(Rdf + "about");
            Uri rdfLink = about == null ? null : Resolve(about.Value, entry, origin);
            return rdfLink == null ? null : rdfLink.AbsoluteUri;
        }

        private static Uri Resolve(string value, XElement element, Uri origin)
        {
            Uri basis = origin;
            foreach (var ancestor in element.AncestorsAndSelf().Reverse())
            {
                var xmlBase = ancestor.Attribute(XNamespace.Xml + "base");
                if (xmlBase == null || string.IsNullOrWhiteSpace(xmlBase.Value)) continue;
                basis = WebUri(xmlBase.Value, basis);
                if (basis == null) return null;
            }
            return WebUri(value, basis);
        }

        private static Uri WebUri(string value, Uri basis)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8192 || value.Any(char.IsControl) || value.Contains("\\")) return null;
            Uri uri;
            value = value.Trim();
            bool valid = basis == null ? Uri.TryCreate(value, UriKind.Absolute, out uri) : Uri.TryCreate(basis, value, out uri);
            return valid && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;
        }

        // Atom text constructs have a declared type. A binary or out-of-line attachment is not article text.
        private static string Body(XElement element, bool atom)
        {
            if (element == null) return "";
            string type = ((string)element.Attribute("type") ?? "text").Split(';')[0].Trim().ToLowerInvariant();
            bool html = !atom || type == "html" || type == "text/html" || type == "xhtml" || type == "application/xhtml+xml";
            if (!html && type != "text" && !type.StartsWith("text/", StringComparison.Ordinal)) return "";
            if (atom && element.Attribute("src") != null) return "";
            string raw = element.Value;
            if (!html || (!element.HasElements && raw.IndexOf('<') < 0))
                return (html ? WebUtility.HtmlDecode(raw) : raw).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            var output = new BodyText();
            if (element.HasElements)
            {
                foreach (var node in element.Nodes()) WriteNode(node, output, false);
            }
            else WriteHtml(raw, output);
            return output.ToString();
        }

        private static readonly HashSet<string> Paragraphs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "p", "div", "article", "section", "blockquote", "pre", "ul", "ol", "table", "h1", "h2", "h3", "h4", "h5", "h6", "hr", "figure", "figcaption"
        };

        private sealed class BodyText
        {
            private readonly StringBuilder text = new StringBuilder();
            private int breaks;
            private bool gap;

            internal void Boundary(string tag, bool opening)
            {
                if (Paragraphs.Contains(tag)) breaks = 2;
                else if (tag == "br" || tag == "li" || tag == "tr") breaks = Math.Max(breaks, 1);
                else if (tag == "td" || tag == "th") gap = true;
                if (opening && tag == "li") { Append("•", false); gap = true; }
            }

            internal void Append(string value, bool pre)
            {
                foreach (char c in value)
                {
                    if (!pre && (char.IsWhiteSpace(c) || char.IsControl(c))) { gap = true; continue; }
                    if (breaks > 0 && text.Length > 0)
                    {
                        int existing = 0;
                        while (existing < breaks && existing < text.Length && text[text.Length - 1 - existing] == '\n') existing++;
                        text.Append('\n', breaks - existing);
                    }
                    else if (gap && text.Length > 0 && !char.IsWhiteSpace(text[text.Length - 1])) text.Append(' ');
                    breaks = 0; gap = false;
                    text.Append(c);
                }
            }
            public override string ToString() { return text.ToString().TrimEnd(); }
        }

        private static void WriteNode(XNode node, BodyText output, bool pre)
        {
            var text = node as XText;
            if (text != null) { output.Append(text.Value, pre); return; }
            var element = node as XElement;
            if (element == null) return;
            string tag = element.Name.LocalName.ToLowerInvariant();
            if (HiddenTag(tag)) return;
            output.Boundary(tag, true);
            if (tag == "img") output.Append((string)element.Attribute("alt") ?? "", false);
            foreach (var child in element.Nodes()) WriteNode(child, output, pre || tag == "pre");
            output.Boundary(tag, false);
        }

        private static void WriteHtml(string raw, BodyText output)
        {
            int start = 0, pre = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] != '<' || i + 1 >= raw.Length) continue;
                bool comment = string.CompareOrdinal(raw, i, "<!--", 0, 4) == 0;
                bool closing = raw[i + 1] == '/';
                int first = i + (closing ? 2 : 1);
                int after = first;
                if (!comment)
                {
                    if (first >= raw.Length || !IsTagLetter(raw[first])) continue;
                    while (after < raw.Length && (IsTagLetter(raw[after]) || char.IsDigit(raw[after]) || raw[after] == '-' || raw[after] == ':')) after++;
                    if (after >= raw.Length || !(char.IsWhiteSpace(raw[after]) || raw[after] == '/' || raw[after] == '>')) continue;
                }
                int end = comment ? raw.IndexOf("-->", i + 4, StringComparison.Ordinal) : TagEnd(raw, after);
                if (end < 0)
                {
                    if (comment) { output.Append(WebUtility.HtmlDecode(raw.Substring(start, i - start)), pre > 0); return; }
                    break;
                }
                output.Append(WebUtility.HtmlDecode(raw.Substring(start, i - start)), pre > 0);
                if (comment) end += 2;
                else
                {
                    string tag = raw.Substring(first, after - first).ToLowerInvariant();
                    if (!closing && HiddenTag(tag) && raw[end - 1] != '/')
                    {
                        int close = raw.IndexOf("</" + tag, end + 1, StringComparison.OrdinalIgnoreCase);
                        if (close < 0 || (end = TagEnd(raw, close + 2 + tag.Length)) < 0) return;
                    }
                    else
                    {
                        output.Boundary(tag, !closing);
                        if (tag == "pre") pre = closing ? Math.Max(0, pre - 1) : pre + 1;
                    }
                }
                i = end; start = end + 1;
            }
            if (start < raw.Length) output.Append(WebUtility.HtmlDecode(raw.Substring(start)), pre > 0);
        }

        private static readonly string[] Continuations = { "查看全文", "阅读全文", "阅读原文", "继续阅读", "查看原文", "read more", "continue reading", "read the full article" };
        private static bool Continuation(string body, XElement content, XElement summary, bool atom)
        {
            // An explicit continuation at the end distinguishes a preview from a genuinely short complete post.
            if (body.Length > 10000) return false;
            string tail = body.TrimEnd(' ', '\n', '\t', '»', '›', '→', '。', '.', '…', '）', ')', ']', '】');
            string marker = Continuations.FirstOrDefault(m => tail.EndsWith(m, StringComparison.OrdinalIgnoreCase));
            if (marker == null) return false;
            string prior = tail.Substring(0, tail.Length - marker.Length).TrimEnd();
            if (prior.EndsWith("…") || prior.EndsWith("...") || prior.EndsWith("……")) return true;
            if (body.Length > 3000) return false;
            if (summary != null && body == Body(summary, atom)) return true;
            if (content == null) return false;
            if (content.HasElements) return content.Descendants().Any(a => a.Name.LocalName == "a" &&
                a.Attribute("href") != null && a.Value.Trim().IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0);
            string html = content.Value;
            int close = html.LastIndexOf("</a", StringComparison.OrdinalIgnoreCase);
            int open = close < 0 ? -1 : html.LastIndexOf("<a", close, StringComparison.OrdinalIgnoreCase);
            return open >= 0 && html.IndexOf("href", open, close - open, StringComparison.OrdinalIgnoreCase) >= 0 &&
                html.IndexOf(marker, open, close - open, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Plain(XElement element, int limit)
        {
            if (element == null) return "";
            string raw = element.HasElements ? string.Join(" ", element.DescendantNodes().OfType<XText>()
                .Where(t => !t.Ancestors().Any(a => HiddenTag(a.Name.LocalName))).Select(t => t.Value)) : element.Value;
            string decoded = WebUtility.HtmlDecode(raw);
            var output = new StringBuilder();
            bool gap = false;
            for (int i = 0; i < decoded.Length && output.Length <= limit; i++)
            {
                char c = decoded[i];
                if (c == '<' && i + 1 < decoded.Length)
                {
                    if (string.CompareOrdinal(decoded, i, "<!--", 0, 4) == 0)
                    {
                        int end = decoded.IndexOf("-->", i + 4, StringComparison.Ordinal);
                        if (end < 0) break;
                        i = end + 2; gap = true; continue;
                    }
                    int name = i + (decoded[i + 1] == '/' ? 2 : 1);
                    if (name < decoded.Length && IsTagLetter(decoded[name]))
                    {
                        int stop = name + 1;
                        while (stop < decoded.Length && (IsTagLetter(decoded[stop]) || char.IsDigit(decoded[stop]) || decoded[stop] == '-' || decoded[stop] == ':')) stop++;
                        if (stop < decoded.Length && (char.IsWhiteSpace(decoded[stop]) || decoded[stop] == '/' || decoded[stop] == '>'))
                        {
                            int end = TagEnd(decoded, stop);
                            if (end < 0) break;
                            string tag = decoded.Substring(name, stop - name);
                            if (decoded[i + 1] != '/' && HiddenTag(tag))
                            {
                                int closing = decoded.IndexOf("</" + tag, end + 1, StringComparison.OrdinalIgnoreCase);
                                if (closing < 0 || (end = TagEnd(decoded, closing + tag.Length + 2)) < 0) break;
                            }
                            i = end; gap = true; continue;
                        }
                    }
                }
                if (char.IsWhiteSpace(c) || char.IsControl(c)) { gap = true; continue; }
                if (gap && output.Length > 0) output.Append(' ');
                gap = false;
                output.Append(c);
            }
            return Clip(output.ToString(), limit);
        }

        private static bool HiddenTag(string name)
        {
            return string.Equals(name, "script", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "style", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTagLetter(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'); }

        private static int TagEnd(string value, int start)
        {
            char quote = '\0';
            for (int i = start; i < value.Length; i++)
            {
                char c = value[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == '>') return i;
            }
            return -1;
        }

        private static string Clip(string value, int limit)
        {
            if (value.Length <= limit) return value;
            int end = limit - 1;
            if (char.IsHighSurrogate(value[end - 1])) end--;
            return value.Substring(0, end).TrimEnd() + "…";
        }
    }
}
