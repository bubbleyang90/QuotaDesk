using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace QuotaDesk
{
    internal sealed class ReaderForm : Form
    {
        private readonly ReaderStore store;
        private readonly ReaderSettings settings;
        private readonly Func<FeedCollection> collections;
        private FeedCollection feeds;
        private readonly ReaderTheme theme;
        private readonly HashSet<string> read;
        private readonly ListBox list;
        private readonly RichTextBox article;
        private readonly Label status, heading, articleStatus, empty;
        private readonly Button back, refresh, sources, original, fetchArticle, statusDetails;
        private readonly Dictionary<string, string> pages = new Dictionary<string, string>();
        private readonly Queue<string> pageOrder = new Queue<string>();
        private readonly SplitContainer split;
        private readonly ToolTip hints = new ToolTip();
        private readonly Font itemFont, unreadFont, metaFont, titleFont, bodyFont;
        private readonly Icon ownedIcon;
        private CancellationTokenSource pending, pageRequest;
        private Entry selected;
        private bool filling, narrow, reading, closing, showWeb;
        private string displayedKey, displayedTitle, displayedMeta, displayedBody;
        private string pageNote, feedReport;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr unused, ref Point point);

        private sealed class Entry
        {
            internal readonly WidgetArticle Article;
            internal readonly string Key, Title, Meta;
            internal Entry(WidgetArticle item)
            {
                Article = item; Key = FeedCollection.ArticleKey(item);
                Title = string.IsNullOrWhiteSpace(item.Title) ? "无标题文章" : item.Title;
                string date = item.PublishedUtc.HasValue ? item.PublishedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "";
                Meta = string.Join("  ·  ", new[] { item.Source, date }.Where(s => !string.IsNullOrWhiteSpace(s)));
            }
            public override string ToString() { return Title + (Meta.Length == 0 ? "" : "  ·  " + Meta); }
        }

        internal ReaderForm(ReaderStore store, ReaderSettings settings, Func<FeedCollection> collections)
        {
            this.store = store; this.settings = settings; this.collections = collections;
            feeds = collections();
            settings.Sources = FeedCollection.NormalizeSources(settings.Sources);
            read = new HashSet<string>(settings.ReadArticles ?? Enumerable.Empty<string>());
            theme = new ReaderTheme(settings.DarkPalette);
            Text = "订阅阅读 · 额度台"; AccessibleName = Text;
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96);
            Font = SystemFonts.MessageBoxFont; BackColor = theme.Canvas; ForeColor = theme.Ink;
            StartPosition = FormStartPosition.CenterScreen; MinimumSize = new Size(386, 300);
            ClientSize = new Size(890, 565); KeyPreview = true;
            try { ownedIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); if (ownedIcon != null) Icon = ownedIcon; }
            catch (ArgumentException) { }
            itemFont = new Font(Font.FontFamily, 10.5f);
            unreadFont = new Font(itemFont, FontStyle.Bold);
            metaFont = new Font(Font.FontFamily, 9f);
            titleFont = new Font(Font.FontFamily, 17f, FontStyle.Bold);
            bodyFont = new Font(Font.FontFamily, 11.5f);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4,
                Padding = new Padding(10, 8, 8, 8), Margin = Padding.Empty, BackColor = theme.Canvas };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            back = theme.Command("‹ 列表", "返回文章列表");
            back.Click += delegate { GoToList(); }; bar.Controls.Add(back, 0, 0);
            heading = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = unreadFont, Text = "全部文章", Margin = new Padding(6,0,2,0) };
            bar.Controls.Add(heading, 1, 0);
            refresh = theme.Command("刷新", "刷新订阅", true); refresh.Click += delegate { Fetch(); };
            sources = theme.Command("订阅源", "编辑订阅源"); sources.Click += delegate { EditSources(); };
            hints.SetToolTip(refresh, "刷新订阅 (F5)"); bar.Controls.Add(refresh, 2, 0); bar.Controls.Add(sources, 3, 0);
            root.Controls.Add(bar, 0, 0);

            split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, Margin = Padding.Empty,
                BackColor = theme.Line, SplitterWidth = 3, TabStop = false };
            split.Panel1.BackColor = split.Panel2.BackColor = theme.Surface;
            list = new ListBox { Dock = DockStyle.Fill, AccessibleName = "文章列表", DrawMode = DrawMode.OwnerDrawFixed,
                BorderStyle = BorderStyle.None, IntegralHeight = false, BackColor = theme.Surface, ForeColor = theme.Ink,
                ItemHeight = itemFont.Height + metaFont.Height + 17, HorizontalScrollbar = false };
            list.DrawItem += DrawEntry;
            list.SelectedIndexChanged += delegate { if (!filling && list.SelectedItem != null) SelectEntry((Entry)list.SelectedItem, true); };
            list.Click += delegate {
                var entry = list.SelectedItem as Entry;
                if (entry != null && (selected == null || selected.Key != entry.Key || (narrow && !reading)))
                    SelectEntry(entry, true);
            };
            split.Panel1.Controls.Add(list);
            empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = theme.Muted,
                Padding = new Padding(14), AccessibleName = "文章列表提示", Text = "正在读取订阅…", BackColor = theme.Surface };
            split.Panel1.Controls.Add(empty); empty.BringToFront();
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1,
                Padding = new Padding(17, 14, 15, 10), BackColor = theme.Surface };
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.AutoSize)); page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            article = new RichTextBox { Dock = DockStyle.Fill, AccessibleName = "文章正文", ReadOnly = true, DetectUrls = false,
                BorderStyle = BorderStyle.None, BackColor = theme.Surface, ForeColor = theme.Ink, Font = bodyFont,
                ScrollBars = RichTextBoxScrollBars.Vertical, HideSelection = false, WordWrap = true, MaxLength = int.MaxValue,
                Margin = Padding.Empty };
            articleStatus = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = theme.Muted,
                Font = metaFont, AccessibleName = "文章内容状态", Margin = new Padding(0, 5, 0, 3) };
            var actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = true };
            fetchArticle = theme.Command("读取全文", "读取网页全文", true);
            fetchArticle.Click += delegate { PageCommand(); };
            original = theme.Command("浏览器打开 ↗", "浏览器打开原文");
            original.Click += delegate { OpenOriginal(); };
            actions.Controls.Add(fetchArticle); actions.Controls.Add(original);
            page.Controls.Add(article, 0, 0); page.Controls.Add(articleStatus, 0, 1);
            page.Controls.Add(actions, 0, 2); split.Panel2.Controls.Add(page);
            root.Controls.Add(split, 0, 1);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty,
                Padding = new Padding(8, 3, 6, 3), ColumnCount = 2, RowCount = 1 };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status = new Label { Dock = DockStyle.Fill, AutoSize = false, AutoEllipsis = true,
                AccessibleName = "阅读器状态", TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty,
                MinimumSize = new Size(1, metaFont.Height + 7), Font = metaFont, ForeColor = theme.Muted };
            statusDetails = theme.Command("详情", "查看订阅状态详情");
            statusDetails.Visible = false; statusDetails.Click += delegate { ShowFeedReport(); };
            footer.Controls.Add(status, 0, 0); footer.Controls.Add(statusDetails, 1, 0);
            root.Controls.Add(footer, 0, 2); Controls.Add(root);
            Shown += delegate { AdjustLayout(); if (!narrow) split.SplitterDistance = Math.Max(100, split.ClientSize.Width * 37 / 100); Fetch(); };
            split.SizeChanged += delegate { AdjustLayout(); };
            DpiChanged += delegate { list.ItemHeight = itemFont.Height + metaFont.Height + Math.Max(14, DeviceDpi / 6); AdjustLayout(); };
            SetContent(null); AdjustLayout();
        }

        internal void Wake()
        {
            if (closing || IsDisposed) return;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            var dialog = OwnedForms.LastOrDefault(form => form.Visible);
            (dialog ?? this).Activate();
        }

        private void AdjustLayout()
        {
            bool wasNarrow = narrow;
            narrow = split.ClientSize.Width < 630 * DeviceDpi / 96;
            split.Panel1Collapsed = narrow && reading;
            split.Panel2Collapsed = narrow && !reading;
            if (wasNarrow && !narrow) split.SplitterDistance = Math.Max(100, split.ClientSize.Width * 37 / 100);
            back.Visible = narrow && reading;
            heading.Text = narrow && reading ? "文章" : "全部文章";
        }

        private void GoToList()
        {
            if (pageRequest != null) { CancelPage(); pageNote = "已取消读取网页正文。"; SetContent(selected); }
            reading = false; AdjustLayout(); list.Focus();
        }

        private void DrawEntry(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var entry = (Entry)list.Items[e.Index];
            bool active = (e.State & DrawItemState.Selected) != 0, unread = !read.Contains(entry.Key);
            var bounds = e.Bounds; int inset = Math.Max(7, list.ItemHeight / 6), x = bounds.Left + inset + 9;
            using (var bg = new SolidBrush(active ? theme.Tint : theme.Surface)) e.Graphics.FillRectangle(bg, bounds);
            if (unread) using (var dot = new SolidBrush(theme.Accent)) e.Graphics.FillEllipse(dot, bounds.Left + inset, bounds.Top + inset + itemFont.Height / 2 - 2, 4, 4);
            var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            int width = Math.Max(0, bounds.Right - x - inset);
            TextRenderer.DrawText(e.Graphics, entry.Title, unread ? unreadFont : itemFont,
                new Rectangle(x, bounds.Top + inset - 1, width, itemFont.Height + 2), theme.Ink, flags);
            TextRenderer.DrawText(e.Graphics, entry.Meta, metaFont,
                new Rectangle(x, bounds.Top + inset + itemFont.Height + 3, width, metaFont.Height + 2), theme.Muted, flags);
            if (list.Focused && active) e.DrawFocusRectangle();
        }

        private async void Fetch()
        {
            if (closing || pending != null) return;
            var request = new CancellationTokenSource(); pending = request;
            refresh.Enabled = false;
            var urls = settings.Sources.ToList();
            if (list.Items.Count == 0) empty.Text = urls.Count == 0 ? "尚无订阅源。点击上方「订阅源」添加网址。" : "正在读取订阅…";
            SetStatus(urls.Count == 0 ? "尚无订阅源，请点击「订阅源」添加。" : "正在读取 " + urls.Count + " 个订阅源…", false);
            try
            {
                var result = await feeds.ReadAsync(urls, request.Token);
                if (closing || !ReferenceEquals(pending, request)) return;
                SetEntries(result.Articles);
                string note = urls.Count == 0 ? "尚无订阅源，请点击「订阅源」添加。" : result.Status;
                feedReport = urls.Count == 0 ? null : result.Detail;
                statusDetails.Visible = !string.IsNullOrWhiteSpace(feedReport);
                if (list.Items.Count == 0 && urls.Count > 0)
                    empty.Text = result.Failed ? "订阅源暂时无法读取。点击下方「详情」查看原因。" : "订阅源没有返回文章。";
                SetStatus(note, result.Failed || statusDetails.Visible);
            }
            catch (OperationCanceledException) { }
            catch (Exception) {
                if (!closing && ReferenceEquals(pending, request)) {
                    if (list.Items.Count == 0) empty.Text = "暂时无法读取订阅，请刷新重试。";
                    SetStatus("暂时无法读取订阅，请稍后刷新。", true);
                }
            }
            finally
            {
                if (ReferenceEquals(pending, request)) { pending = null; if (!closing) refresh.Enabled = true; }
                request.Dispose();
            }
        }

        private void SetEntries(IList<WidgetArticle> items)
        {
            string key = selected == null ? null : selected.Key;
            string anchor = list.Items.Count > 0 && list.TopIndex >= 0 ? ((Entry)list.Items[list.TopIndex]).Key : null;
            filling = true; list.BeginUpdate();
            try
            {
                list.Items.Clear();
                Entry found = null;
                if (items != null) foreach (var item in items)
                {
                    var entry = new Entry(item); item.IsRead = read.Contains(entry.Key);
                    int index = list.Items.Add(entry); if (entry.Key == key) { found = entry; list.SelectedIndex = index; }
                }
                if (anchor != null) for (int i = 0; i < list.Items.Count; i++)
                    if (((Entry)list.Items[i]).Key == anchor) { list.TopIndex = i; break; }
                empty.Visible = list.Items.Count == 0;
                if (found == null) { CancelPage(); pageNote = null; showWeb = false; }
                selected = found;
                if (found == null) reading = false;
                SetContent(found); AdjustLayout();
            }
            finally { list.EndUpdate(); filling = false; }
        }

        private void SelectEntry(Entry entry, bool mark)
        {
            bool changed = selected == null || selected.Key != entry.Key;
            if (changed)
            {
                CancelPage(); pageNote = null;
                string cached;
                bool hasCached = pages.TryGetValue(entry.Key, out cached);
                showWeb = hasCached && PreferPage(cached, entry.Article.Text);
                if (hasCached && !showWeb) pageNote = "网页没有提供更长的正文，已保留订阅内容。";
            }
            selected = entry; reading = true;
            SetContent(entry); AdjustLayout();
            if (mark && !read.Contains(entry.Key))
            {
                var previous = settings.ReadArticles;
                settings.ReadArticles = new[] { entry.Key }.Concat(previous ?? Enumerable.Empty<string>()).Distinct().Take(1000).ToList();
                try
                {
                    store.Save(settings);
                    read.Clear(); read.UnionWith(settings.ReadArticles);
                    entry.Article.IsRead = true; list.Invalidate();
                }
                catch (Exception) { settings.ReadArticles = previous; SetStatus("本次已读状态未能保存。", true); }
            }
            if (narrow) article.Focus();
            if (changed && !pages.ContainsKey(entry.Key) && (entry.Article.IsSummaryOnly || string.IsNullOrWhiteSpace(entry.Article.Text)))
                ReadPage(true);
        }

        private void SetContent(Entry entry)
        {
            string key = entry == null ? "" : entry.Key;
            string title = entry == null ? "" : entry.Title, meta = entry == null ? "" : entry.Meta;
            string web = null;
            bool hasWeb = entry != null && pages.TryGetValue(key, out web);
            bool webVisible = hasWeb && showWeb;
            string text = entry == null ? "选择一篇文章阅读。" : webVisible ? web :
                string.IsNullOrWhiteSpace(entry.Article.Text) ? "订阅源没有附上正文。" : entry.Article.Text;
            string url;
            bool linked = entry != null && FeedCollection.ValidUrl(entry.Article.Link, out url);
            original.Visible = fetchArticle.Visible = linked; articleStatus.Visible = entry != null;
            fetchArticle.Text = pageRequest != null ? "取消读取" : hasWeb ? webVisible ? "看订阅内容" : "看网页正文" :
                pageNote != null ? "重试全文" : "读取全文";
            fetchArticle.AccessibleName = pageRequest != null ? "取消读取网页全文" : hasWeb ?
                webVisible ? "显示订阅内容" : "显示网页正文" : "读取网页全文";
            articleStatus.Text = entry == null ? "" : pageRequest != null ? "正在读取网页正文…" : pageNote ??
                (webVisible ? "网页正文" : entry.Article.IsSummaryOnly ? "订阅源提供的摘要" : "订阅源内容");
            articleStatus.ForeColor = pageNote == null ? theme.Muted : theme.Warning;
            if (displayedKey == key && displayedTitle == title && displayedMeta == meta && displayedBody == text) return;
            bool keepPosition = !string.IsNullOrEmpty(key) && key == displayedKey && article.IsHandleCreated;
            var scrollPoint = new Point();
            if (keepPosition) SendMessage(article.Handle, 0x04DD, IntPtr.Zero, ref scrollPoint); // EM_GETSCROLLPOS
            int caret = keepPosition ? article.SelectionStart : 0;
            displayedKey = key; displayedTitle = title; displayedMeta = meta; displayedBody = text;
            article.Clear();
            if (entry != null)
            {
                Append(title + "\n", titleFont, theme.Ink);
                if (meta.Length > 0) Append(meta + "\n", metaFont, theme.Muted);
                Append("\n", bodyFont, theme.Ink);
            }
            Append(text, entry == null ? itemFont : bodyFont, entry == null ? theme.Muted : theme.Ink);
            article.Select(Math.Min(caret, article.TextLength), 0);
            if (keepPosition) SendMessage(article.Handle, 0x04DE, IntPtr.Zero, ref scrollPoint); // EM_SETSCROLLPOS
            else article.ScrollToCaret();
        }

        private void PageCommand()
        {
            if (selected == null) return;
            if (pageRequest != null) { CancelPage(); pageNote = "已取消读取网页正文。"; SetContent(selected); return; }
            if (pages.ContainsKey(selected.Key)) { showWeb = !showWeb; pageNote = null; SetContent(selected); return; }
            ReadPage(false);
        }

        private async void ReadPage(bool automatic)
        {
            string url;
            if (closing || selected == null || pageRequest != null || !FeedCollection.ValidUrl(selected.Article.Link, out url)) return;
            var key = selected.Key;
            var request = new CancellationTokenSource(); pageRequest = request;
            pageNote = null; SetContent(selected);
            try
            {
                string body = await ArticlePage.ReadAsync(url, request.Token);
                if (closing || !ReferenceEquals(pageRequest, request) || selected == null || selected.Key != key) return;
                if (string.IsNullOrWhiteSpace(body))
                    pageNote = "网页没有返回可读正文。可重试或在浏览器打开。";
                else
                {
                    if (pageOrder.Count == 4) pages.Remove(pageOrder.Dequeue());
                    pages[key] = body; pageOrder.Enqueue(key);
                    showWeb = !automatic || PreferPage(body, selected.Article.Text);
                    if (!showWeb) pageNote = "网页没有提供更长的正文，已保留订阅内容。";
                }
            }
            catch (OperationCanceledException) {
                if (ReferenceEquals(pageRequest, request)) pageNote = "网页读取超时，可重试或在浏览器打开。";
            }
            catch (Exception) {
                if (ReferenceEquals(pageRequest, request)) pageNote = "网页正文暂时无法读取。可重试或在浏览器打开。";
            }
            finally
            {
                if (ReferenceEquals(pageRequest, request)) { pageRequest = null; if (!closing) SetContent(selected); }
                request.Dispose();
            }
        }

        private static bool PreferPage(string pageText, string feedText)
        {
            return string.IsNullOrWhiteSpace(feedText) ||
                pageText.Count(c => !char.IsWhiteSpace(c)) > feedText.Count(c => !char.IsWhiteSpace(c));
        }

        private void CancelPage()
        {
            var request = pageRequest;
            pageRequest = null;
            if (request != null) request.Cancel();
        }

        private void Append(string text, Font font, Color color)
        {
            article.Select(article.TextLength, 0); article.SelectionFont = font; article.SelectionColor = color; article.SelectedText = text;
        }

        private void OpenOriginal()
        {
            string url;
            if (selected == null || !FeedCollection.ValidUrl(selected.Article.Link, out url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception) { SetStatus("系统未能打开默认浏览器。", true); }
        }

        private void EditSources()
        {
            bool changed = false;
            using (var editor = new ReaderSources(theme, settings.Sources, delegate(List<string> next) {
                if (settings.Sources.SequenceEqual(next)) return null;
                var previous = settings.Sources;
                settings.Sources = next;
                try { store.Save(settings); changed = true; return null; }
                catch (Exception) { settings.Sources = previous; return "订阅源未能保存，可以重试。"; }
            }))
            {
                editor.ShowDialog(this);
            }
            if (!changed || closing) return;
            CancelRead(); pages.Clear(); pageOrder.Clear(); feeds = collections(); SetEntries(null); Fetch();
        }

        private void SetStatus(string text, bool failure)
        {
            status.Text = text ?? ""; status.ForeColor = failure ? theme.Warning : theme.Muted;
            hints.SetToolTip(status, status.Text);
        }

        private void ShowFeedReport()
        {
            if (string.IsNullOrWhiteSpace(feedReport)) return;
            using (var report = new Form { Text = "订阅状态详情", StartPosition = FormStartPosition.CenterParent,
                AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96), Size = new Size(470, 290),
                MinimumSize = new Size(280, 180), ShowInTaskbar = false, BackColor = theme.Surface, Font = Font })
            {
                var text = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
                    WordWrap = true, BorderStyle = BorderStyle.None, ForeColor = theme.Ink, BackColor = theme.Surface,
                    AccessibleName = "订阅源状态明细", Text = feedReport.Replace("\r\n", "\n").Replace("\n", Environment.NewLine) };
                var close = theme.Command("关闭", "关闭订阅状态"); close.DialogResult = DialogResult.OK;
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                buttons.Controls.Add(close); report.Padding = new Padding(13);
                report.Controls.Add(text); report.Controls.Add(buttons); report.CancelButton = close;
                report.ShowDialog(this);
            }
        }

        private void CancelRead()
        {
            var request = pending;
            pending = null;
            if (request != null) request.Cancel();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F5 || keyData == (Keys.Control | Keys.R)) { Fetch(); return true; }
            if ((keyData == (Keys.Alt | Keys.Left) || keyData == Keys.Escape) && narrow && reading) { GoToList(); return true; }
            if (keyData == Keys.Enter && narrow && list.Focused && list.SelectedItem != null)
            { SelectEntry((Entry)list.SelectedItem, true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            closing = true; CancelRead(); CancelPage();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closing) { closing = true; CancelRead(); CancelPage(); }
            base.Dispose(disposing);
            if (disposing)
            {
                hints.Dispose(); itemFont.Dispose(); unreadFont.Dispose(); metaFont.Dispose();
                titleFont.Dispose(); bodyFont.Dispose(); if (ownedIcon != null) ownedIcon.Dispose();
            }
        }
    }
}
